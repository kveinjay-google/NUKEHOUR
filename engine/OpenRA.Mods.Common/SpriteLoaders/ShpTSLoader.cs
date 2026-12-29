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
using System.Buffers.Binary;
using System.IO;
using OpenRA.Graphics;
using OpenRA.Primitives;

namespace OpenRA.Mods.Common.SpriteLoaders
{
	public class ShpTSLoader : IBatchedSpriteLoader
	{
		const int FrameHeaderSize = 24;

		// All frames of a file are held together until the sprite cache packs them.
		// Bound the expanded allocation even for overlapping offsets and zero runs.
		const int MaxDecodedBytes = 128 * 1024 * 1024;

		sealed class ShpTSFrame : ISpriteFrame, IBatchedIndexedFrame
		{
			public SpriteFrameType Type => SpriteFrameType.Indexed8;
			public Size Size { get; }
			public Size FrameSize { get; }
			public float2 Offset { get; }
			public byte[] Data { get; private set; }
			public bool DisableExportPadding => false;

			readonly int width;
			readonly int height;
			readonly uint fileOffset;
			readonly byte format;
			public ArraySegment<byte> BatchPixels { get; private set; }
			public long RawPixelOffset { get; private set; } = -1;

			public ShpTSFrame(ReadOnlySpan<byte> header, Size frameSize)
			{
				var x = BinaryPrimitives.ReadUInt16LittleEndian(header);
				var y = BinaryPrimitives.ReadUInt16LittleEndian(header[2..]);
				width = BinaryPrimitives.ReadUInt16LittleEndian(header[4..]);
				height = BinaryPrimitives.ReadUInt16LittleEndian(header[6..]);
				format = header[8];
				fileOffset = BinaryPrimitives.ReadUInt32LittleEndian(header[20..]);

				// Pad in int arithmetic. A 65535-pixel dimension must not wrap to zero.
				Size = new Size(width + (width & 1), height + (height & 1));
				FrameSize = frameSize;
				Offset = new int2(x + (Size.Width - frameSize.Width) / 2, y + (Size.Height - frameSize.Height) / 2);
			}

			public void Validate(long tableEnd, long fileLength, ref long remaining)
			{
				if (fileOffset == 0)
					return;

				// RLE has a two-byte prefix on every row, format 2 has one shared
				// row length. Only raw frames have a fixed payload size here.
				var minimum = format == 3 ? 2L * height : format == 2 ? 2L : (long)width * height;
				if (fileOffset < tableEnd || fileOffset > fileLength - minimum)
					throw new InvalidDataException("Invalid SHP frame offset or truncated frame.");

				remaining -= (long)Size.Width * Size.Height;
				if (remaining < 0)
					throw new InvalidDataException("SHP decoded frames exceed the allocation limit.");
			}

			public void ReadPixels(Stream s, long start, long end, ref byte[] scratch, SpriteFrameBatch batch)
			{
				if (fileOffset == 0)
					return;

				var offset = start + fileOffset;
				if (s.Position != offset)
					s.Position = offset;

				if (format == 3)
				{
					Data = new byte[Size.Width * Size.Height];
					for (var j = 0; j < height; j++)
					{
						if (end - s.Position < 2)
							throw new InvalidDataException("Truncated SHP scanline header.");

						var length = s.ReadUInt16() - 2;
						if (length < 0 || length > end - s.Position)
							throw new InvalidDataException("Invalid SHP scanline length.");

						// Reuse a single bounded row buffer for the whole file.
						if (scratch.Length < length)
							scratch = new byte[Math.Max(length, Math.Min(ushort.MaxValue, Math.Max(256, scratch.Length * 2)))];

						s.ReadBytes(scratch, 0, length);
						DecodeRow(scratch.AsSpan(0, length), Data.AsSpan(j * Size.Width, Size.Width), j + 1 < Size.Height);
					}

					return;
				}

				var rowBytes = format == 2 ? s.ReadUInt16() - 2 : width;
				if (rowBytes < 0 || rowBytes > Size.Width || (long)rowBytes * height > end - s.Position)
					throw new InvalidDataException("Invalid SHP frame row length.");

				if (format < 2 && width == Size.Width && height == Size.Height)
				{
					RawPixelOffset = offset;
					if (batch != null)
					{
						BatchPixels = batch.TryAllocate(width * height);
						if (BatchPixels.Array != null)
						{
							s.ReadBytes(BatchPixels.Array, BatchPixels.Offset, BatchPixels.Count);
							return;
						}
					}
				}

				Data = new byte[Size.Width * Size.Height];
				if (rowBytes == Size.Width)
					s.ReadBytes(Data, 0, rowBytes * height);
				else
					for (var j = 0; j < height; j++)
						s.ReadBytes(Data, Size.Width * j, rowBytes);
			}

