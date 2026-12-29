#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenRA.FileSystem;
using OpenRA.Primitives;

namespace OpenRA.Graphics
{
	public delegate ISpriteFrame AdjustFrame(ISpriteFrame input, int index, int total);

	// A non-negative offset promises a tightly packed, row-major byte per
	// indexed pixel. Compressed, adjusted and padded frames stay eager.
	public interface IRawIndexedFrame
	{
		long RawPixelOffset { get; }
	}

	public interface IBatchedIndexedFrame : IRawIndexedFrame
	{
		// Only the batch overload may borrow storage instead of returning Data.
		ArraySegment<byte> BatchPixels { get; }
	}

	public interface IBatchedSpriteLoader : ISpriteLoader
	{
		bool TryParseBatch(Stream stream, string filename, SpriteFrameBatch batch, out ISpriteFrame[] frames);
	}

	// Local to a single reservation pass. Raw frames can span several files
	// before height sorting and exact duplicate checks finish. No array escapes
	// through callbacks, the public uncached loader or a deferred atlas.
	public sealed class SpriteFrameBatch
	{
		const int BlockSize = 1024 * 1024;
		const int MaxBlocks = 32;
		readonly List<byte[]> blocks = new();
		int block;
		int used;

		internal SpriteFrameBatch() { }

		public ArraySegment<byte> TryAllocate(int length)
		{
			if (length <= 0 || length > BlockSize)
				return default;

			if (length > BlockSize - used)
			{
				if (block + 1 >= MaxBlocks)
					return default;

				block++;
				used = 0;
			}

			if (block == blocks.Count)
				blocks.Add(new byte[BlockSize]);

			var result = new ArraySegment<byte>(blocks[block], used, length);
			used += length;
			return result;
		}

		internal void Reset()
		{
			block = 0;
			used = 0;
		}
	}

	// Only a previously validated, whole RGBA fallback may supply this data.
	public interface IRestoredIconFrame
	{
		byte[] EncodedIcon { get; }
	}

	// Indexed pages keep offsets into the world's mounted assets. Restored
	// icon pages own the encoded bytes, never the expanded pixel arrays.
	sealed class DeferredSpritePixels
	{
		readonly IReadOnlyFileSystem files;
		readonly Dictionary<string, List<(long Offset, Sprite Region)>> regions = new();
		List<(byte[] Encoded, Sprite Region)> icons;
		int maxBytes;

		public DeferredSpritePixels(IReadOnlyFileSystem files)
		{
			this.files = files;
		}

		public void Add(string filename, long offset, Sprite region)
		{
			if (!regions.TryGetValue(filename, out var entries))
				regions.Add(filename, entries = new List<(long, Sprite)>());
			entries.Add((offset, region));
			maxBytes = Math.Max(maxBytes, checked(region.Bounds.Width * region.Bounds.Height));
		}

		public void AddIcon(byte[] encoded, Sprite region)
		{
			icons ??= new List<(byte[], Sprite)>();
			icons.Add((encoded, region));
		}

		public void Copy()
		{
			if (icons != null)
			{
				foreach (var (encoded, region) in icons)
				{
					using var stream = new MemoryStream(encoded, false);
					var png = new FileFormats.Png(stream);
					if (png.Type != SpriteFrameType.Rgba32 || png.Width != region.Bounds.Width || png.Height != region.Bounds.Height)
						throw new InvalidDataException("Restored icon does not match its reserved region.");

					Util.FastCopyIntoChannel(region, png.Data, png.Type);
				}

				return;
			}

			var scratch = new byte[maxBytes];
			foreach (var (filename, entries) in regions)
			{
				using var stream = files.Open(filename);
				entries.Sort((left, right) => left.Offset.CompareTo(right.Offset));
				foreach (var (offset, region) in entries)
				{
					if (stream.Position != offset)
						stream.Position = offset;
					stream.ReadBytes(scratch, 0, checked(region.Bounds.Width * region.Bounds.Height));
					Util.FastCopyIntoChannel(region, scratch, SpriteFrameType.Indexed8);
				}
			}
		}
	}

	public sealed class SpriteCache : IDisposable
	{
		public readonly Dictionary<SheetType, SheetBuilder> SheetBuilders;
		readonly ISpriteLoader[] loaders;
		readonly IReadOnlyFileSystem fileSystem;
		readonly int indexedSheetMargin;

