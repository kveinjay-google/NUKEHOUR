using System;
using System.IO;
using System.Linq;
using System.Text;
using ICSharpCode.SharpZipLib;
using ICSharpCode.SharpZipLib.Zip.Compression;

namespace OpenRA.Mods.RA2.Content
{
	internal static class DemoAssetValidator
	{
		static InvalidDataException Invalid(string detail) => new("Demo asset: " + detail);
		static uint Big(byte[] bytes, int p) => (uint)(bytes[p] << 24 | bytes[p + 1] << 16 | bytes[p + 2] << 8 | bytes[p + 3]);
		static uint Little(byte[] bytes, int p) => (uint)(bytes[p] | bytes[p + 1] << 8 | bytes[p + 2] << 16 | bytes[p + 3] << 24);
		static ushort Short(byte[] bytes, int p) => (ushort)(bytes[p] | bytes[p + 1] << 8);
		static uint Crc(byte[] bytes, int offset, int count)
		{
			var crc = uint.MaxValue;
			for (var i = offset; i < offset + count; i++)
			{
				crc ^= bytes[i];
				for (var bit = 0; bit < 8; bit++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xedb88320 : crc >> 1;
			}
			return ~crc;
		}

		public static void ValidatePng(byte[] bytes)
		{
			if (bytes.Length < 45 || !bytes.Take(8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) throw Invalid("PNG signature is invalid.");
			var p = 8; var header = false; var ended = false; var imageData = false; var width = 0; var height = 0; var channels = 0;
			using var compressed = new MemoryStream();
			while (p <= bytes.Length - 12)
			{
				var lengthValue = Big(bytes, p);
				if (lengthValue > bytes.Length - p - 12) throw Invalid("PNG chunk exceeds its bounds.");
				var length = (int)lengthValue; var type = Encoding.ASCII.GetString(bytes, p + 4, 4);
				if (Crc(bytes, p + 4, length + 4) != Big(bytes, p + 8 + length)) throw Invalid("PNG CRC mismatch.");
				if (!header && type != "IHDR") throw Invalid("PNG header must be first.");
				switch (type)
				{
					case "IHDR":
						if (header || length != 13) throw Invalid("Invalid PNG header.");
						var w = Big(bytes, p + 8); var h = Big(bytes, p + 12);
						if (w == 0 || h == 0 || w > 1024 || h > 1024 || bytes[p + 16] != 8 ||
							(bytes[p + 17] != 6 && bytes[p + 17] != 2) || bytes[p + 18] != 0 || bytes[p + 19] != 0 || bytes[p + 20] != 0)
							throw Invalid("PNG dimensions or format are unsupported.");
						width = (int)w; height = (int)h; channels = bytes[p + 17] == 6 ? 4 : 3; header = true; break;
					case "IDAT":
						if (length == 0 || ended) throw Invalid("Invalid PNG image data.");
						compressed.Write(bytes, p + 8, length); imageData = true; break;
					case "IEND":
						if (length != 0 || !imageData) throw Invalid("Invalid PNG end.");
						ended = true; break;
					default: throw Invalid("Unexpected PNG chunk.");
				}
				p += length + 12;
				if (ended) break;
			}
			if (!ended || p != bytes.Length) throw Invalid("PNG end is missing or trailing data exists.");
			try
			{
				var inflater = new Inflater(); inflater.SetInput(compressed.ToArray());
				var row = new byte[width * channels + 1];
				for (var y = 0; y < height; y++)
				{
					var read = 0;
					while (read < row.Length)
					{
						var n = inflater.Inflate(row, read, row.Length - read);
						if (n == 0) throw Invalid("PNG scanline is truncated."); read += n;
					}
					if (row[0] > 4) throw Invalid("PNG scanline filter is invalid.");
				}
				if (inflater.Inflate(new byte[1]) != 0 || !inflater.IsFinished || inflater.RemainingInput != 0)
					throw Invalid("PNG compression is truncated or decoded data exceeds its budget.");
			}
			catch (SharpZipBaseException e) { throw Invalid("Invalid PNG compression: " + e.Message); }
		}

		public static void ValidateWav(byte[] bytes)
		{
			if (bytes.Length < 44 || Encoding.ASCII.GetString(bytes, 0, 4) != "RIFF" || Encoding.ASCII.GetString(bytes, 8, 4) != "WAVE" ||
				Little(bytes, 4) != bytes.Length - 8) throw Invalid("Invalid WAV header.");
			var p = 12; var format = false; var data = false; uint rate = 0; uint byteRate = 0; var frame = 0;
			while (p <= bytes.Length - 8)
			{
				var type = Encoding.ASCII.GetString(bytes, p, 4); var lengthValue = Little(bytes, p + 4);
				if (lengthValue > bytes.Length - p - 8) throw Invalid("WAV chunk exceeds its bounds.");
				var length = (int)lengthValue;
				if (type == "fmt ")
				{
					if (format || data || length != 16 || Short(bytes, p + 8) != 1) throw Invalid("WAV must contain standard PCM audio.");
					var channels = Short(bytes, p + 10); rate = Little(bytes, p + 12); byteRate = Little(bytes, p + 16);
					var align = Short(bytes, p + 20); var bits = Short(bytes, p + 22);
					if (channels < 1 || channels > 2 || rate < 8000 || rate > 48000 || (bits != 8 && bits != 16)) throw Invalid("WAV format exceeds its limits.");
					frame = channels * bits / 8;
					if (align != frame || byteRate != rate * frame) throw Invalid("WAV PCM alignment is invalid."); format = true;
				}
				else if (type == "data")
				{
					if (!format || data || length == 0 || length % frame != 0 || lengthValue > byteRate * 10) throw Invalid("WAV duration or data is invalid."); data = true;
				}
				else throw Invalid("Unexpected WAV chunk.");
				p += 8 + length + (length & 1);
			}
			if (!format || !data || p != bytes.Length) throw Invalid("WAV is truncated or incomplete.");
		}
	}
}
