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
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using ICSharpCode.SharpZipLib.Checksum;
using ICSharpCode.SharpZipLib.Zip.Compression;
using ICSharpCode.SharpZipLib.Zip.Compression.Streams;
using OpenRA.Graphics;
using OpenRA.Primitives;

namespace OpenRA.FileFormats
{
	public class Png
	{
		static readonly byte[] Signature = { 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a };

		public int Width { get; }
		public int Height { get; }
		public Color[] Palette { get; }
		public byte[] Data { get; }
		public SpriteFrameType Type { get; }
		public Dictionary<string, string> EmbeddedData = new();

		public int PixelStride => Type == SpriteFrameType.Indexed8 ? 1 : Type == SpriteFrameType.Rgb24 ? 3 : 4;

		const int MaxImageBytes = 256 * 1024 * 1024;
		const int MaxTextBytes = 8 * 1024 * 1024;
		const int MaxTextChunks = 4096;

		// A complete zlib stream signals its own end. An extra request for input at
		// EOF means even a stream that produced the last pixel may lack its footer.
		sealed class CompressedImage : MemoryStream
		{
			byte[] rented;

			CompressedImage() { }

			CompressedImage(byte[] storage)
				: base(storage, 0, storage.Length, true, true)
			{
				rented = storage;
				SetLength(0);
			}

			public static CompressedImage Create(long remaining)
			{
				// All IDAT payloads together fit in the remaining file. Keep large
				// files and embedded PNGs off the pool to bound retained storage.
				if (remaining > 0 && remaining <= 512 * 1024)
					return new CompressedImage(ArrayPool<byte>.Shared.Rent((int)remaining));

				return new CompressedImage();
			}

			protected override void Dispose(bool disposing)
			{
				base.Dispose(disposing);
				if (disposing && rented != null)
				{
					ArrayPool<byte>.Shared.Return(rented, clearArray: true);
					rented = null;
				}
			}

			public override int Read(byte[] buffer, int offset, int count)
			{
				if (count != 0 && Position == Length)
					throw new InvalidDataException("Truncated PNG compressed data.");

				return base.Read(buffer, offset, count);
			}

			public override int Read(Span<byte> buffer)
			{
				if (!buffer.IsEmpty && Position == Length)
					throw new InvalidDataException("Truncated PNG compressed data.");

				return base.Read(buffer);
			}

			public void Append(Stream stream, int count)
			{
				if (count > MaxImageBytes - Length)
					throw new InvalidDataException("PNG compressed data exceeds the size limit.");

				var offset = (int)Length;
				SetLength(offset + count);
				stream.ReadBytes(GetBuffer(), offset, count);
			}
		}

