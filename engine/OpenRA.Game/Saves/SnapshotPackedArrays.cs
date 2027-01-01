using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Text;
using System.Text.Json.Nodes;

namespace OpenRA.Saves
{
	// Fixed-width, little-endian values use the registered field order, never CLR memory layout.
	// Reference-bearing structs continue through the ordinary identity-preserving graph format.
	internal sealed class SnapshotPackedArrays
	{
		const int ChunkBytes = 48 * 1024;
		const int MaxCachedLayoutChars = 4096;
		readonly SnapshotTypeRegistry registry;
		readonly SnapshotLimits limits;
		readonly Dictionary<Type, Shape> shapes = new Dictionary<Type, Shape>();
		int remainingLayoutChars = 64 * 1024;

		// Full-map visibility and shroud counters are packed scalars, not a graph of
		// individual objects. Allow up to 8 million extra cells (at most 16 MB)
		// across one graph, still charged to MaxValues and the packed byte budget.
		// Do not extend custom item limits, collection columns or fallback arrays.
		int remainingCells = 8_000_000;

		public void CountArrayItems(SnapshotBudget budget, int count, Shape packed)
		{
			if (count < 0 || count > limits.MaxCollectionItems)
				throw new InvalidDataException("Snapshot array element limit exceeded.");
			if (limits.MaxTotalItems == 16_000_000 && count >= 32 * 1024 &&
				packed?.Scalar is "bool" or "u8" or "i8" or "u16" or "i16")
			{
				var cells = Math.Min(count, remainingCells);
				remainingCells -= cells;
				count -= cells;
			}

			budget.Items(count);
		}

		internal sealed class Shape
		{
			public Type Type;
			public string Scalar;
			public SnapshotType Descriptor;
			public Shape Child;
			public Shape[] Fields;
			public bool Nullable;
			public int Size;
			public int Depth;
			public bool NeedsValidation;
			public string CachedLayout;

			public JsonObject Layout()
			{
				if (Scalar != null)
					return new JsonObject { ["scalar"] = Scalar };
				if (Nullable)
					return new JsonObject { ["nullable"] = Child.Layout() };
				var result = new JsonObject { ["typeId"] = Descriptor.Id, ["version"] = Descriptor.Version };
				if (Child != null)
					result["underlying"] = Child.Layout();
				else
				{
					var fields = new JsonArray();
					for (var index = 0; index < Fields.Length; index++)
						fields.Add(new JsonObject { ["id"] = Descriptor.Fields[index].Name, ["layout"] = Fields[index].Layout() });
					result["fields"] = fields;
				}
				return result;
			}

			public bool Write(BinaryWriter writer, object value, ISnapshotExternalReferences resolver)
			{
				SnapshotGraphReader.CheckAssignable(Type, value?.GetType());
				if (Nullable)
				{
					writer.Write(value != null);
					if (value == null)
						writer.BaseStream.Position += Child.Size;
					else if (!Child.Write(writer, value, resolver))
						return false;
					return true;
				}
				if (resolver != null && resolver.TryGetKey(value, out _))
					return false;
				if (Child != null)
					return Child.Write(writer, Convert.ChangeType(value, Child.Type, CultureInfo.InvariantCulture), resolver);
				if (Fields != null)
				{
					for (var index = 0; index < Fields.Length; index++)
						if (!Fields[index].Write(writer, Descriptor.Fields[index].ReadValue(value), resolver))
							return false;
					return true;
				}
				switch (Scalar)
				{
					case "bool": writer.Write((bool)value); break;
					case "u8": writer.Write((byte)value); break;
					case "i8": writer.Write((sbyte)value); break;
					case "i16": writer.Write((short)value); break;
					case "u16": writer.Write((ushort)value); break;
					case "char": writer.Write((ushort)(char)value); break;
					case "i32": writer.Write((int)value); break;
					case "u32": writer.Write((uint)value); break;
					case "i64": writer.Write((long)value); break;
					case "u64": writer.Write((ulong)value); break;
					case "f32": writer.Write(BitConverter.SingleToInt32Bits((float)value)); break;
					case "f64": writer.Write(BitConverter.DoubleToInt64Bits((double)value)); break;
					case "decimal":
						foreach (var part in decimal.GetBits((decimal)value))
							writer.Write(part);
						break;
					default: throw new InvalidDataException("Unknown packed snapshot scalar.");
				}
				return true;
			}

