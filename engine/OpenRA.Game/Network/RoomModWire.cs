using System;
using System.IO;
using System.Text.Json;
using System.Text;
using System.Collections.Generic;

namespace OpenRA.Network
{
	public sealed class RoomModWire
	{
		// Base64 plus JSON must fit the existing 128 KiB immediate-order envelope.
		public const int ChunkBytes = 48 * 1024;
		public string Kind { get; set; } = "";
		public long Epoch { get; set; }
		public string Id { get; set; } = "";
		public string Version { get; set; } = "";
		public string Digest { get; set; } = "";
		public string ArchiveHash { get; set; } = "";
		public long Length { get; set; }
		public long Offset { get; set; }
		public string Data { get; set; } = "";
		public string Runtime { get; set; } = "";
		public string Map { get; set; } = "";
		public string Reason { get; set; } = "";
		public string Serialize()
		{
			using var stream = new MemoryStream();
			using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
			{
				writer.WriteStartObject();
				writer.WriteString(nameof(Kind), Kind);
				writer.WriteString(nameof(Id), Id);
				writer.WriteString(nameof(Version), Version);
				writer.WriteString(nameof(Digest), Digest);
				writer.WriteString(nameof(ArchiveHash), ArchiveHash);
				writer.WriteString(nameof(Data), Data);
				writer.WriteString(nameof(Runtime), Runtime);
				writer.WriteString(nameof(Map), Map);
				writer.WriteString(nameof(Reason), Reason);
				writer.WriteNumber(nameof(Epoch), Epoch);
				writer.WriteNumber(nameof(Length), Length);
				writer.WriteNumber(nameof(Offset), Offset);
				writer.WriteEndObject();
			}
			return Encoding.UTF8.GetString(stream.ToArray());
		}
		public static RoomModWire Parse(string text)
		{
			if (text == null || text.Length > 70000) throw new InvalidDataException("Invalid Mod message size");
			using var document = JsonDocument.Parse(text, new JsonDocumentOptions { MaxDepth = 4 });
			if (document.RootElement.ValueKind != JsonValueKind.Object) throw new InvalidDataException("Invalid Mod message root");
			var message = new RoomModWire(); var seen = new HashSet<string>(StringComparer.Ordinal);
			foreach (var property in document.RootElement.EnumerateObject())
			{
				if (!seen.Add(property.Name)) throw new InvalidDataException("Duplicate Mod message property");
				switch (property.Name)
				{
					case nameof(Kind): message.Kind = property.Value.GetString(); break;
					case nameof(Id): message.Id = property.Value.GetString(); break;
					case nameof(Version): message.Version = property.Value.GetString(); break;
					case nameof(Digest): message.Digest = property.Value.GetString(); break;
					case nameof(ArchiveHash): message.ArchiveHash = property.Value.GetString(); break;
					case nameof(Data): message.Data = property.Value.GetString(); break;
					case nameof(Runtime): message.Runtime = property.Value.GetString(); break;
					case nameof(Map): message.Map = property.Value.GetString(); break;
					case nameof(Reason): message.Reason = property.Value.GetString(); break;
					case nameof(Epoch): message.Epoch = property.Value.GetInt64(); break;
					case nameof(Length): message.Length = property.Value.GetInt64(); break;
					case nameof(Offset): message.Offset = property.Value.GetInt64(); break;
					default: throw new InvalidDataException("Unknown Mod message property");
				}
			}
			if (message == null || message.Epoch < 0 || message.Length < 0 || message.Length > RoomModDownload.MaximumArchive ||
				message.Offset < 0 || message.Offset > RoomModDownload.MaximumArchive ||
				!Short(message.Kind, 24) || !Short(message.Id, 128) || !Short(message.Version, 128) || !Short(message.Digest, 64) ||
				!Short(message.ArchiveHash, 64) || !Short(message.Runtime, 1024) || !Short(message.Map, 64) || !Short(message.Reason, 512) || !Short(message.Data, 65536))
				throw new InvalidDataException("Invalid Mod message");
			return message;
		}
		static bool Short(string value, int length) => value != null && value.Length <= length;
		public byte[] Chunk()
		{
			var bytes = Convert.FromBase64String(Data);
			if (bytes.Length == 0 || bytes.Length > ChunkBytes) throw new InvalidDataException("Invalid Mod chunk size");
			return bytes;
		}
		public static string ReadChunk(string path, long offset)
		{
			using var stream = File.OpenRead(path);
			if (offset < 0 || offset >= stream.Length) throw new InvalidDataException("Invalid Mod chunk offset");
			stream.Position = offset;
			var bytes = new byte[Math.Min(ChunkBytes, stream.Length - offset)];
			var count = 0;
			while (count < bytes.Length)
			{
				var n = stream.Read(bytes, count, bytes.Length - count);
				if (n == 0) throw new EndOfStreamException(); count += n;
			}
			return Convert.ToBase64String(bytes);
		}
	}
}