		public Png(Stream s)
		{
			if (!Verify(s))
				throw new InvalidDataException("PNG Signature is bogus");

			s.Position += 8;
			var headerParsed = false;
			var end = s.Length;
			var textBytes = 0;
			var textChunks = 0;
			using var data = CompressedImage.Create(end - s.Position);
			Type = SpriteFrameType.Rgba32;

			byte bitDepth = 8;
			while (true)
			{
				var length = IPAddress.NetworkToHostOrder(s.ReadInt32());
				var type = s.ReadASCII(4);
				if (!headerParsed && type != "IHDR")
					throw new InvalidDataException("Invalid PNG file - header does not appear first.");
				if (length < 0)
					throw new InvalidDataException("Invalid PNG chunk length.");
				if (length > end - s.Position - 4)
					throw new EndOfStreamException();

				switch (type)
				{
					case "IHDR":
					{
						if (headerParsed)
							throw new InvalidDataException("Invalid PNG file - duplicate header.");
						if (length != 13)
							throw new InvalidDataException("Invalid PNG header length.");

						Width = IPAddress.NetworkToHostOrder(s.ReadInt32());
						Height = IPAddress.NetworkToHostOrder(s.ReadInt32());
						bitDepth = s.ReadUInt8();
						var colorType = (PngColorType)s.ReadUInt8();
						if (IsPaletted(bitDepth, colorType))
							Type = SpriteFrameType.Indexed8;
						else if (colorType == PngColorType.Color)
							Type = SpriteFrameType.Rgb24;

						if (Width <= 0 || Height <= 0 || (long)Width * Height > MaxImageBytes / PixelStride)
							throw new InvalidDataException("Invalid or oversized PNG dimensions.");
						if (s.ReadUInt8() != 0)
							throw new InvalidDataException("Compression method not supported");
						if (s.ReadUInt8() != 0)
							throw new InvalidDataException("Filter method not supported");
						if (s.ReadUInt8() != 0)
							throw new InvalidDataException("Interlacing not supported");

						headerParsed = true;
						break;
					}

					case "PLTE":
					{
						if (length == 0 || length > 768 || length % 3 != 0 ||
							(Type == SpriteFrameType.Indexed8 && length / 3 > 1 << bitDepth))
							throw new InvalidDataException("Invalid PNG palette length.");

						var colors = s.ReadBytes(length);
						Palette = new Color[length / 3];
						for (var i = 0; i < Palette.Length; i++)
							Palette[i] = Color.FromArgb(colors[i * 3], colors[i * 3 + 1], colors[i * 3 + 2]);

						break;
					}

					case "tRNS":
					{
						if (Type != SpriteFrameType.Indexed8 || Palette == null || length > Palette.Length)
							throw new InvalidDataException("Invalid PNG palette transparency.");

						for (var i = 0; i < length; i++)
							Palette[i] = Color.FromArgb(s.ReadUInt8(), Palette[i]);

						break;
					}

					case "IDAT":
						data.Append(s, length);
						break;

					case "tEXt":
					{
						if (++textChunks > MaxTextChunks || length > MaxTextBytes - textBytes)
							throw new InvalidDataException("Excessive PNG metadata.");

						textBytes += length;
						var text = s.ReadBytes(length);
						var separator = Array.IndexOf(text, (byte)0);
						if (separator <= 0)
							throw new InvalidDataException("Invalid PNG text keyword.");

						// Repeated keywords are valid. Keep the latest value, but count
						// every chunk toward both limits before allocating its contents.
						var key = Encoding.ASCII.GetString(text, 0, separator);
						EmbeddedData[key] = Encoding.ASCII.GetString(text, separator + 1, length - separator - 1);
						break;
					}

					case "IEND":
					{
						if (length != 0 || data.Length == 0 || (Type == SpriteFrameType.Indexed8 && Palette == null))
							throw new InvalidDataException("Missing or invalid PNG data.");

						s.ReadInt32(); // CRC
						Data = new byte[Width * Height * PixelStride];
						data.Position = 0;
						try
						{
#if NET6_0_OR_GREATER
							using var zlib = new System.IO.Compression.ZLibStream(data, System.IO.Compression.CompressionMode.Decompress);
							// Batch filter bytes and short rows across native inflate calls.
							using var ds = new BufferedStream(zlib, Math.Min(16 * 1024, Data.Length + Height));
#else
							using var ds = new InflaterInputStream(data);
#endif
							ReadRows(ds, bitDepth);
							if (ds.ReadByte() != -1)
								throw new InvalidDataException("Excess PNG image data.");
						}
						catch (EndOfStreamException ex)
						{
							throw new InvalidDataException("Truncated PNG image data.", ex);
						}

						return;
					}

					default:
						s.Position += length;
						break;
				}

				s.ReadInt32(); // CRC
			}
		}