			public object Read(BinaryReader reader)
			{
				if (Nullable)
				{
					if (reader.ReadByte() != 0)
						return Child.Read(reader);
					reader.BaseStream.Position += Child.Size;
					return null;
				}
				if (Child != null)
					return Enum.ToObject(Type, Child.Read(reader));
				if (Fields != null)
				{
					var result = FormatterServices.GetUninitializedObject(Type);
					for (var index = 0; index < Fields.Length; index++)
						Descriptor.Fields[index].Field.SetValue(result, Fields[index].Read(reader));
					return result;
				}
				switch (Scalar)
				{
					case "bool": return reader.ReadBoolean();
					case "u8": return reader.ReadByte();
					case "i8": return reader.ReadSByte();
					case "i16": return reader.ReadInt16();
					case "u16": return reader.ReadUInt16();
					case "char": return (char)reader.ReadUInt16();
					case "i32": return reader.ReadInt32();
					case "u32": return reader.ReadUInt32();
					case "i64": return reader.ReadInt64();
					case "u64": return reader.ReadUInt64();
					case "f32": return BitConverter.Int32BitsToSingle(reader.ReadInt32());
					case "f64": return BitConverter.Int64BitsToDouble(reader.ReadInt64());
					case "decimal": return new decimal(new[] { reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt32() });
					default: throw new InvalidDataException("Unknown packed snapshot scalar.");
				}
			}

			public void Validate(byte[] bytes, int offset)
			{
				if (!NeedsValidation)
					return;
				if (Nullable)
				{
					if (bytes[offset] > 1)
						throw new InvalidDataException("Invalid packed snapshot nullable flag.");
					if (bytes[offset] == 1)
						Child.Validate(bytes, offset + 1);
					else
						for (var index = 1; index < Size; index++)
							if (bytes[offset + index] != 0)
								throw new InvalidDataException("Invalid packed snapshot null padding.");
					return;
				}
				if (Fields != null)
				{
					foreach (var field in Fields)
					{
						field.Validate(bytes, offset);
						offset += field.Size;
					}
					return;
				}
				if (Scalar == "bool" && bytes[offset] > 1)
					throw new InvalidDataException("Invalid packed snapshot boolean.");
				if (Scalar == "decimal")
				{
					var flags = BinaryPrimitives.ReadUInt32LittleEndian(new ReadOnlySpan<byte>(bytes, offset + 12, 4));
					if ((flags & 0x7f00ffff) != 0 || ((flags >> 16) & 0xff) > 28)
						throw new InvalidDataException("Invalid packed snapshot decimal.");
				}
			}
		}

		public SnapshotPackedArrays(SnapshotTypeRegistry registry, SnapshotLimits limits)
		{
			this.registry = registry;
			this.limits = limits;
		}

		public Shape TryShape(Type type, int depth = 0)
		{
			if (depth > limits.MaxDepth || !type.IsValueType)
				return null;
			if (shapes.TryGetValue(type, out var existing))
				return existing;
			var shape = new Shape { Type = type };
			var nullable = Nullable.GetUnderlyingType(type);
			if (nullable != null || type.IsEnum)
			{
				shape.Nullable = nullable != null;
				shape.Child = TryShape(nullable ?? Enum.GetUnderlyingType(type), depth + 1);
				if (shape.Child == null || !shape.Nullable && !registry.ByType.TryGetValue(type, out shape.Descriptor))
					return shapes[type] = null;
				shape.Size = shape.Child.Size + (shape.Nullable ? 1 : 0);
				shape.Depth = shape.Child.Depth + 1;
				shape.NeedsValidation = shape.Nullable || shape.Child.NeedsValidation;
			}
			else if (SnapshotScalar.IsScalar(type))
			{
				shape.Scalar = SnapshotScalar.Id(type);
				shape.Size = shape.Scalar switch
				{
					"bool" or "u8" or "i8" => 1,
					"i16" or "u16" or "char" => 2,
					"i32" or "u32" or "f32" => 4,
					"i64" or "u64" or "f64" => 8,
					"decimal" => 16,
					_ => throw new InvalidDataException("Unknown packed snapshot scalar.")
				};
				shape.NeedsValidation = shape.Scalar == "bool" || shape.Scalar == "decimal";
			}
			else
			{
				if (!registry.ByType.TryGetValue(type, out shape.Descriptor) || shape.Descriptor.Kind != SnapshotTypeKind.Struct ||
					shape.Descriptor.Fields.Any(field => field.UsesProjection))
					return shapes[type] = null;
				shape.Fields = shape.Descriptor.Fields.Select(field => TryShape(field.Field.FieldType, depth + 1)).ToArray();
				if (shape.Fields.Any(field => field == null))
					return shapes[type] = null;
				var size = shape.Fields.Sum(field => (long)field.Size);
				if (size > limits.MaxBytes)
					throw new InvalidDataException("Packed snapshot element size exceeds the byte limit.");
				shape.Size = (int)size;
				shape.Depth = shape.Fields.Length == 0 ? 0 : shape.Fields.Max(field => field.Depth) + 1;
				shape.NeedsValidation = shape.Fields.Any(field => field.NeedsValidation);
			}
			return shapes[type] = shape;
		}