		readonly Dictionary<
			int,
			(int[] Frames, MiniYamlNode.SourceLocation Location, AdjustFrame AdjustFrame, bool Premultiplied)> spriteReservations = new();
		readonly Dictionary<string, List<int>> reservationsByFilename = new();

		readonly Dictionary<int, Sprite[]> resolvedSprites = new();

		readonly Dictionary<int, (string Filename, MiniYamlNode.SourceLocation Location)> missingFiles = new();

		int nextReservationToken = 1;

		public SpriteCache(
			IReadOnlyFileSystem fileSystem, ISpriteLoader[] loaders, int bgraSheetSize, int indexedSheetSize, int bgraSheetMargin = 1, int indexedSheetMargin = 1)
		{
			var budget = Platform.IsIOS ? SpriteAtlasUploadBudget.ForHost(true, Game.Renderer?.GraphicsBackend, IosMemoryPolicy.Current.LowMemory) : null;
			// Small caches (including 1024px map previews) upload immediately.
			// Keep their deferred budget, but skip a compress/decompress round-trip.
			if (budget != null && bgraSheetSize <= 1024 && indexedSheetSize <= 1024)
				budget.AllowPacking = false;

			SheetBuilder Builder(SheetType type, int size, int margin) => budget == null
				? new SheetBuilder(type, size, margin)
				: new SheetBuilder(type, () => new Sheet(type, new Size(size, size), budget), margin);

			SheetBuilders = new Dictionary<SheetType, SheetBuilder>
			{
				{ SheetType.Indexed, Builder(SheetType.Indexed, indexedSheetSize, indexedSheetMargin) },
				{ SheetType.BGRA, Builder(SheetType.BGRA, bgraSheetSize, bgraSheetMargin) }
			};

			this.fileSystem = fileSystem;
			this.indexedSheetMargin = indexedSheetMargin;
			this.loaders = loaders;
		}

		public int ReserveSprites(string filename, IEnumerable<int> frames, MiniYamlNode.SourceLocation location,
			AdjustFrame adjustFrame = null, bool premultiplied = false)
		{
			var token = nextReservationToken++;
			spriteReservations[token] = (frames?.ToArray(), location, adjustFrame, premultiplied);
			reservationsByFilename.GetOrAdd(filename, _ => new List<int>()).Add(token);
			return token;
		}

		static ISpriteFrame[] GetFrames(IReadOnlyFileSystem fileSystem, string filename, ISpriteLoader[] loaders, SpriteFrameBatch batch = null)
		{
			if (!fileSystem.TryOpen(filename, out var stream))
				return null;

			// MIX entries use positional file reads. Coalesce the small, sequential
			// SHP scanline reads above the segment boundary so read-ahead can never
			// escape the entry. The buffer owns and releases this entry's lease.
			using (var input = stream is SegmentStream && filename.EndsWith(".shp", StringComparison.OrdinalIgnoreCase)
				? new BufferedStream(stream, (int)Math.Clamp(stream.Length, 1, 16 * 1024)) : stream)
			{
				foreach (var loader in loaders)
				{
					try
					{
						if (batch != null && loader is IBatchedSpriteLoader batched)
						{
							if (batched.TryParseBatch(input, filename, batch, out var borrowed))
								return borrowed;
						}
						else if (loader.TryParseSprite(input, filename, out var frames, out _))
							return frames;
					}
					catch (Exception error) when (error is EndOfStreamException || error is InvalidDataException)
					{
						throw new InvalidDataException($"Unable to decode sprite '{filename}' using {loader.GetType().Name} " +
							$"(position={input.Position}, length={input.Length}).", error);
					}
				}

				return null;
			}
		}

		public ISpriteFrame[] LoadFramesUncached(string filename)
		{
			return GetFrames(fileSystem, filename, loaders);
		}

