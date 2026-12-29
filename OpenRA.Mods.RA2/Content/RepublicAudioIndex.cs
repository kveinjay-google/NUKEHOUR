using System;
using System.IO;
using System.Text;

namespace OpenRA.Mods.RA2.Content
{
	public static class RepublicAudioIndex
	{
		public static void Validate(Stream index, long bagLength)
		{
			if (index.Length < 12 || index.Length > 4 * 1024 * 1024 || bagLength < 0 || bagLength > 512L * 1024 * 1024)
				throw new InvalidDataException("Mod audio package exceeds bounded limits.");
			using var reader = new BinaryReader(index, Encoding.ASCII, true);
			if (reader.ReadUInt32() != 0x41424147 || reader.ReadInt32() != 2) throw new InvalidDataException("Invalid Mod audio index header.");
			var count = reader.ReadInt32();
			if (count < 0 || count > 65536 || 12L + 36L * count != index.Length) throw new InvalidDataException("Invalid bounded Mod audio index count.");
			for (var i = 0; i < count; i++)
			{
				var bytes = reader.ReadBytes(16);
				var length = Array.IndexOf(bytes, (byte)0);
				if (length <= 0 || !LegacyMapRuleCompatibility.IsCandidateSection(Encoding.ASCII.GetString(bytes, 0, length))) throw new InvalidDataException("Invalid Mod audio sample name.");
				var offset = reader.ReadUInt32(); var size = reader.ReadUInt32(); var rate = reader.ReadUInt32(); var flags = reader.ReadUInt32(); var chunk = reader.ReadUInt32();
				if ((long)offset + size > bagLength || rate == 0 || rate > 192000 || flags > 15 || ((flags & 8) != 0 && (chunk < 4 || chunk > 65536)))
					throw new InvalidDataException("Invalid Mod audio sample bounds.");
			}
			index.Position = 0;
		}
	}
}