		public JsonObject Capture(Array array, Shape shape, SnapshotBudget budget, int depth, ISnapshotExternalReferences resolver)
			=> CaptureValues(array.Cast<object>(), array.Length, shape, budget, depth, resolver);

		public JsonObject CaptureValues(IEnumerable<object> values, int count, Shape shape,
			SnapshotBudget budget, int depth, ISnapshotExternalReferences resolver)
		{
			var size = Size(count, shape);
			var bytes = new byte[size];
			var written = 0;
			using (var stream = new MemoryStream(bytes))
			using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
				foreach (var item in values)
				{
					if (written++ >= count)
						throw new InvalidDataException("Packed snapshot value count exceeds its declared bounds.");
					if (!shape.Write(writer, item, resolver))
						return null;
				}
			if (written != count)
				throw new InvalidDataException("Packed snapshot value count differs from its declared bounds.");
			budget.PackedValues(count, size, depth + shape.Depth);
			var chunks = new JsonArray();
			for (var offset = 0; offset < bytes.Length; offset += ChunkBytes)
			{
				var text = Convert.ToBase64String(bytes, offset, Math.Min(ChunkBytes, bytes.Length - offset));
				budget.String(text);
				chunks.Add(text);
			}
			var layout = shape.Layout();
			budget.String(layout.ToJsonString());
			return new JsonObject { ["encoding"] = "le-fixed-v1", ["layout"] = layout, ["chunks"] = chunks };
		}

		// Shapes belong to one graph reader. Cache only the trusted schema text,
		// never a node from the input. Large layouts still use the same comparison.
		string ExpectedLayout(Shape shape)
		{
			if (shape.CachedLayout != null)
				return shape.CachedLayout;

			var text = shape.Layout().ToJsonString();
			if (text.Length <= MaxCachedLayoutChars && text.Length <= remainingLayoutChars)
			{
				shape.CachedLayout = text;
				remainingLayoutChars -= text.Length;
			}

			return text;
		}

		public byte[] Read(JsonObject packed, Shape shape, int count, SnapshotBudget budget, int depth)
		{
			SnapshotJson.Properties(packed, "encoding", "layout", "chunks");
			if (shape == null || SnapshotJson.String(packed["encoding"]) != "le-fixed-v1" ||
				SnapshotJson.Object(packed["layout"]).ToJsonString() != ExpectedLayout(shape))
				throw new InvalidDataException("Packed snapshot layout does not match its registered schema.");
			var size = Size(count, shape);
			budget.PackedValues(count, size, depth + shape.Depth);
			var chunks = SnapshotJson.Array(packed["chunks"]);
			if (chunks.Count != (size + ChunkBytes - 1) / ChunkBytes)
				throw new InvalidDataException("Packed snapshot chunk count differs from its array bounds.");
			var bytes = new byte[size];
			var offset = 0;
			foreach (var chunk in chunks)
			{
				var text = SnapshotJson.String(chunk);
				var length = Math.Min(ChunkBytes, size - offset);
				if (text.Length != ((length + 2) / 3) * 4 ||
					!Convert.TryFromBase64String(text, new Span<byte>(bytes, offset, length), out var written) || written != length)
					throw new InvalidDataException("Packed snapshot data length or encoding is invalid.");
				offset += length;
			}
			if (shape.NeedsValidation)
				for (var index = 0; index < count; index++)
					shape.Validate(bytes, index * shape.Size);
			return bytes;
		}

		int Size(int count, Shape shape)
		{
			if (count < 0 || count > limits.MaxCollectionItems || shape == null)
				throw new InvalidDataException("Invalid packed snapshot element count or shape.");
			var size = (long)count * shape.Size;
			if (size > limits.MaxBytes)
				throw new InvalidDataException("Packed snapshot byte limit exceeded.");
			return (int)size;
		}
	}
}
