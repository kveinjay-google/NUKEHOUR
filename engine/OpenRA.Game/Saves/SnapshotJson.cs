using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OpenRA.Saves
{
	internal static class SnapshotJson
	{
		internal static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

		public static JsonObject Parse(byte[] bytes, SnapshotLimits limits)
		{
			if (SnapshotWireCodec.IsWire(bytes))
				return SnapshotWireCodec.Read(bytes, limits);
			Validate(bytes, limits);
			try
			{
				return Object(JsonNode.Parse(bytes, documentOptions: new JsonDocumentOptions { MaxDepth = limits.MaxJsonDepth }));
			}
			catch (JsonException exception) { throw new InvalidDataException("Invalid snapshot JSON.", exception); }
		}

		public static void Validate(byte[] bytes, SnapshotLimits limits)
		{
			if (SnapshotWireCodec.IsWire(bytes))
			{
				SnapshotWireCodec.Read(bytes, limits);
				return;
			}
			if (bytes == null || bytes.Length == 0 || bytes.Length > limits.MaxBytes)
				throw new InvalidDataException("Snapshot byte limit exceeded.");

			var reader = new Utf8JsonReader(bytes, new JsonReaderOptions { MaxDepth = limits.MaxJsonDepth });
			var containers = new Stack<HashSet<string>>();
			long strings = 0;
			var tokens = 0;
			try
			{
				while (reader.Read())
				{
					if (++tokens > limits.MaxJsonTokens)
						throw new InvalidDataException("Snapshot JSON token limit exceeded.");
					if (reader.TokenType == JsonTokenType.StartObject)
						containers.Push(new HashSet<string>(StringComparer.Ordinal));
					else if (reader.TokenType == JsonTokenType.StartArray)
						containers.Push(null);
					else if (reader.TokenType == JsonTokenType.EndObject || reader.TokenType == JsonTokenType.EndArray)
						containers.Pop();
					else if (reader.TokenType == JsonTokenType.PropertyName || reader.TokenType == JsonTokenType.String)
					{
						if ((long)reader.ValueSpan.Length > (long)limits.MaxStringBytes * 6)
							throw new InvalidDataException("Snapshot string limit exceeded.");
						var value = reader.GetString();
						var size = Utf8.GetByteCount(value);
						strings += size;
						if (size > limits.MaxStringBytes || strings > limits.MaxTotalStringBytes)
							throw new InvalidDataException("Snapshot string limit exceeded.");
						if (reader.TokenType == JsonTokenType.PropertyName && !containers.Peek().Add(value))
							throw new InvalidDataException("Duplicate snapshot JSON property.");
					}
					else if (reader.TokenType == JsonTokenType.Number && reader.ValueSpan.Length > 32)
						throw new InvalidDataException("Invalid snapshot metadata number.");
				}
			}
			catch (Exception exception) when (exception is JsonException || exception is DecoderFallbackException || exception is EncoderFallbackException || exception is InvalidOperationException)
			{
				throw new InvalidDataException("Invalid snapshot JSON.", exception);
			}
		}

		public static byte[] Write(JsonObject document, SnapshotLimits limits) => SnapshotWireCodec.Write(document, limits);

		public static JsonObject Object(JsonNode node) => node as JsonObject ?? throw new InvalidDataException("Expected a snapshot object.");
		public static JsonArray Array(JsonNode node) => node as JsonArray ?? throw new InvalidDataException("Expected a snapshot array.");
		public static string String(JsonNode node) => node is JsonValue value && value.TryGetValue<string>(out var result) ? result : throw new InvalidDataException("Expected a snapshot string.");
		public static int Int(JsonNode node) => node is JsonValue value && value.TryGetValue<int>(out var result) ? result : throw new InvalidDataException("Expected a snapshot integer.");
		public static bool Bool(JsonNode node) => node is JsonValue value && value.TryGetValue<bool>(out var result) ? result : throw new InvalidDataException("Expected a snapshot boolean.");

		// Avoid a params array per field and per scalar in the graph reader.
		public static void Properties(JsonObject node, string first, string second = null, string third = null, string fourth = null)
		{
			var count = fourth != null ? 4 : third != null ? 3 : second != null ? 2 : 1;
			if (node.Count != count || !node.ContainsKey(first) || (count >= 2 && !node.ContainsKey(second)) ||
				(count >= 3 && !node.ContainsKey(third)) || (count == 4 && !node.ContainsKey(fourth)))
				throw new InvalidDataException("Snapshot fields do not match their schema.");
		}

		public static void Properties(JsonObject node, params string[] names)
		{
			if (node.Count != names.Length)
				throw new InvalidDataException("Snapshot fields do not match their schema.");
			foreach (var name in names)
				if (!node.ContainsKey(name))
					throw new InvalidDataException("Snapshot fields do not match their schema.");
		}
	}

	internal sealed class SnapshotBudget
	{
		readonly SnapshotLimits limits;
		readonly HashSet<string> uniqueStrings = new HashSet<string>(StringComparer.Ordinal);
		long strings;
		long items;
		int values;
		long packedBytes;
		public SnapshotBudget(SnapshotLimits limits) { this.limits = limits; }
		public int ValueCount => values;
		public void Value(int depth)
		{
			if (depth > limits.MaxDepth || ++values > limits.MaxValues)
				throw new InvalidDataException("Snapshot graph depth or value limit exceeded.");
		}
		public void RepeatValues(int valueCount, int repetitions)
		{
			var repeated = (long)valueCount * repetitions;
			if (valueCount <= 0 || repetitions < 0 || values + repeated > limits.MaxValues)
				throw new InvalidDataException("Repeated snapshot graph value limit exceeded.");
			values += (int)repeated;
		}
		public void PackedValues(int count, int bytes, int depth)
		{
			if (count < 0 || bytes < 0 || depth > limits.MaxDepth || (long)values + count > limits.MaxValues ||
				packedBytes + bytes > limits.MaxBytes)
				throw new InvalidDataException("Packed snapshot graph or byte limit exceeded.");
			values += count;
			packedBytes += bytes;
		}
		public void Items(int count)
		{
			items += count;
			if (count < 0 || count > limits.MaxCollectionItems || items > limits.MaxTotalItems)
				throw new InvalidDataException("Snapshot collection limit exceeded.");
		}
		public void String(string value)
		{
			if (value == null)
				throw new InvalidDataException("A snapshot string is missing.");
			if (uniqueStrings.Contains(value))
				return;
			int count;
			try { count = SnapshotJson.Utf8.GetByteCount(value); }
			catch (EncoderFallbackException exception) { throw new InvalidDataException("Snapshot contains invalid Unicode.", exception); }
			strings += count;
			if (count > limits.MaxStringBytes || strings > limits.MaxTotalStringBytes)
				throw new InvalidDataException("Snapshot string limit exceeded.");
			uniqueStrings.Add(value);
		}
	}
}
