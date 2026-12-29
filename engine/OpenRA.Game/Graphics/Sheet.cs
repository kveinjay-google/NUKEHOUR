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
using System.Buffers;
using System.IO;
using System.Runtime.InteropServices;
using OpenRA.FileFormats;
using OpenRA.Primitives;

namespace OpenRA.Graphics
{
	// One budget per sprite cache, shared by both atlas formats. Keep an
	// existing page until first use without allocating a second pixel array.
	sealed class SpriteAtlasUploadBudget
	{
		readonly int limit;
		public int RetainedBytes { get; private set; }
		public bool AllowPacking { get; set; } = true;

		SpriteAtlasUploadBudget(bool lowMemory)
		{
			limit = (lowMemory ? 128 : 512) * 1024 * 1024;
		}

		public static SpriteAtlasUploadBudget ForHost(bool ios, GraphicsBackend? backend, bool lowMemory) =>
			ios && backend == GraphicsBackend.Metal ? new SpriteAtlasUploadBudget(lowMemory) : null;

		public bool TryReserve(int bytes)
		{
			if (bytes <= 0 || bytes > limit - RetainedBytes)
				return false;

			RetainedBytes += bytes;
			return true;
		}

		public void Release(int bytes)
		{
			if (bytes <= 0 || bytes > RetainedBytes)
				throw new InvalidOperationException("Invalid sprite atlas reservation.");

			RetainedBytes -= bytes;
		}
	}

	// Only sealed, budgeted iOS Metal pages reach this codec. Use Apple's
	// public LZ4 buffer API to avoid a new package or worker pool. The Mac
	// harness exercises the same codec with a synthetic iOS budget.
	static class SpriteAtlasPageCodec
	{
		const string Library = "/usr/lib/libcompression.dylib";
		const int Lz4 = 0x100;

		[DllImport(Library, EntryPoint = "compression_encode_buffer", CallingConvention = CallingConvention.Cdecl)]
		static extern unsafe nuint Encode(byte* destination, nuint capacity, byte* source, nuint length, IntPtr scratch, int algorithm);

		[DllImport(Library, EntryPoint = "compression_decode_buffer", CallingConvention = CallingConvention.Cdecl)]
		static extern unsafe nuint Decode(byte* destination, nuint capacity, byte* source, nuint length, IntPtr scratch, int algorithm);

		public static unsafe byte[] TryPack(byte[] pixels)
		{
			if (pixels.Length < 256 * 1024 || pixels.Length > 64 * 1024 * 1024 ||
				!(OperatingSystem.IsIOS() || OperatingSystem.IsMacOS()))
				return null;

			// Keep the original if compression saves less than 25 percent.
			// The encoder returns zero when its output won't fit.
			var capacity = pixels.Length * 3 / 4;
			var encoded = ArrayPool<byte>.Shared.Rent(capacity);
			try
			{
				nuint written;
				fixed (byte* src = pixels, dst = encoded)
					written = Encode(dst, (nuint)capacity, src, (nuint)pixels.Length, IntPtr.Zero, Lz4);

				if (written == 0 || written > (nuint)capacity)
					return null;

				return encoded.AsSpan(0, (int)written).ToArray();
			}
			catch (Exception e) when (e is DllNotFoundException || e is EntryPointNotFoundException)
			{
				return null;
			}
			finally
			{
				ArrayPool<byte>.Shared.Return(encoded);
			}
		}

		public static unsafe void Unpack(byte[] packed, byte[] pixels, int length)
		{
			if (length <= 0 || length > pixels.Length || packed.Length == 0)
				throw new InvalidDataException("Invalid sprite atlas buffer.");

			fixed (byte* src = packed, dst = pixels)
				if (Decode(dst, (nuint)length, src, (nuint)packed.Length, IntPtr.Zero, Lz4) != (nuint)length)
					throw new InvalidDataException("Unable to restore sprite atlas pixels.");
		}
	}

	public sealed class Sheet : IDisposable
	{
		bool dirty;
		bool disposed;
		bool releaseBufferOnCommit;
		ITexture texture;
		byte[] data;
		DeferredSpritePixels deferredPixels;
		readonly SpriteAtlasUploadBudget uploadBudget;
		int reservedBytes;
		byte[] packedPixels;

		internal int PackedBytes => packedPixels?.Length ?? 0;

		public readonly Size Size;
		public readonly SheetType Type;

		public byte[] GetData()
		{
			CreateBuffer();
			return data;
		}

		public bool Buffered => data != null || texture == null || packedPixels != null;

		public Sheet(SheetType type, Size size)
		{
			Type = type;
			Size = size;
		}