		// Validate selected assets without creating render atlases or retaining decoded frames.
		public void ValidateReservationAssets(IEnumerable<int> tokens)
		{
			var selected = tokens.ToHashSet();
			foreach (var pair in reservationsByFilename)
			{
				var required = pair.Value.Where(selected.Contains).ToArray();
				if (required.Length == 0) continue;
				var frames = GetFrames(fileSystem, pair.Key, loaders);
				if (frames == null || frames.Length == 0) throw new System.IO.InvalidDataException("Missing or unreadable sprite asset: " + pair.Key);
				foreach (var token in required)
					if (spriteReservations.TryGetValue(token, out var reservation) && reservation.Frames != null && reservation.Frames.Any(f => f < 0 || f >= frames.Length))
						throw new System.IO.InvalidDataException("Invalid sprite frame reference in: " + pair.Key);
			}
		}

		public void LoadReservations(ModData modData) => LoadReservations(modData, true);

		internal void LoadReservations(ModData modData, bool releaseBuffers)
			=> LoadReservations(modData, releaseBuffers, true);

		// Pack whole files so each repeated frame keeps its index. On mobile,
		// include the base set in the budget instead of retaining it until all
		// the original SHPs are decoded. One large file may exceed the target.
		static bool IsExpansionSprite(string path)
		{
			var name = path.AsSpan();
			if (name.StartsWith("ra2|", StringComparison.Ordinal))
				name = name.Slice(4);

			return name.StartsWith("bits/eastasia-pack/", StringComparison.Ordinal) ||
				name.StartsWith("bits/longmen/", StringComparison.Ordinal) ||
				name.StartsWith("uibits/frontiers/", StringComparison.Ordinal);
		}

		static int PackingGroup(string path) => IsExpansionSprite(path) ? 1 :
			path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? 2 : 0;

		static ReadOnlySpan<byte> Pixels(ISpriteFrame frame) =>
			frame is IBatchedIndexedFrame raw && raw.BatchPixels.Array != null ? raw.BatchPixels.AsSpan() : frame.Data;

		// A repeated animation frame still has its own index and duration. Only
		// share the atlas region for byte-identical, unadjusted indexed frames.
		static int[] FindRepeatedFrames(ISpriteFrame[] frames)
		{
			var seen = new Dictionary<int, int>();
			var indices = new int[frames.Length];
			for (var i = 0; i < frames.Length; i++)
			{
				indices[i] = i;
				var frame = frames[i];
				if (frame.Type != SpriteFrameType.Indexed8 || Pixels(frame).IsEmpty)
					continue;

				var hash = new HashCode();
				hash.Add(frame.Size);
				hash.Add(frame.Offset);
				hash.AddBytes(Pixels(frame));
				var key = hash.ToHashCode();
				if (seen.TryAdd(key, i))
					continue;

				var previous = frames[seen[key]];
				if (previous.Size == frame.Size && previous.Offset == frame.Offset &&
					Pixels(previous).SequenceEqual(Pixels(frame)))
					indices[i] = seen[key];
			}

			return indices;
		}

		// Depth UVs follow the size and offset of each building, including sprites
		// larger than the common depth mask. Dedicate one channel and extend
		// the source edges so these reads cannot sample unrelated sprites.
		Sprite AddIsometricDepth(SheetBuilder builder, ISpriteFrame frame)
		{
			var size = builder.Current.Size;
			var width = frame.Size.Width;
			var height = frame.Size.Height;
			if (width <= 0 || height <= 0 || width > size.Width || height > size.Height ||
				indexedSheetMargin < 0 || indexedSheetMargin > (Math.Min(size.Width, size.Height) - 1) / 2)
				throw new InvalidDataException($"Cannot pack isodepth.shp ({frame.Size}) into {size} with margin {indexedSheetMargin}.");

			var inset = 2 * indexedSheetMargin;
			var plane = builder.Allocate(new Size(size.Width - inset, size.Height - inset));
			var left = size.Width / 2 - width / 2;
			var top = size.Height / 2 - height / 2;
			var source = frame.Data;
			var row = new byte[size.Width];
			for (var y = 0; y < size.Height; y++)
			{
				var start = Math.Clamp(y - top, 0, height - 1) * width;
				Array.Fill(row, source[start], 0, left);
				Buffer.BlockCopy(source, start, row, left, width);
				Array.Fill(row, source[start + width - 1], left + width, size.Width - left - width);
				var strip = new Sprite(plane.Sheet, new Rectangle(0, y, size.Width, 1), plane.Channel);
				Util.FastCopyIntoChannel(strip, row, frame.Type);
			}

			plane.Sheet.CommitBufferedData();
			return new Sprite(plane.Sheet, new Rectangle(left, top, width, height), 0, frame.Offset, plane.Channel, BlendMode.Alpha);
		}