			static void DecodeRow(ReadOnlySpan<byte> source, Span<byte> row, bool hasNextRow)
			{
				// Rows start zeroed. A zero-run advances without clearing the
				// same bytes twice, and must never write into a subsequent row.
				var x = 0;
				for (var i = 0; i < source.Length; i++)
				{
					var pixel = source[i];
					if (pixel == 0)
					{
						if (++i == source.Length)
							throw new InvalidDataException("Truncated SHP zero run.");

						// Retail assets such as burnt03.tem encode one extra transparent
						// pixel at the end of some rows. Ignore it without touching the
						// next row. No literal or unterminated run can cross a boundary.
						if (source[i] > row.Length - x)
						{
							if (hasNextRow && i == source.Length - 1 && source[i] == row.Length - x + 1)
								return;

							throw new InvalidDataException("Invalid SHP zero run.");
						}

						x += source[i];
					}
					else
					{
						if (x >= row.Length)
							throw new InvalidDataException("SHP scanline exceeds frame width.");

						row[x++] = pixel;
					}
				}
			}
		}

		public bool TryParseSprite(Stream s, string filename, out ISpriteFrame[] frames, out TypeDictionary metadata)
		{
			metadata = null;
			return TryParseBatch(s, filename, null, out frames);
		}

		public bool TryParseBatch(Stream s, string filename, SpriteFrameBatch batch, out ISpriteFrame[] frames)
		{
			frames = null;
			if (!s.CanSeek)
				return false;

			var start = s.Position;
			var end = s.Length;
			if (end - start < 8)
				return false;

			try
			{
				Span<byte> header = stackalloc byte[FrameHeaderSize];
				s.ReadBytes(header[..8]);
				if (BinaryPrimitives.ReadUInt16LittleEndian(header) != 0)
					return false;

				var size = new Size(BinaryPrimitives.ReadUInt16LittleEndian(header[2..]), BinaryPrimitives.ReadUInt16LittleEndian(header[4..]));
				var count = BinaryPrimitives.ReadUInt16LittleEndian(header[6..]);
				var tableEnd = 8 + count * FrameHeaderSize;
				if (count == 0 || tableEnd > end - start)
					return false;

				// Read all headers before visiting pixels. Consecutive frames
				// then need no seeks between the header table and the payload.
				var parsed = new ShpTSFrame[count];
				var probing = true;
				long remaining = MaxDecodedBytes;
				for (var i = 0; i < count; i++)
				{
					s.ReadBytes(header);
					if (probing)
					{
						// Some files include empty frames before the first image.
						var width = BinaryPrimitives.ReadUInt16LittleEndian(header[4..]);
						var height = BinaryPrimitives.ReadUInt16LittleEndian(header[6..]);
						if ((width == 0 || height == 0) && header[8] == 0)
							return false;

						probing = width == 0 && height == 0;
						if (!probing && header[8] > 3)
							return false;
					}

					parsed[i] = new ShpTSFrame(header, size);
					parsed[i].Validate(tableEnd, end - start, ref remaining);
				}

				var scratch = Array.Empty<byte>();
				foreach (var frame in parsed)
					frame.ReadPixels(s, start, end, ref scratch, batch);

				frames = parsed;
				return true;
			}
			finally
			{
				s.Position = start;
			}
		}
	}
}