		void ReadRows(Stream ds, byte bitDepth)
		{
			var pxStride = PixelStride;
			var rowStride = Width * pxStride;
			var pixelsPerByte = 8 / bitDepth;
			var sourceRowStride = (rowStride + pixelsPerByte - 1) / pixelsPerByte;
			Span<byte> prevLine = default;
			for (var y = 0; y < Height; y++)
			{
				var filter = (PngFilter)ds.ReadUInt8();
				ds.ReadBytes(Data, y * rowStride, sourceRowStride);
				var line = Data.AsSpan(y * rowStride, sourceRowStride);

				// PNG defines the row above the image as all zero. Handle its
				// predictors directly so even a very wide image needs no extra row.
				switch (filter)
				{
					case PngFilter.None:
					case PngFilter.Up when y == 0:
						break;
					case PngFilter.Sub:
					case PngFilter.Paeth when y == 0:
						for (var i = pxStride; i < sourceRowStride; i++)
							line[i] += line[i - pxStride];
						break;
					case PngFilter.Up:
						for (var i = 0; i < sourceRowStride; i++)
							line[i] += prevLine[i];
						break;
					case PngFilter.Average when y == 0:
						for (var i = pxStride; i < sourceRowStride; i++)
							line[i] += Average(line[i - pxStride], 0);
						break;
					case PngFilter.Average:
						for (var i = 0; i < pxStride; i++)
							line[i] += Average(0, prevLine[i]);
						for (var i = pxStride; i < sourceRowStride; i++)
							line[i] += Average(line[i - pxStride], prevLine[i]);
						break;
					case PngFilter.Paeth:
						for (var i = 0; i < pxStride; i++)
							line[i] += Paeth(0, prevLine[i], 0);
						for (var i = pxStride; i < sourceRowStride; i++)
							line[i] += Paeth(line[i - pxStride], prevLine[i], prevLine[i - pxStride]);
						break;
					default:
						throw new InvalidDataException("Unsupported PNG filter.");
				}

				prevLine = line;
			}

			// Filters reference the previous packed bytes, including any padding
			// bits. Expand indexed pixels in place only after unfiltering every row.
			if (bitDepth < 8)
			{
				var mask = (1 << bitDepth) - 1;
				for (var y = 0; y < Height; y++)
				{
					var line = Data.AsSpan(y * rowStride, rowStride);
					for (var x = Width - 1; x >= 0; x--)
						line[x] = (byte)((line[x / pixelsPerByte] >> (8 - (x % pixelsPerByte + 1) * bitDepth)) & mask);
				}
			}

			static byte Average(byte a, byte b) => (byte)((a + b) / 2);

			static byte Paeth(byte a, byte b, byte c)
			{
				// The nearest of left, above and upper-left switches at the
				// one-third points between left and above. At a tie the PNG
				// specification prefers either direct neighbor over upper-left.
				var low = Math.Min(a, b);
				var high = Math.Max(a, b);
				var threshold = 3 * c - (a + b);
				return threshold <= low ? high : threshold >= high ? low : c;
			}
		}

		public Png(byte[] data, SpriteFrameType type, int width, int height, Color[] palette = null,
			Dictionary<string, string> embeddedData = null)
		{
			var expectLength = width * height;
			if (palette == null)
				expectLength *= 4;

			if (data.Length != expectLength)
				throw new InvalidDataException("Input data does not match expected length");

			Type = type;
			Width = width;
			Height = height;

			switch (type)
			{
				case SpriteFrameType.Indexed8:
				case SpriteFrameType.Rgba32:
				case SpriteFrameType.Rgb24:
				{
					// Data is already in a compatible format
					Data = data;
					if (type == SpriteFrameType.Indexed8)
						Palette = palette;

					break;
				}

				case SpriteFrameType.Bgra32:
				case SpriteFrameType.Bgr24:
				{
					// Convert to big endian
					Data = new byte[data.Length];
					var stride = PixelStride;
					for (var i = 0; i < width * height; i++)
					{
						Data[stride * i] = data[stride * i + 2];
						Data[stride * i + 1] = data[stride * i + 1];
						Data[stride * i + 2] = data[stride * i + 0];

						if (type == SpriteFrameType.Bgra32)
							Data[stride * i + 3] = data[stride * i + 3];
					}

					break;
				}

				default:
					throw new InvalidDataException($"Unhandled SpriteFrameType {type}");
			}

			if (embeddedData != null)
				EmbeddedData = embeddedData;
		}