		public void LoadReservations(ModData modData, bool releaseBuffers, bool displayLoadScreen)
		{
			var pendingResolve = new List<(
				string Filename,
				int FrameIndex,
				int CacheIndex,
				bool Premultiplied,
				AdjustFrame AdjustFrame,
				ISpriteFrame Frame,
				Sprite[] SpritesForToken)>();
			// A classic full world has no expansion sprites but still decodes
			// hundreds of base files. Keep small lazy shell reservations intact.
			var batched = reservationsByFilename.Keys.Any(IsExpansionSprite) ||
				(Platform.IsTouchFirst && modData?.Manifest?.Id == "ra2" && reservationsByFilename.Count >= 256);
			var batchBase = batched && Platform.IsTouchFirst;
			var batchBytes = (batchBase ? (IosMemoryPolicy.Current.LowMemory ? 16L : 24L) : 48L) * 1024 * 1024;
			IEnumerable<KeyValuePair<string, List<int>>> files = reservationsByFilename;
			if (batched)
				files = files.OrderBy(pair => PackingGroup(pair.Key));

			var adjustedIcons = new HashSet<string>();
			SpriteFrameBatch storage = null;
			var group = 0;
			long decodedBytes = 0;
			foreach (var (filename, tokens) in files)
			{
				var nextGroup = batched ? PackingGroup(filename) : 0;
				if (nextGroup != group || ((batchBase || group != 0) && decodedBytes >= batchBytes))
				{
					PackBatch();
					if (nextGroup != 1)
						storage = null;
					else
						storage?.Reset();

					group = nextGroup;
					decodedBytes = 0;
				}

				if (displayLoadScreen)
					modData.LoadScreen?.Display();
				SpriteFrameBatch batch = null;
				if (batchBase && group == 1 && filename.EndsWith(".shp", StringComparison.OrdinalIgnoreCase) &&
					tokens.TrueForAll(token => spriteReservations.TryGetValue(token, out var r) && r.AdjustFrame == null && !r.Premultiplied))
					batch = storage ??= new SpriteFrameBatch();

				var loadedFrames = GetFrames(fileSystem, filename, loaders, batch);
				if ((batchBase || group != 0) && loadedFrames != null)
					foreach (var frame in loadedFrames)
						decodedBytes += Pixels(frame).Length;

				var indices = group == 1 && loadedFrames?.Length > 1 ? FindRepeatedFrames(loadedFrames) : null;
				foreach (var token in tokens)
				{
					if (spriteReservations.TryGetValue(token, out var rs))
					{
						if (loadedFrames != null)
						{
							var resolved = new Sprite[loadedFrames.Length];
							resolvedSprites[token] = resolved;
							if (rs.Frames != null && rs.Frames.Any(i => i >= loadedFrames.Length))
								throw new InvalidOperationException($"{rs.Location}: {filename} does not contain frames: " +
									string.Join(',', rs.Frames.Where(f => f >= loadedFrames.Length)));

							var frames = rs.Frames ?? Enumerable.Range(0, loadedFrames.Length);
							var total = rs.Frames?.Length ?? loadedFrames.Length;

							var j = 0;
							foreach (var i in frames)
							{
								var frame = loadedFrames[i];
								if (rs.AdjustFrame != null)
								{
									if (frame is IRestoredIconFrame)
										adjustedIcons.Add(filename);
									frame = rs.AdjustFrame(frame, j++, total);
								}
								var cacheIndex = indices != null && rs.AdjustFrame == null ? indices[i] : i;
								pendingResolve.Add((filename, i, cacheIndex, rs.Premultiplied, rs.AdjustFrame, frame, resolved));
							}
						}
						else
						{
							resolvedSprites[token] = null;
							missingFiles[token] = (filename, rs.Location);
						}
					}
				}
			}

			spriteReservations.Clear();
			spriteReservations.TrimExcess();
			reservationsByFilename.Clear();
			reservationsByFilename.TrimExcess();

			PackBatch();

			if (releaseBuffers)
				foreach (var sb in SheetBuilders.Values)
					sb.Current.ReleaseBuffer();

			if (batched && releaseBuffers && Platform.IsIOS && Game.Renderer?.GraphicsBackend == GraphicsBackend.Metal)
			{
				var pages = 0;
				long raw = 0;
				long packed = 0;
				foreach (var builder in SheetBuilders.Values)
					foreach (var sheet in builder.AllSheets)
						if (sheet.PackedBytes != 0)
						{
							pages++;
							raw += 4L * sheet.Size.Width * sheet.Size.Height;
							packed += sheet.PackedBytes;
						}

				Log.Write("graphics", $"Metal sealed atlas pages={pages} rawBytes={raw} packedBytes={packed}");
			}

			void PackBatch()
			{
				if (pendingResolve.Count == 0)
					return;

				// All reservations for a file stay together, so the lookup table
				// and decoded source pixels can be discarded after each batch.
				var cache = new Dictionary<(string, int, bool, AdjustFrame), Sprite>(pendingResolve.Count);
				foreach (var item in pendingResolve.OrderBy(x => x.Frame.Size.Height))
				{
					var key = (item.Filename, item.CacheIndex, item.Premultiplied, item.AdjustFrame);
					if (!cache.TryGetValue(key, out var sprite))
					{
						var builder = SheetBuilders[SheetBuilder.FrameTypeToSheetType(item.Frame.Type)];
						if (batched && item.Frame.Type == SpriteFrameType.Indexed8 && item.Filename == "isodepth.shp")
							sprite = AddIsometricDepth(builder, item.Frame);
						else if (batchBase && group == 1 && item.AdjustFrame == null && !item.Premultiplied &&
							item.Frame.Type == SpriteFrameType.Indexed8 && item.Frame is IRawIndexedFrame raw &&
							raw.RawPixelOffset >= 0 && !Pixels(item.Frame).IsEmpty)
						{
							// Reserve the true rectangle now, including animation and depth offsets.
							// A mixed page with existing pixels must remain fully populated.
							sprite = builder.Allocate(item.Frame.Size, 0, item.Frame.Offset, 1, transferBuffer: false);
							if (!sprite.Sheet.DeferIndexedPixels(fileSystem, item.Filename, raw.RawPixelOffset, sprite))
							{
								Util.FastCopyIntoChannel(sprite, Pixels(item.Frame), item.Frame.Type);
								sprite.Sheet.CommitBufferedData();
							}
						}
						else if (item.Frame is IRestoredIconFrame { EncodedIcon: { } encoded } &&
							item.Frame.Type == SpriteFrameType.Rgba32 && !item.Premultiplied && item.AdjustFrame == null &&
							!adjustedIcons.Contains(item.Filename))
						{
							sprite = builder.Allocate(item.Frame.Size, 0, item.Frame.Offset, 1, transferBuffer: false);
							if (!sprite.Sheet.DeferIconPixels(encoded, sprite))
							{
								Util.FastCopyIntoChannel(sprite, item.Frame.Data, item.Frame.Type);
								sprite.Sheet.CommitBufferedData();
							}
						}
						else
							sprite = builder.Add(item.Frame, item.Premultiplied);
						cache.Add(key, sprite);
					}

					item.SpritesForToken[item.FrameIndex] = sprite;
					if (displayLoadScreen)
						modData.LoadScreen?.Display();
				}

				pendingResolve.Clear();
			}
		}

		public Sprite[] ResolveSprites(int token)
		{
			if (!resolvedSprites.Remove(token, out var resolved))
				throw new InvalidOperationException($"{nameof(token)} {token} has either already been resolved, or was never reserved via {nameof(ReserveSprites)}");

			// Keep capacity while reservations remain, including tokens loaded in later batches.
			if (resolvedSprites.Count == 0)
				resolvedSprites.TrimExcess();

			if (missingFiles.TryGetValue(token, out var r))
				throw new FileNotFoundException($"{r.Location}: {r.Filename} not found", r.Filename);

			return resolved;
		}

		public IEnumerable<(string Filename, MiniYamlNode.SourceLocation Location)> MissingFiles => missingFiles.Values.ToHashSet();

		public void Dispose()
		{
			foreach (var sb in SheetBuilders.Values)
				sb.Dispose();
		}
	}
}