		internal Sheet(SheetType type, Size size, SpriteAtlasUploadBudget uploadBudget)
			: this(type, size)
		{
			this.uploadBudget = uploadBudget;
		}

		void ReleaseReservation()
		{
			if (reservedBytes == 0)
				return;

			uploadBudget.Release(reservedBytes);
			reservedBytes = 0;
		}

		public Sheet(SheetType type, ITexture texture)
		{
			Type = type;
			this.texture = texture;
			Size = texture.Size;
		}

		public Sheet(SheetType type, Stream stream)
			: this(type, stream, null) { }

		internal Sheet(SheetType type, Stream stream, Action<byte[], Size> preparePixels)
		{
			var png = new Png(stream);
			// Keep atlas coordinates unchanged while supporting backends that require power-of-two textures.
			Size = new Size(png.Width, png.Height).NextPowerOf2();
			if (png.Type == SpriteFrameType.Rgba32 && Size.Width == png.Width && Size.Height == png.Height)
			{
				// The decoder owns this buffer. Convert it in place instead of keeping
				// two full-sized images alive during a lazy chrome upload.
				data = png.Data;
				for (var i = 0; i < data.Length; i += 4)
				{
					var color = Util.PremultiplyAlpha(Color.FromArgb(data[i + 3], data[i], data[i + 1], data[i + 2]));
					data[i] = color.B;
					data[i + 1] = color.G;
					data[i + 2] = color.R;
				}
			}
			else
			{
				data = new byte[checked(4 * Size.Width * Size.Height)];
				Util.FastCopyIntoSprite(new Sprite(this, new Rectangle(0, 0, png.Width, png.Height), TextureChannel.Red), png);
			}

			Type = type;
			// The first upload can discard this buffer. Apply any atlas-specific
			// corrections to the premultiplied pixels before that happens.
			preparePixels?.Invoke(data, Size);
			ReleaseBuffer();
		}

		// A deferred atlas has the same layout and sprite identities as an eager
		// one, but no pixel buffer or GPU texture until something samples it.
		internal bool DeferIndexedPixels(OpenRA.FileSystem.IReadOnlyFileSystem files, string path, long offset, Sprite sprite)
		{
			ThrowIfDisposed();
			if (data != null || texture != null || packedPixels != null)
				return false;

			deferredPixels ??= new DeferredSpritePixels(files);
			deferredPixels.Add(path, offset, sprite);
			return true;
		}

		internal bool DeferIconPixels(byte[] encoded, Sprite sprite)
		{
			ThrowIfDisposed();
			if (data != null || texture != null || packedPixels != null)
				return false;

			deferredPixels ??= new DeferredSpritePixels(null);
			deferredPixels.AddIcon(encoded, sprite);
			return true;
		}

		void MaterializePixels()
		{
			if (deferredPixels == null)
				return;

			var pending = deferredPixels;
			deferredPixels = null;
			try
			{
				pending.Copy();
				dirty = true;
			}
			catch
			{
				data = null;
				deferredPixels = pending;
				throw;
			}
		}

		public ITexture GetTexture()
		{
			ThrowIfDisposed();
			if (deferredPixels != null || packedPixels != null)
				return UploadDeferredPixels();

			if (texture == null)
			{
				texture = Game.Renderer.Context.CreateTexture();
				dirty = true;
			}

			if (data != null && dirty)
			{
				texture.SetData(data, Size.Width, Size.Height);
				dirty = false;
				if (releaseBufferOnCommit)
				{
					data = null;
					ReleaseReservation();
				}
			}

			return texture;
		}

		// SetData consumes the bytes synchronously, just as for buffer transfer
		// on atlas rollover. Reuse the upload page across new units in a frame.
		ITexture UploadDeferredPixels()
		{
			var pending = deferredPixels;
			var length = checked(4 * Size.Width * Size.Height);
			var page = ArrayPool<byte>.Shared.Rent(length);
			try
			{
				if (packedPixels != null)
					SpriteAtlasPageCodec.Unpack(packedPixels, page, length);
				else
				{
					Array.Clear(page, 0, length);
					data = page;
					MaterializePixels();
				}

				texture ??= Game.Renderer.Context.CreateTexture();
				texture.SetData(page, Size.Width, Size.Height);
				packedPixels = null;
				ReleaseReservation();
				dirty = false;
				return texture;
			}
			catch
			{
				deferredPixels = pending;
				throw;
			}
			finally
			{
				data = null;
				ArrayPool<byte>.Shared.Return(page);
			}
		}

		public Png AsPng()
		{
			if (Type == SheetType.Indexed)
				throw new InvalidOperationException("AsPng() cannot be called on Indexed sheets.");

			return new Png(GetData(), SpriteFrameType.Bgra32, Size.Width, Size.Height);
		}

