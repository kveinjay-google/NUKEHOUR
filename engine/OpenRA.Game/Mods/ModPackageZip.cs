using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using static OpenRA.Mods.ModPackageFormat;

namespace OpenRA.Mods
{
	// Validate the envelope before ZipArchive can interpret it. This deliberately rejects ambiguous ZIP features.
	internal static class ModPackageZip
	{
		internal static void Validate(FileStream stream)
		{
			Require(stream.Length >= 22 && stream.Length <= MaxArchive, "Archive size limit");
			using var r = new BinaryReader(stream, Encoding.UTF8, true);
			var tailSize = (int)Math.Min(stream.Length, 65557);
			stream.Position = stream.Length - tailSize;
			var tail = r.ReadBytes(tailSize); var end = -1;
			for (var i = tail.Length - 22; i >= 0; i--)
				if (BitConverter.ToUInt32(tail, i) == 0x06054b50 && i + 22 + BitConverter.ToUInt16(tail, i + 20) == tail.Length) { end = i; break; }
			Require(end >= 0, "Missing ZIP end record");
			Require(BitConverter.ToUInt16(tail, end + 4) == 0 && BitConverter.ToUInt16(tail, end + 6) == 0, "Multivolume ZIP unsupported");
			var count = BitConverter.ToUInt16(tail, end + 10);
			var centralSize = BitConverter.ToUInt32(tail, end + 12); var centralOffset = BitConverter.ToUInt32(tail, end + 16);
			Require(count > 0 && count <= MaxEntries && count == BitConverter.ToUInt16(tail, end + 8) && (long)centralOffset + centralSize == stream.Length - tailSize + end, "ZIP64, inconsistent directory or entry limit");
			var names = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
			var spelling = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			var regions = new List<(long Start, long End)>();
			stream.Position = centralOffset;
			long total = 0;
			for (var i = 0; i < count; i++)
			{
				Require(r.ReadUInt32() == 0x02014b50, "Invalid central entry");
				r.ReadUInt16(); var version = r.ReadUInt16(); var flags = r.ReadUInt16(); var method = r.ReadUInt16();
				r.ReadUInt32(); var crc = r.ReadUInt32(); var compressed = r.ReadUInt32(); var size = r.ReadUInt32();
				var nameLength = r.ReadUInt16(); var extraLength = r.ReadUInt16(); var commentLength = r.ReadUInt16();
				var disk = r.ReadUInt16(); r.ReadUInt16(); var attributes = r.ReadUInt32(); var offset = r.ReadUInt32();
				Require(version <= 20 && disk == 0 && (flags & ~0x080e) == 0 && (method == 0 || method == 8) && compressed != uint.MaxValue && size <= MaxFile, "Unsupported ZIP envelope");
				var nameBytes = r.ReadBytes(nameLength); Require(nameBytes.Length == nameLength, "Truncated ZIP name");
				foreach (var b in nameBytes) Require(b < 128, "Non-ASCII ZIP name");
				var name = Encoding.ASCII.GetString(nameBytes); var directory = name.EndsWith("/", StringComparison.Ordinal); var path = directory ? name.Substring(0, name.Length - 1) : name;
				Path(path); Require(names.TryAdd(path, directory), "Duplicate/colliding ZIP path");
				var type = (attributes >> 16) & 0xf000;
				Require(type == 0 || type == (directory ? 0x4000u : 0x8000u), "Link or special file unsupported");
				Require((attributes & 0x400) == 0 && (directory || (attributes & 0x10) == 0), "Invalid file attributes");
				Extra(r.ReadBytes(extraLength)); Require(r.ReadBytes(commentLength).Length == commentLength, "Truncated ZIP comment");
				var next = stream.Position;
				Require(next <= (long)centralOffset + centralSize && offset < centralOffset, "ZIP offset outside payload");
				stream.Position = offset;
				Require(r.ReadUInt32() == 0x04034b50 && r.ReadUInt16() == version && r.ReadUInt16() == flags && r.ReadUInt16() == method, "Local/central header mismatch");
				r.ReadUInt32(); var localCrc = r.ReadUInt32(); var localCompressed = r.ReadUInt32(); var localSize = r.ReadUInt32();
				var localNameLength = r.ReadUInt16(); var localExtraLength = r.ReadUInt16();
				Require(Encoding.ASCII.GetString(r.ReadBytes(localNameLength)) == name, "Local path mismatch"); Extra(r.ReadBytes(localExtraLength));
				Require((flags & 8) != 0 || (localCrc == crc && localCompressed == compressed && localSize == size), "Local size mismatch");
				var payloadEnd = stream.Position + compressed;
				Require(payloadEnd <= centralOffset, "Overlapping ZIP payload");
				if ((flags & 8) != 0)
				{
					stream.Position = payloadEnd; var descriptorCrc = r.ReadUInt32(); if (descriptorCrc == 0x08074b50) descriptorCrc = r.ReadUInt32();
					Require(descriptorCrc == crc && r.ReadUInt32() == compressed && r.ReadUInt32() == size, "Invalid ZIP data descriptor"); payloadEnd = stream.Position;
				}
				Require(payloadEnd <= centralOffset && (!directory || (size == 0 && (method == 8 || compressed == 0))), "Directory payload or bad boundary");
				regions.Add((offset, payloadEnd)); total += size; Require(total <= MaxTotal, "ZIP total exceeds limit");
				var parts = path.Split('/'); var prefix = "";
				foreach (var part in parts)
				{
					prefix = prefix.Length == 0 ? part : prefix + "/" + part;
					Require(!spelling.TryGetValue(prefix, out var existing) || existing == prefix, "Case-colliding directory"); spelling[prefix] = prefix;
				}
				stream.Position = next;
			}
			Require(stream.Position == (long)centralOffset + centralSize, "Unexpected central data");
			foreach (var path in names.Keys)
			{
				var parent = path;
				while (parent.Contains('/')) { parent = parent.Substring(0, parent.LastIndexOf('/')); Require(!names.TryGetValue(parent, out var isDirectory) || isDirectory, "File/directory conflict"); }
			}
			regions.Sort((a, b) => a.Start.CompareTo(b.Start)); long endOfPrevious = 0;
			foreach (var region in regions) { Require(region.Start == endOfPrevious, "Overlapping or extraneous ZIP payload"); endOfPrevious = region.End; }
			Require(endOfPrevious == centralOffset, "Unexpected pre-directory payload"); stream.Position = 0;
		}
		static void Extra(byte[] bytes)
		{
			var p = 0;
			while (p < bytes.Length)
			{
				Require(p + 4 <= bytes.Length, "Truncated ZIP extra"); var type = BitConverter.ToUInt16(bytes, p); var length = BitConverter.ToUInt16(bytes, p + 2); p += 4;
				Require(type == 0x5455 || type == 0x000a || type == 0x7875, "Unsupported ZIP extra (including ZIP64/links)"); p += length; Require(p <= bytes.Length, "Truncated ZIP extra value");
			}
		}
	}
}