		public static bool Verify(Stream s)
		{
			var pos = s.Position;
			var isPng = Signature.Aggregate(true, (current, t) => current && s.ReadUInt8() == t);
			s.Position = pos;
			return isPng;
		}

		[Flags]
		enum PngColorType : byte { Indexed = 1, Color = 2, Alpha = 4 }
		enum PngFilter : byte { None, Sub, Up, Average, Paeth }

		static bool IsPaletted(byte bitDepth, PngColorType colorType)
		{
			if ((bitDepth == 1 || bitDepth == 2 || bitDepth == 4 || bitDepth == 8) && colorType == (PngColorType.Indexed | PngColorType.Color))
				return true;

			if (bitDepth == 8 && colorType == (PngColorType.Color | PngColorType.Alpha))
				return false;

			if (bitDepth == 8 && colorType == PngColorType.Color)
				return false;

			throw new InvalidDataException("Unknown pixel format");
		}

		static void WritePngChunk(Stream output, string type, Stream input)
		{
			input.Position = 0;

			var typeBytes = Encoding.ASCII.GetBytes(type);
			output.Write(IPAddress.HostToNetworkOrder((int)input.Length));
			output.Write(typeBytes);

			var data = input.ReadAllBytes();
			output.Write(data);

			var crc32 = new Crc32();
			crc32.Update(typeBytes);
			crc32.Update(data);
			output.Write(IPAddress.NetworkToHostOrder((int)crc32.Value));
		}

		public byte[] Save()
		{
			using (var output = new MemoryStream())
			{
				output.Write(Signature);
				using (var header = new MemoryStream())
				{
					header.Write(IPAddress.HostToNetworkOrder(Width));
					header.Write(IPAddress.HostToNetworkOrder(Height));
					header.WriteByte(8); // Bit depth

					var colorType = Type == SpriteFrameType.Indexed8 ? PngColorType.Indexed | PngColorType.Color :
						Type == SpriteFrameType.Rgb24 ? PngColorType.Color : PngColorType.Color | PngColorType.Alpha;
					header.WriteByte((byte)colorType);

					header.WriteByte(0); // Compression
					header.WriteByte(0); // Filter
					header.WriteByte(0); // Interlacing

					WritePngChunk(output, "IHDR", header);
				}

				var alphaPalette = false;
				if (Palette != null)
				{
					using (var palette = new MemoryStream())
					{
						foreach (var c in Palette)
						{
							palette.WriteByte(c.R);
							palette.WriteByte(c.G);
							palette.WriteByte(c.B);
							alphaPalette |= c.A > 0;
						}

						WritePngChunk(output, "PLTE", palette);
					}
				}

				if (alphaPalette)
				{
					using (var alpha = new MemoryStream())
					{
						foreach (var c in Palette)
							alpha.WriteByte(c.A);

						WritePngChunk(output, "tRNS", alpha);
					}
				}

				using (var data = new MemoryStream())
				{
					using (var compressed = new DeflaterOutputStream(data, new Deflater(Deflater.BEST_COMPRESSION)))
					{
						var rowStride = Width * PixelStride;
						for (var y = 0; y < Height; y++)
						{
							// Assuming no filtering for simplicity
							const byte FilterType = 0;
							compressed.WriteByte(FilterType);
							compressed.Write(Data, y * rowStride, rowStride);
						}

						compressed.Flush();
						compressed.Finish();

						WritePngChunk(output, "IDAT", data);
					}
				}

				foreach (var kv in EmbeddedData)
				{
					using (var text = new MemoryStream())
					{
						text.Write(Encoding.ASCII.GetBytes(kv.Key + (char)0 + kv.Value));
						WritePngChunk(output, "tEXt", text);
					}
				}

				WritePngChunk(output, "IEND", new MemoryStream());
				return output.ToArray();
			}
		}

		public void Save(string path)
		{
			File.WriteAllBytes(path, Save());
		}
	}
}
