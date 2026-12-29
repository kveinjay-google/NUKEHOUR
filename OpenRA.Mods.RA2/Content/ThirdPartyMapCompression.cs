using System;
using System.IO;
using OpenRA.Mods.Cnc.FileFormats;

namespace OpenRA.Mods.RA2.Content
{
	/// <summary>Managed, bounded decoding for untrusted RA2 map packs. Never calls the unsafe retail LZO decoder.</summary>
	public static class ThirdPartyMapCompression
	{
		public static byte[] DecodeLzoBlock(byte[] source, int expectedLength)
		{
			if (source == null || source.Length < 3 || source.Length > 65535 || expectedLength < 1 || expectedLength > 65535)
				throw new InvalidDataException("Invalid LZO block limits.");
			var output = new byte[expectedLength]; var input = 0; var written = 0; int length; int match;
			byte Read() { if (input >= source.Length) throw new InvalidDataException("Truncated LZO block."); return source[input++]; }
			int Word() { var low = Read(); return low | (Read() << 8); }
			void Literal(int count)
			{
				if (count < 0 || count > source.Length - input || count > output.Length - written) throw new InvalidDataException("LZO literal exceeds block bounds.");
				Array.Copy(source, input, output, written, count); input += count; written += count;
			}
			void Match(int position, int count)
			{
				if (position < 0 || position >= written || count < 0 || count > output.Length - written) throw new InvalidDataException("LZO match exceeds block bounds.");
				for (var i = 0; i < count; i++) output[written++] = output[position++];
			}
			int Extended(int initial)
			{
				var count = initial; byte next;
				while ((next = Read()) == 0) { count += 255; if (count > expectedLength) throw new InvalidDataException("LZO length exceeds output budget."); }
				return count + next;
			}
			if (source[0] > 17)
			{
				length = Read() - 17; Literal(length);
				if (length < 4) { length = Read(); goto match; }
				goto first_literal;
			}
		outer:
			length = Read();
			if (length >= 16) goto match;
			if (length == 0) length = Extended(15);
			Literal(length + 3);
		first_literal:
			length = Read();
			if (length >= 16) goto match;
			match = written - 1 - 0x800 - (length >> 2) - (Read() << 2);
			Match(match, 3); goto match_done;
		match:
			if (length >= 64)
			{
				match = written - 1 - ((length >> 2) & 7) - (Read() << 3);
				Match(match, (length >> 5) + 1);
			}
			else if (length >= 32)
			{
				length &= 31; if (length == 0) length = Extended(31);
				match = written - 1 - (Word() >> 2); Match(match, length + 2);
			}
			else if (length >= 16)
			{
				match = written - ((length & 8) << 11);
				length &= 7; if (length == 0) length = Extended(7);
				match -= Word() >> 2;
				if (match == written)
				{
					if (length != 1 || input != source.Length || written != output.Length) throw new InvalidDataException("LZO end marker/decoded length mismatch.");
					return output;
				}
				Match(match - 0x4000, length + 2);
			}
			else
			{
				match = written - 1 - (length >> 2) - (Read() << 2); Match(match, 2);
			}
		match_done:
			length = source[input - 2] & 3;
			if (length == 0) goto outer;
			Literal(length); length = Read(); goto match;
		}

		public static byte[] UnpackTileRecords(byte[] source, int maximumCells)
		{
			if (source == null || maximumCells < 1 || maximumCells > 512 * 512)
				throw new InvalidDataException("Invalid terrain record budget.");
			var input = 0; var length = 0;
			while (input < source.Length)
			{
				if (source.Length - input < 4) throw new InvalidDataException("Truncated terrain compression header.");
				var packed = source[input] | source[input + 1] << 8;
				var unpacked = source[input + 2] | source[input + 3] << 8;
				input += 4;
				if (packed == 0 && unpacked == 0 && input == source.Length) break;
				if (packed < 1 || unpacked < 1 || packed > source.Length - input || unpacked > maximumCells * 11 + 4 - length)
					throw new InvalidDataException("Terrain compression block exceeds record budget.");
				length += unpacked; input += packed;
			}
			var footer = length % 11 == 4 ? 4 : 0;
			if (length <= footer || (length - footer) % 11 != 0)
				throw new InvalidDataException("Terrain contains an incomplete cell record.");
			var output = new byte[length];
			Unpack(source, output, true);
			if (footer != 0 && !Array.TrueForAll(output[(length - footer)..], b => b == 0))
				throw new InvalidDataException("Invalid terrain footer.");
			return footer == 0 ? output : output[..(length - footer)];
		}

		public static void Unpack(byte[] source, byte[] output, bool lzo, int optionalZeroPadding = 0)
		{
			if (source == null || output == null || optionalZeroPadding is not (0 or 4) || optionalZeroPadding != 0 && (!lzo || output.Length <= optionalZeroPadding))
				throw new InvalidDataException("Invalid optional map-pack footer limits.");
			var input = 0; var written = 0;
			while (written < output.Length)
			{
				// IsoMapPack consumers reserve four optional footer bytes after all
				// cell records. Some editors omit that footer entirely. Accept only
				// this exact consumer-authorized padding, never missing cell data.
				if (optionalZeroPadding != 0 && output.Length - written == optionalZeroPadding &&
					(input == source.Length || source.Length - input == 4 && Array.TrueForAll(source[input..], b => b == 0)))
				{
					Array.Clear(output, written, optionalZeroPadding);
					return;
				}
				if (source.Length - input < 4) throw new InvalidDataException("Truncated map compression header.");
				var packed = source[input] | (source[input + 1] << 8);
				var unpacked = source[input + 2] | (source[input + 3] << 8); input += 4;
				if (packed < 1 || unpacked < 1 || packed > source.Length - input || unpacked > output.Length - written)
					throw new InvalidDataException($"Map compression block exceeds bounds: compressed {packed}, decoded {unpacked}, remaining {output.Length - written}.");
				var block = new byte[packed]; Array.Copy(source, input, block, 0, packed);
				byte[] decoded;
				if (lzo) decoded = DecodeLzoBlock(block, unpacked);
				else
				{
					decoded = new byte[unpacked];
					try { if (LCWCompression.DecodeInto(block, decoded) != unpacked) throw new InvalidDataException("LCW decoded length mismatch."); }
					catch (Exception e) when (e is IndexOutOfRangeException || e is ArgumentException) { throw new InvalidDataException("Invalid LCW block.", e); }
				}
				Array.Copy(decoded, 0, output, written, unpacked); input += packed; written += unpacked;
			}
			// The input may include a final zero-sized block header.
			if (input != source.Length && !(source.Length - input == 4 && Array.TrueForAll(source[input..], b => b == 0)))
				throw new InvalidDataException("Trailing data in compressed map pack.");
		}
	}
}