		public Png AsPng(TextureChannel channel, IPalette pal)
		{
			if (Type != SheetType.Indexed)
				throw new InvalidOperationException("AsPng(TextureChannel, IPalette) can only be called on Indexed sheets.");

			var d = GetData();
			var plane = new byte[Size.Width * Size.Height];
			var dataStride = 4 * Size.Width;
			var channelOffset = (int)channel;

			for (var y = 0; y < Size.Height; y++)
				for (var x = 0; x < Size.Width; x++)
					plane[y * Size.Width + x] = d[y * dataStride + channelOffset + 4 * x];

			var palColors = new Color[Palette.Size];
			for (var i = 0; i < Palette.Size; i++)
				palColors[i] = pal.GetColor(i);

			return new Png(plane, SpriteFrameType.Indexed8, Size.Width, Size.Height, palColors);
		}

		public void CreateBuffer()
		{
			ThrowIfDisposed();
			if (packedPixels != null)
			{
				// Explicit CPU access requires an owned, editable page. Preserve
				// the original budget and release-on-upload behavior.
				var pixels = new byte[reservedBytes];
				SpriteAtlasPageCodec.Unpack(packedPixels, pixels, reservedBytes);
				data = pixels;
				packedPixels = null;
				return;
			}

			MaterializePixels();
			if (data != null)
				return;
			if (texture == null)
				data = new byte[checked(4 * Size.Width * Size.Height)];
			else
				data = texture.GetData();
			releaseBufferOnCommit = false;
		}

		public void CommitBufferedData()
		{
			ThrowIfDisposed();
			if (!Buffered)
				throw new InvalidOperationException(
					"This sheet is unbuffered. You cannot call CommitBufferedData on an unbuffered sheet. " +
					"If you need to completely replace the texture data you should set data into the texture directly. " +
					"If you need to make only small changes to the texture data consider creating a buffered sheet instead.");

			dirty = true;
		}

		public void ReleaseBuffer()
		{
			ThrowIfDisposed();
			// An unused sheet has no pixels to upload. Creating a texture here leaves
			// it uninitialized and a later CreateBuffer would read an empty texture.
			if (data == null)
				return;

			dirty = true;
			releaseBufferOnCommit = true;

			// Only never-uploaded atlas pages qualify. Repeated releases keep
			// the original reservation. A failed SetData keeps the data for retry.
			if (reservedBytes != 0)
				return;

			if (texture == null && uploadBudget != null && uploadBudget.TryReserve(data.Length))
			{
				reservedBytes = data.Length;
				return;
			}

			// Commit data from the buffer to the texture, allowing the buffer to be released and reclaimed by GC.
			if (Game.Renderer != null)
				GetTexture();
		}

		internal void SealAtlasPage()
		{
			ReleaseBuffer();
			if (reservedBytes == 0 || data == null || texture != null || !uploadBudget.AllowPacking)
				return;

			// Rollover ends writes to this page. Charge its full decoded size
			// until upload so packing never increases the deferred page limit.
			byte[] packed;
			try
			{
				packed = SpriteAtlasPageCodec.TryPack(data);
			}
			catch (OutOfMemoryException)
			{
				// Keep the existing page and stop requesting scratch space in this cache.
				uploadBudget.AllowPacking = false;
				return;
			}

			if (packed != null)
			{
				packedPixels = packed;
				data = null;
			}
		}

		public bool ReleaseBufferAndTryTransferTo(Sheet destination)
		{
			ThrowIfDisposed();
			destination.ThrowIfDisposed();
			if (Size != destination.Size)
				throw new ArgumentException("Destination sheet does not have the same size", nameof(destination));

			var buffer = data;
			SealAtlasPage();

			// An unpacked pending upload still owns the source array.
			if (Game.Renderer == null || data != null)
				return false;

			// Only transfer if the destination has no data that would be lost by overwriting.
			if (buffer != null && destination.data == null && destination.texture == null &&
				destination.deferredPixels == null && destination.packedPixels == null)
			{
				Array.Clear(buffer, 0, buffer.Length);
				destination.data = buffer;
				return true;
			}

			return false;
		}

		void ThrowIfDisposed()
		{
			if (disposed)
				throw new ObjectDisposedException(nameof(Sheet));
		}

		public void Dispose()
		{
			if (disposed)
				return;
			disposed = true;
			ReleaseReservation();
			packedPixels = null;
			deferredPixels = null;
			// Stale sprites may outlive their world. Do not keep CPU pixels or a
			// disposed GPU wrapper alive through those references.
			data = null;
			var released = texture;
			texture = null;
			released?.Dispose();
		}
	}
}
