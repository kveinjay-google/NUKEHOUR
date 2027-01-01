using System;
using System.Buffers;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OpenRA.Saves
{
	// This is a storage encoding of the existing JSON contract. It preserves every
	// node and passes the decoded document through the same trusted graph reader.
	internal static class SnapshotWireCodec
	{
		static readonly byte[] Header = { (byte)'O', (byte)'R', (byte)'A', (byte)'S', (byte)'N', (byte)'P', (byte)'B', 1 };
		enum Token : byte { Null, False, True, Integer, Number, String, Array, Object }

		public static bool IsWire(byte[] bytes) => bytes != null && bytes.AsSpan().StartsWith(Header.AsSpan(0, Header.Length - 1));

		public static byte[] Write(JsonObject document, SnapshotLimits limits)
		{
			if (document == null)
				throw new InvalidDataException("A snapshot document is missing.");
			try
			{
				using var writer = new Writer(limits);
				return writer.Write(document);
			}
			catch (Exception exception) when (exception is EncoderFallbackException || exception is JsonException)
			{
				throw new InvalidDataException("Invalid snapshot wire value.", exception);
			}
		}

		public static JsonObject Read(byte[] bytes, SnapshotLimits limits)
		{
			CheckHeader(bytes, limits);
			try
			{
				return new Reader(bytes, limits).Read();
			}
			catch (Exception exception) when (exception is DecoderFallbackException || exception is JsonException)
			{
				throw new InvalidDataException("Invalid snapshot wire value.", exception);
			}
		}

		public static GraphDocument IndexGraph(byte[] bytes, SnapshotLimits limits, Action checkpoint = null, Action<int> progress = null)
		{
			CheckHeader(bytes, limits);
			// Both passes use one immutable copy, including while trusted migrations run.
			try { return new Reader((byte[])bytes.Clone(), limits, checkpoint, progress).IndexGraph(); }
			catch (Exception exception) when (exception is DecoderFallbackException || exception is JsonException)
			{
				throw new InvalidDataException("Invalid snapshot wire value.", exception);
			}
		}

		static void CheckHeader(byte[] bytes, SnapshotLimits limits)
		{
			if (bytes == null || bytes.Length < Header.Length || bytes.Length > limits.MaxBytes ||
				!IsWire(bytes) || (bytes[7] != 1 && bytes[7] != 2))
				throw new InvalidDataException("Invalid snapshot wire header or byte limit.");
		}

		internal readonly struct RecordHeader
		{
			public readonly int Offset;
			public readonly int Id;
			public readonly string Type;
			public readonly int Schema;
			public RecordHeader(int offset, int id, string type, int schema)
			{ Offset = offset; Id = id; Type = type; Schema = schema; }
		}

		internal struct Leaf
		{
			public string Kind;
			public string Text;
			public string ScalarType;
			public int Reference;
		}

		internal sealed class GraphDocument
		{
			readonly Func<int, JsonObject> readRecord;
			public readonly JsonArray Roots;
			public readonly RecordHeader[] Records;
			public readonly Func<int, SnapshotField[], Leaf[], int> ReadFlatFields;
			public GraphDocument(JsonArray roots, RecordHeader[] records, Func<int, JsonObject> readRecord,
				Func<int, SnapshotField[], Leaf[], int> readFlatFields)
			{
				Roots = roots;
				Records = records;
				this.readRecord = readRecord;
				ReadFlatFields = readFlatFields;
			}

			public JsonObject ReadRecord(int index) => readRecord(Records[index].Offset);
		}

		sealed class Budget
		{
			readonly SnapshotLimits limits;
			long remaining;
			long strings;
			public Budget(SnapshotLimits limits)
			{
				this.limits = limits;
				remaining = limits.MaxJsonTokens;
			}

			// In the streaming graph only, the object budget already bounds the
			// two delimiters and three mandatory key/value pairs (id, type, schema).
			// Account per record, never in advance from a wire-supplied count.
			// Up to 3M records * 8 tokens. Explicit smaller limits remain exact.
			public void StartRecord()
			{
				if (limits.MaxJsonTokens == 192000000 && limits.MaxBytes == Network.GameSaveSnapshot.MaximumGraphBytes)
					remaining += 8;
			}

			public void Tokens(int count)
			{
				if (count < 0 || count > remaining)
					throw new InvalidDataException("Snapshot JSON token limit exceeded.");
				remaining -= count;
			}
			public void Container(int count, int depth, bool isObject)
			{
				Tokens(2);
				if (depth >= limits.MaxJsonDepth || count < 0 || count > remaining / (isObject ? 2 : 1))
					throw new InvalidDataException("Snapshot container depth or count limit exceeded.");
			}
			public void String(int bytes)
			{
				strings += bytes;
				if (bytes < 0 || bytes > limits.MaxStringBytes || strings > limits.MaxTotalStringBytes)
					throw new InvalidDataException("Snapshot string limit exceeded.");
			}
		}

		internal sealed class Writer : IDisposable
		{
			readonly SnapshotLimits limits;
			readonly BoundedBuffer stream;
			readonly Budget budget;
			readonly Dictionary<string, (int Id, int Bytes)> strings = new Dictionary<string, (int, int)>(StringComparer.Ordinal);
			int recordCount;

			public Writer(SnapshotLimits limits, bool retainBytes = true)
			{
				this.limits = limits;
				stream = new BoundedBuffer(limits.MaxBytes, retainBytes);
				budget = new Budget(limits);
			}

			public byte[] Write(JsonObject document)
			{
				stream.Write(Header);
				Node(document, 0);
				return stream.ToArray();
			}

			// Capture discovers references as records are emitted. Keep only the current
			// record in the JSON representation, then fill in the final table count.
			public void StartGraph(JsonArray roots)
			{
				stream.Write(Header);
				budget.Container(4, 0, true);
				stream.WriteByte((byte)Token.Object);
				Unsigned(4);
				Property("format");
				Node(JsonValue.Create("OpenRA.DirectSnapshot"), 1);
				Property("version");
				Node(JsonValue.Create(1), 1);
				Property("roots");
				Node(roots, 1);
				Property("objects");
				budget.Container(0, 1, false);
				stream.WriteByte((byte)Token.Array);
				stream.CountOffset = stream.Length;
				stream.WriteByte(0);
			}

			public void Property(string name)
			{
				budget.Tokens(1);
				String(name);
			}

			public void StartRecord()
			{
				if (stream.CountOffset < 0 || recordCount >= limits.MaxObjects)
					throw new InvalidDataException("Invalid snapshot object table or object limit.");
				recordCount++;
				budget.StartRecord();
			}

			public void AddRecord(JsonObject record)
			{
				StartRecord();
				Node(record, 2);
			}

			// Field records have known shapes. Write them using the same tokens, limits
			// and string table as the general JSON path used by migrations and arrays.
			public void Container(int count, int depth, bool isObject)
			{
				budget.Container(count, depth, isObject);
				stream.WriteByte(isObject ? (byte)Token.Object : (byte)Token.Array);
				Unsigned((uint)count);
			}

			public void TextProperty(string name, string text)
			{
				Property(name);
				budget.Tokens(1);
				stream.WriteByte((byte)Token.String);
				String(text);
			}

			public void IntegerProperty(string name, int value)
			{
				Property(name);
				budget.Tokens(1);
				Integer(value);
			}

			public byte[] FinishGraph(bool returnBytes = true)
			{
				if (stream.CountOffset < 0)
					throw new InvalidOperationException("A snapshot graph was not started.");
				Span<byte> count = stackalloc byte[5];
				var size = 0;
				var value = (uint)recordCount;
				while (value >= 128)
				{
					count[size++] = (byte)(value | 128);
					value >>= 7;
				}

				count[size++] = (byte)value;
				var result = stream.ToArray(count[..size], returnBytes);
				stream.CountOffset = -1;
				return result;
			}

			void Node(JsonNode node, int depth)
			{
				if (node is JsonObject obj)
				{
					Container(obj.Count, depth, true);
					foreach (var property in obj)
					{
						Property(property.Key);
						Node(property.Value, depth + 1);
					}
				}
				else if (node is JsonArray array)
				{
					Container(array.Count, depth, false);
					foreach (var value in array)
						Node(value, depth + 1);
				}
				else
				{
					budget.Tokens(1);
					if (node == null)
						stream.WriteByte((byte)Token.Null);
					else if (node is JsonValue value)
						Value(value);
					else
						throw new InvalidDataException("Unsupported snapshot JSON node.");
				}
			}

			void Value(JsonValue value)
			{
				if (value.TryGetValue<string>(out var text))
				{
					stream.WriteByte((byte)Token.String);
					String(text);
				}
				else if (value.TryGetValue<bool>(out var boolean))
					stream.WriteByte((byte)(boolean ? Token.True : Token.False));
				else if (value.TryGetValue<JsonElement>(out var element))
				{
					if (element.ValueKind != JsonValueKind.Number)
						throw new InvalidDataException("Unsupported snapshot JSON value.");
					Number(element.GetRawText());
				}
				else if (value.TryGetValue<int>(out var integer))
					Integer(integer);
				else if (value.TryGetValue<object>(out var scalar) && scalar is byte or sbyte or short or ushort or uint or long or ulong or float or double or decimal)
					Number(value.ToJsonString());
				else
					throw new InvalidDataException("Unsupported snapshot JSON value.");
			}

			void Integer(int value)
			{
				stream.WriteByte((byte)Token.Integer);
				Unsigned(unchecked((uint)((value << 1) ^ (value >> 31))));
			}

			void Number(string value)
			{
				if (value.Length == 0 || value.Length > 32)
					throw new InvalidDataException("Invalid snapshot metadata number.");
				if (int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var integer) &&
					value == integer.ToString(CultureInfo.InvariantCulture))
				{
					Integer(integer);
					return;
				}
				var bytes = SnapshotJson.Utf8.GetBytes(value);
				ValidateNumber(bytes);
				stream.WriteByte((byte)Token.Number);
				Unsigned((uint)bytes.Length);
				stream.Write(bytes);
			}

			void String(string value)
			{
				if (strings.TryGetValue(value, out var entry))
				{
					Unsigned((uint)entry.Id << 1);
					return;
				}
				int count;
				try { count = SnapshotJson.Utf8.GetByteCount(value); }
				catch (EncoderFallbackException exception) { throw new InvalidDataException("Snapshot contains invalid Unicode.", exception); }
				budget.String(count);
				Unsigned(((uint)count << 1) | 1);
				stream.WriteString(value, count);
				strings.Add(value, (strings.Count, count));
			}

			void Unsigned(uint value)
			{
				while (value >= 128)
				{
					stream.WriteByte((byte)(value | 128));
					value >>= 7;
				}
				stream.WriteByte((byte)value);
			}

			public void Dispose() => stream.Dispose();
		}

		sealed class Reader
		{
			readonly byte[] bytes;
			readonly PageIndex pages;
			readonly int length;
			int pageStart;
			int pageLength;
			readonly SnapshotLimits limits;
			readonly Budget budget;
			readonly List<(string Value, int Bytes)> strings = new List<(string, int)>();
			readonly HashSet<string> definitions = new HashSet<string>(StringComparer.Ordinal);
			readonly Dictionary<int, string> stringsByOffset = new Dictionary<int, string>();
			HashSet<string>[] indexNames;
			int position = Header.Length;
			bool indexing;
			bool indexedRead;
			readonly Action checkpoint;
			readonly Action<int> progress;

			public Reader(byte[] bytes, SnapshotLimits limits, Action checkpoint = null, Action<int> progress = null)
			{
				if (bytes[7] == 2)
				{
					pages = new PageIndex(bytes, limits);
					length = pages.Length;
					this.bytes = new byte[MaximumPage];
					pages.Load(0, this.bytes, out pageStart, out pageLength);
					if (!this.bytes.AsSpan(0, Header.Length).SequenceEqual(Header))
						throw new InvalidDataException("Invalid paged snapshot content.");
				}
				else
				{
					this.bytes = bytes;
					pageLength = length = bytes.Length;
				}
				this.checkpoint = checkpoint;
				this.progress = progress;
				this.limits = limits;
				budget = new Budget(limits);
			}

			void Tokens(int count)
			{
				if (!indexedRead)
					budget.Tokens(count);
			}

			void Container(int count, int depth, bool isObject)
			{
				if (!indexedRead)
					budget.Container(count, depth, isObject);
				if (count > (length - position) / (isObject ? 2 : 1))
					throw new InvalidDataException("Truncated snapshot container.");
			}

			public JsonObject Read()
			{
				var document = SnapshotJson.Object(Node(0));
				if (position != length)
					throw new InvalidDataException("Trailing snapshot wire data.");
				return document;
			}

			public GraphDocument IndexGraph()
			{
				indexing = true;
				indexNames = new HashSet<string>[32];
				if ((Token)Byte() != Token.Object || Count() != 4)
					throw new InvalidDataException("Snapshot fields do not match their schema.");
				Container(4, 0, true);
				var names = new HashSet<string>(StringComparer.Ordinal);
				JsonArray roots = null;
				RecordHeader[] records = null;
				for (var property = 0; property < 4; property++)
				{
					Tokens(1);
					var name = String();
					if (!names.Add(name))
						throw new InvalidDataException("Duplicate snapshot JSON property.");
					switch (name)
					{
						case "format":
							if (SnapshotJson.String(Node(1)) != "OpenRA.DirectSnapshot")
								throw new InvalidDataException("Unknown direct snapshot format.");
							break;
						case "version":
							if (SnapshotJson.Int(Node(1)) != 1)
								throw new InvalidDataException("Unknown direct snapshot format.");
							break;
						case "roots":
							if ((Token)Byte() != Token.Array)
								throw new InvalidDataException("Expected a snapshot root array.");
							var rootCount = Count();
							Container(rootCount, 1, false);
							if (rootCount == 0 || rootCount > limits.MaxRoots)
								throw new InvalidDataException("Snapshot root limit exceeded.");
							roots = new JsonArray();
							for (var index = 0; index < rootCount; index++)
								roots.Add(Node(2));
							break;
						case "objects":
							if ((Token)Byte() != Token.Array)
								throw new InvalidDataException("Expected a snapshot object array.");
							var objectCount = Count();
							Container(objectCount, 1, false);
							if (objectCount > limits.MaxObjects)
								throw new InvalidDataException("Snapshot object limit exceeded.");
							records = new RecordHeader[objectCount];
							for (var index = 0; index < objectCount; index++)
							{
								if ((index & 127) == 0)
								{
									progress?.Invoke((int)(20L * index / Math.Max(1, objectCount)));
									checkpoint?.Invoke();
								}
								records[index] = IndexRecord();
							}
							break;
						default: throw new InvalidDataException("Snapshot fields do not match their schema.");
					}
				}
				if (position != length || roots == null || records == null)
					throw new InvalidDataException("Invalid snapshot graph or trailing wire data.");
				indexNames = null;
				indexedRead = true;
				return new GraphDocument(roots, records, ReadRecord, ReadFlatFields);
			}

			// Siblings can share scratch space. A child must never clear its parent's
			// names. Wide or unusually deep input still gets the full duplicate check
			// without growing a retained set or an array from a wire-provided count.
			HashSet<string> IndexNames(int depth, int count)
			{
				if (depth >= indexNames.Length || count > 16)
					return new HashSet<string>(StringComparer.Ordinal);

				var names = indexNames[depth] ??= new HashSet<string>(StringComparer.Ordinal);
				names.Clear();
				return names;
			}

			// Index only. Avoid allocating three JsonValues per record while
			// preserving the general reader for older number encodings.
			int RecordInteger()
			{
				if (position >= length || (Token)Peek() != Token.Integer)
					return SnapshotJson.Int(Node(3));
				position++;
				Tokens(1);
				return Integer();
			}

			string RecordType()
			{
				if (position >= length || (Token)Peek() != Token.String)
					return SnapshotJson.String(Node(3));
				position++;
				Tokens(1);
				return String();
			}

			RecordHeader IndexRecord()
			{
				var offset = position;
				if ((Token)Byte() != Token.Object)
					throw new InvalidDataException("Expected a snapshot object record.");
				budget.StartRecord();
				var count = Count();
				Container(count, 2, true);
				var names = IndexNames(2, count);
				var id = 0;
				string type = null;
				var schema = 0;
				for (var index = 0; index < count; index++)
				{
					Tokens(1);
					var name = String();
					if (!names.Add(name))
						throw new InvalidDataException("Duplicate snapshot JSON property.");
					switch (name)
					{
						case "id": id = RecordInteger(); break;
						case "type": type = RecordType(); break;
						case "schema": schema = RecordInteger(); break;
						default: Node(3, false); break;
					}
				}
				if (id <= 0 || type == null || schema <= 0)
					throw new InvalidDataException("Invalid snapshot object identity or schema.");
				return new RecordHeader(offset, id, type, schema);
			}

			JsonObject ReadRecord(int offset)
			{
				position = offset;
				return SnapshotJson.Object(Node(2));
			}

			// Only match the exact shape emitted for current, flat object records.
			// The index already validated the immutable bytes and record identities.
			// No graph state is changed on a miss: the normal reader starts at offset
			// again for inline structs, migrations, reordered fields and older layouts.
			int ReadFlatFields(int offset, SnapshotField[] fields, Leaf[] buffer)
			{
				position = offset;
				if ((Token)Byte() != Token.Object || Count() != 4 || String() != "type" || (Token)Byte() != Token.String)
					return 0;
				String();
				if (String() != "schema" || (Token)Byte() != Token.Integer)
					return 0;
				Unsigned();
				if (String() != "id" || (Token)Byte() != Token.Integer)
					return 0;
				Unsigned();
				if (String() != "fields" || (Token)Byte() != Token.Array || Count() != fields.Length)
					return 0;

				// Mirror Migrate's count of non-null JSON nodes: the record and
				// its four values, then each field, its name, value and properties.
				var nodes = 5;
				for (var i = 0; i < fields.Length; i++)
				{
					if ((Token)Byte() != Token.Object || Count() != 2 || String() != "name" ||
						(Token)Byte() != Token.String || String() != fields[i].Name || String() != "value" ||
						(Token)Byte() != Token.Object)
						return 0;

					var count = Count();
					if (count < 1 || count > 3 || String() != "kind" || (Token)Byte() != Token.String)
						return 0;

					var leaf = new Leaf { Kind = String() };
					switch (leaf.Kind)
					{
						case "null" when count == 1:
							break;
						case "reference" when count == 2:
							if (String() != "id" || (Token)Byte() != Token.Integer)
								return 0;
							leaf.Reference = Integer();
							break;
						case "scalar" when count == 3:
							if (String() != "type" || (Token)Byte() != Token.String)
								return 0;
							leaf.ScalarType = String();
							if (String() != "value" || (Token)Byte() != Token.String)
								return 0;
							leaf.Text = String();
							break;
						case "external" when count == 2:
						case "string" when count == 2:
							if (String() != (leaf.Kind == "external" ? "key" : "value") || (Token)Byte() != Token.String)
								return 0;
							leaf.Text = String();
							break;
						default:
							return 0;
					}

					buffer[i] = leaf;
					nodes += 3 + count;
				}

				return nodes;
			}

			int Integer()
			{
				var integer = Unsigned();
				return unchecked((int)(integer >> 1) ^ -((int)integer & 1));
			}

			JsonNode Node(int depth, bool materialize = true)
			{
				var token = (Token)Byte();
				if (token == Token.Object || token == Token.Array)
				{
					var count = Count();
					var isObject = token == Token.Object;
					Container(count, depth, isObject);
					if (isObject)
					{
						var obj = materialize ? new JsonObject() : null;
						var names = materialize ? null : IndexNames(depth, count);
						for (var index = 0; index < count; index++)
						{
							Tokens(1);
							var name = String();
							if (materialize ? obj.ContainsKey(name) : !names.Add(name))
								throw new InvalidDataException("Duplicate snapshot JSON property.");
							var child = Node(depth + 1, materialize);
							obj?.Add(name, child);
						}
						return obj;
					}
					var array = materialize ? new JsonArray() : null;
					for (var index = 0; index < count; index++)
					{
						var child = Node(depth + 1, materialize);
						array?.Add(child);
					}
					return array;
				}
				Tokens(1);
				switch (token)
				{
					case Token.Null: return null;
					case Token.False: return materialize ? JsonValue.Create(false) : null;
					case Token.True: return materialize ? JsonValue.Create(true) : null;
					case Token.Integer:
						var integer = Integer();
						return materialize ? JsonValue.Create(integer) : null;
					case Token.Number:
						var count = Count();
						if (count == 0 || count > 32 || count > length - position)
							throw new InvalidDataException("Invalid snapshot metadata number.");
						var number = Slice(count);
						ValidateNumber(number);
						position += count;
						return materialize ? JsonNode.Parse(number) : null;
					case Token.String:
						var text = String();
						return materialize ? JsonValue.Create(text) : null;
					default: throw new InvalidDataException("Unknown snapshot wire token.");
				}
			}

			string String()
			{
				var offset = position;
				var encoded = Unsigned();
				var value = encoded >> 1;
				if ((encoded & 1) == 0)
				{
					if (value >= strings.Count)
						throw new InvalidDataException("Invalid snapshot string reference.");
					var entry = strings[(int)value];
					return entry.Value;
				}
				var count = (int)value;
				if (indexedRead)
				{
					position += count;
					return stringsByOffset[offset];
				}
				budget.String(count);
				if (count > length - position)
					throw new InvalidDataException("Truncated snapshot string.");
				var text = SnapshotJson.Utf8.GetString(Slice(count));
				position += count;
				if (!definitions.Add(text))
					throw new InvalidDataException("Duplicate snapshot string definition.");
				strings.Add((text, count));
				if (indexing)
					stringsByOffset.Add(offset, text);
				return text;
			}

			int Count()
			{
				var value = Unsigned();
				if (value > int.MaxValue)
					throw new InvalidDataException("Invalid snapshot wire count.");
				return (int)value;
			}

			uint Unsigned()
			{
				uint value = 0;
				for (var shift = 0; shift <= 28; shift += 7)
				{
					var next = Byte();
					if (shift == 28 && next > 15 || shift != 0 && next == 0)
						throw new InvalidDataException("Invalid snapshot wire integer.");
					value |= (uint)(next & 127) << shift;
					if ((next & 128) == 0)
						return value;
				}
				throw new InvalidDataException("Invalid snapshot wire integer.");
			}

			void EnsurePage(int offset)
			{
				if ((uint)(offset - pageStart) < (uint)pageLength)
					return;
				if ((uint)offset >= (uint)length)
					throw new InvalidDataException("Truncated snapshot wire data.");
				pages.Load(offset, bytes, out pageStart, out pageLength);
			}

			byte Peek()
			{
				EnsurePage(position);
				return bytes[position - pageStart];
			}

			byte Byte()
			{
				EnsurePage(position);
				return bytes[position++ - pageStart];
			}

			// A split UTF-8 code point or metadata number must be decoded once.
			// Its byte count has already passed the string or number budget.
			ReadOnlySpan<byte> Slice(int count)
			{
				if (count == 0)
					return ReadOnlySpan<byte>.Empty;
				EnsurePage(position);
				if (count <= pageLength - (position - pageStart))
					return bytes.AsSpan(position - pageStart, count);
				var result = new byte[count];
				for (var copied = 0; copied < count;)
				{
					var offset = position + copied;
					EnsurePage(offset);
					var start = offset - pageStart;
					var n = Math.Min(pageLength - start, count - copied);
					bytes.AsSpan(start, n).CopyTo(result.AsSpan(copied));
					copied += n;
				}
				return result;
			}
		}

		static void ValidateNumber(ReadOnlySpan<byte> bytes)
		{
			var reader = new Utf8JsonReader(bytes);
			if (bytes.Length == 0 || bytes.Length > 32 || !reader.Read() || reader.TokenType != JsonTokenType.Number ||
				reader.ValueSpan.Length != bytes.Length || reader.Read())
				throw new InvalidDataException("Invalid snapshot metadata number.");
		}

		// v2 wraps the complete v1 byte stream. Only the page containing the
		// variable-width object count may grow (3 extra bytes for 3M records).
		// Index offsets, string references and validation budgets stay logical.
		const int PageSize = 256 * 1024;
		const int PageThreshold = 16 * 1024 * 1024;
		const int PagedHeaderSize = 12;
		const int MaximumPage = PageSize + 3;

		static int LogicalLimit(int maximum) =>
			maximum == Network.GameSaveSnapshot.MaximumGraphBytes ? 2 * maximum : maximum;

		sealed class PageIndex
		{
			readonly byte[] source;
			readonly List<(int Start, int Length, int Offset, int Packed)> pages = new();
			public readonly int Length;

			public PageIndex(byte[] source, SnapshotLimits limits)
			{
				this.source = source;
				if (source.Length < PagedHeaderSize)
					throw new InvalidDataException("Truncated paged snapshot header.");
				Length = BinaryPrimitives.ReadInt32LittleEndian(source.AsSpan(8));
				if (Length <= PageThreshold || Length > LogicalLimit(limits.MaxBytes))
					throw new InvalidDataException("Invalid paged snapshot length.");

				var offset = PagedHeaderSize;
				var extended = false;
				for (var start = 0; start < Length;)
				{
					if (source.Length - offset < 8)
						throw new InvalidDataException("Truncated snapshot page header.");
					var raw = BinaryPrimitives.ReadInt32LittleEndian(source.AsSpan(offset));
					var packed = BinaryPrimitives.ReadInt32LittleEndian(source.AsSpan(offset + 4));
					offset += 8;
					if (raw <= 0 || raw > MaximumPage || raw > Length - start || raw < PageSize && raw != Length - start ||
						raw > PageSize && extended || packed <= 0 || packed > source.Length - offset ||
						packed > BrotliEncoder.GetMaxCompressedLength(raw))
						throw new InvalidDataException("Invalid snapshot page bounds.");
					extended |= raw > PageSize;
					pages.Add((start, raw, offset, packed));
					start += raw;
					offset += packed;
				}
				if (offset != source.Length)
					throw new InvalidDataException("Trailing paged snapshot bytes.");
			}

			// One page of scratch storage per reader, regardless of logical size.
			public void Load(int position, byte[] buffer, out int start, out int size)
			{
				var index = Math.Min(position / PageSize, pages.Count - 1);
				if (position < pages[index].Start)
					index--;
				var page = pages[index];
				start = page.Start;
				size = page.Length;
				using var decoder = new BrotliDecoder();
				var status = decoder.Decompress(source.AsSpan(page.Offset, page.Packed), buffer.AsSpan(0, size),
					out var consumed, out var written);
				if (status != OperationStatus.Done || consumed != page.Packed || written != size)
					throw new InvalidDataException("Corrupt snapshot page.");
			}
		}

		// Keep small saves in the original byte format. Once the threshold
		// is crossed, compress completed pages as we go, retaining only the
		// count page and the active page as raw bytes. Migrations use the same
		// physical and logical budgets but discard the compressed output.
		sealed class BoundedBuffer : IDisposable
		{
			readonly int maximum;
			readonly int logicalMaximum;
			readonly bool retainBytes;
			readonly List<byte[]> pages = new();
			byte[] current = Array.Empty<byte>();
			byte[] scratch;
			int used;
			int stored = PagedHeaderSize;

			public int Length { get; private set; }
			public int CountOffset { get; set; } = -1;

			public BoundedBuffer(int maximum, bool retainBytes)
			{
				this.maximum = maximum;
				this.retainBytes = retainBytes;
				logicalMaximum = LogicalLimit(maximum);
			}

			public void Check(int count)
			{
				if (count < 0 || count > logicalMaximum - Length)
					throw new InvalidDataException("Snapshot byte limit exceeded.");
			}

			void Pack(int index, ReadOnlySpan<byte> bytes)
			{
				if (!BrotliEncoder.TryCompress(bytes, scratch, out var count, quality: 1, window: 18) ||
					count + 8 > maximum - stored)
					throw new InvalidDataException("Compressed snapshot byte limit exceeded.");
				stored += count + 8;
				if (!retainBytes)
				{
					pages[index] = null;
					return;
				}

				var packed = new byte[count + 8];
				BinaryPrimitives.WriteInt32LittleEndian(packed, bytes.Length);
				BinaryPrimitives.WriteInt32LittleEndian(packed.AsSpan(4), count);
				scratch.AsSpan(0, count).CopyTo(packed.AsSpan(8));
				pages[index] = packed;
			}

			void NextPage()
			{
				if (current.Length < PageSize)
				{
					var size = current.Length == 0 ? 1024 : Math.Min(current.Length * 4, PageSize);
					Array.Resize(ref current, Math.Min(size, logicalMaximum));
					return;
				}

				var hold = CountOffset < 0 ? -1 : CountOffset / PageSize;
				pages.Add(current);
				if (logicalMaximum > maximum && Length >= PageThreshold)
				{
					var first = scratch == null ? 0 : pages.Count - 1;
					scratch ??= new byte[BrotliEncoder.GetMaxCompressedLength(MaximumPage)];
					for (var index = first; index < pages.Count; index++)
						if (index != hold)
							Pack(index, pages[index]);
				}

				if (scratch == null || pages.Count - 1 == hold)
					current = new byte[PageSize];
				used = 0;
			}

			public void WriteByte(byte value)
			{
				Check(1);
				if (used == current.Length)
					NextPage();
				current[used++] = value;
				Length++;
			}

			public void Write(ReadOnlySpan<byte> bytes)
			{
				Check(bytes.Length);
				while (!bytes.IsEmpty)
				{
					if (used == current.Length)
						NextPage();
					var n = Math.Min(current.Length - used, bytes.Length);
					bytes[..n].CopyTo(current.AsSpan(used));
					used += n;
					Length += n;
					bytes = bytes[n..];
				}
			}

			public void WriteString(string value, int count)
			{
				Check(count);
				if (count <= current.Length - used)
				{
					used += SnapshotJson.Utf8.GetBytes(value.AsSpan(), current.AsSpan(used, count));
					Length += count;
				}
				else
					Write(SnapshotJson.Utf8.GetBytes(value));
			}

			public byte[] ToArray(ReadOnlySpan<byte> count = default, bool returnBytes = true)
			{
				if (returnBytes && !retainBytes)
					throw new InvalidOperationException("Validation does not retain snapshot bytes.");

				var extra = count.IsEmpty ? 0 : count.Length - 1;
				Check(extra);
				pages.Add(current);
				if (scratch != null)
				{
					var last = pages.Count - 1;
					var hold = CountOffset < 0 ? -1 : CountOffset / PageSize;
					if (hold != last)
						Pack(last, current.AsSpan(0, used));
					if (hold >= 0)
					{
						var page = pages[hold];
						var raw = new byte[(hold == last ? used : PageSize) + extra];
						Splice(page.AsSpan(0, raw.Length - extra), CountOffset % PageSize, count, raw);
						Pack(hold, raw);
					}

					if (!returnBytes)
						return null;

					var result = new byte[stored];
					Header.CopyTo(result, 0);
					result[7] = 2;
					BinaryPrimitives.WriteInt32LittleEndian(result.AsSpan(8), Length + extra);
					var offset = PagedHeaderSize;
					foreach (var page in pages)
					{
						page.CopyTo(result, offset);
						offset += page.Length;
					}
					return result;
				}

				if (!returnBytes)
					return null;

				var plain = new byte[Length + extra];
				var written = 0;
				foreach (var page in pages)
				{
					var bytes = page.AsSpan(0, page == current ? used : page.Length);
					var split = CountOffset - written;
					if (split >= 0 && split < bytes.Length)
					{
						Splice(bytes, split, count, plain.AsSpan(written));
						written += extra;
					}
					else
						bytes.CopyTo(plain.AsSpan(written));
					written += bytes.Length;
				}
				return plain;
			}

			static void Splice(ReadOnlySpan<byte> source, int split, ReadOnlySpan<byte> count, Span<byte> destination)
			{
				source[..split].CopyTo(destination);
				count.CopyTo(destination[split..]);
				source[(split + 1)..].CopyTo(destination[(split + count.Length)..]);
			}

			public void Dispose()
			{
				pages.Clear();
				current = Array.Empty<byte>();
				scratch = null;
			}
		}
	}
}
