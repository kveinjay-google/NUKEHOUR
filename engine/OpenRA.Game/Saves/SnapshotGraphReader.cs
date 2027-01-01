using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text.Json.Nodes;

namespace OpenRA.Saves
{
	internal sealed class SnapshotGraphReader
	{
		// Common values live directly in the plan arrays. Only inline structs
		// and externally resolved enums need a separate payload with two members.
		readonly struct ValuePlan
		{
			enum Kind : byte { Unset, Scalar, Reference, External, ExternalEnum, Struct }
			readonly Kind kind;
			readonly object payload;
			public readonly int Reference;

			ValuePlan(Kind kind, object payload, int reference = 0)
			{
				this.kind = kind;
				this.payload = payload;
				Reference = reference;
			}

			// An explicitly saved null is a scalar, not an empty field slot.
			public bool IsSet => kind != Kind.Unset;
			public static ValuePlan FromReference(int id) => new ValuePlan(Kind.Reference, null, id);
			public static ValuePlan FromScalar(object value) => new ValuePlan(Kind.Scalar, value);
			public static ValuePlan FromExternal(string key) => new ValuePlan(Kind.External, key);
			public static ValuePlan FromStruct(SnapshotType type, ValuePlan[] fields) => new ValuePlan(Kind.Struct, (type, fields));

			public ValuePlan AsEnum(Type type)
			{
				if (kind == Kind.External)
					return new ValuePlan(Kind.ExternalEnum, (type, (string)payload));
				if (kind != Kind.Scalar || payload == null)
					throw new InvalidDataException("Snapshot enum requires an underlying integer scalar.");
				return FromScalar(Enum.ToObject(type, payload));
			}

			public object Materialize(SnapshotGraphReader reader)
			{
				switch (kind)
				{
					case Kind.Reference: return reader.objects[Reference];
					case Kind.Scalar: return payload;
					case Kind.External: return reader.externals[(string)payload];
					case Kind.ExternalEnum:
						var (enumType, key) = ((Type, string))payload;
						return Enum.ToObject(enumType, reader.externals[key]);
					case Kind.Struct:
						var (type, fields) = ((SnapshotType, ValuePlan[]))payload;
						var result = FormatterServices.GetUninitializedObject(type.RuntimeType);
						reader.SetFields(result, type, fields);
						return result;
					default: throw new InvalidDataException("Missing snapshot value.");
				}
			}
		}

		sealed class InvocationPlan
		{
			public MethodInfo Method;
			public bool Bound;
			public ValuePlan Target;
		}

		sealed class ColumnPlan
		{
			public ValuePlan[] Items;
			public SnapshotPackedArrays.Shape PackedShape;
			public byte[] PackedData;
		}

		sealed class NodePlan
		{
			public SnapshotType Type;
			public ValuePlan[] Fields;
			public ValuePlan[][] Items;
			public ValuePlan[] ArrayValues;
			public int[] RunLengths;
			public ValuePlan Comparer;
			public ValuePlan State;
			public int CollectionCount;
			public ColumnPlan[] Columns;
			public InvocationPlan[] Invocations;
			public int[] Lengths;
			public int[] LowerBounds;
			public SnapshotPackedArrays.Shape PackedShape;
			public byte[] PackedData;
			public List<(int Id, int Depth)> References;
			public int InlineDepth;
		}

		readonly Action checkpoint;
		readonly Action<int> progress;
		readonly SnapshotTypeRegistry registry;
		readonly SnapshotLimits limits;
		readonly SnapshotBudget budget;
		readonly SnapshotPackedArrays packedArrays;
		readonly Dictionary<string, List<Type>> externalTypes = new Dictionary<string, List<Type>>(StringComparer.Ordinal);
		readonly Dictionary<string, object> externals = new Dictionary<string, object>(StringComparer.Ordinal);
		Dictionary<SnapshotType, Dictionary<string, int>> fieldIndexes;
		NodePlan[] nodes;
		KeyValuePair<string, ValuePlan>[] roots;
		object[] objects;
		byte[] delegateStates;
		int migrations;
		int migratedNodes;

		public SnapshotGraphReader(SnapshotTypeRegistry registry, SnapshotLimits limits, Action checkpoint = null, Action<int> progress = null)
		{
			this.registry = registry;
			this.checkpoint = checkpoint;
			this.progress = progress;
			this.limits = limits;
			budget = new SnapshotBudget(limits);
			packedArrays = new SnapshotPackedArrays(registry, limits);
		}

		public IReadOnlyDictionary<string, object> Restore(byte[] bytes, ISnapshotExternalReferences resolver)
		{
			try
			{
				if (SnapshotWireCodec.IsWire(bytes))
					ReadWire(bytes);
				else
				{
					var document = SnapshotJson.Parse(bytes, limits);
					Migrate(document);
					if (migrations != 0)
						SnapshotJson.Write(document, limits);
					Read(document);
				}
				progress?.Invoke(45);
				ResolveExternals(resolver);
				Allocate();
				Populate();
				var restored = new Dictionary<string, object>(StringComparer.Ordinal);
				foreach (var root in roots)
					restored.Add(root.Key, Materialize(root.Value));
				progress?.Invoke(85);
				return new ReadOnlyDictionary<string, object>(restored);
			}
			finally
			{
				// Native/AOT stack lifetimes may retain this reader beyond Restore.
				// Drop temporary plans before presentation allocates textures and atlases.
				nodes = null;
				roots = null;
				objects = null;
				delegateStates = null;
				fieldIndexes = null;
				externalTypes.Clear();
				externals.Clear();
			}
		}

		void Migrate(JsonNode document)
		{
			var pending = new Stack<JsonNode>();
			pending.Push(document);
			while (pending.Count != 0)
			{
				if (++migratedNodes > limits.MaxJsonTokens)
					throw new InvalidDataException("Migrated snapshot node limit exceeded.");
				var node = pending.Pop();
				if (node is JsonObject value)
				{
					if (value.ContainsKey("type") && value.ContainsKey("schema"))
					{
						var id = SnapshotJson.String(value["type"]);
						var version = SnapshotJson.Int(value["schema"]);
						if (!registry.ById.TryGetValue(id, out var type) || version <= 0 || version > type.Version)
							throw new InvalidDataException("Unknown snapshot type or schema.");
						while (version < type.Version)
						{
							if (++migrations > limits.MaxMigrations || !registry.Migrations.TryGetValue((id, version), out var migrate))
								throw new InvalidDataException("No registered snapshot schema migration is available.");
							var objectId = value.ContainsKey("id") ? SnapshotJson.Int(value["id"]) : 0;
							migrate(value);
							if (SnapshotJson.String(value["type"]) != id || (objectId != 0 && SnapshotJson.Int(value["id"]) != objectId))
								throw new InvalidDataException("Snapshot migration changed a type or object identity.");
							value["schema"] = ++version;
						}
					}

					foreach (var item in value)
						if (item.Value != null)
							pending.Push(item.Value);
				}
				else if (node is JsonArray array)
					foreach (var item in array)
						if (item != null)
							pending.Push(item);
			}
		}

		void ReadWire(byte[] bytes)
		{
			var document = SnapshotWireCodec.IndexGraph(bytes, limits, checkpoint, progress);
			nodes = new NodePlan[document.Records.Length + 1];
			for (var index = 0; index < document.Records.Length; index++)
			{
				var record = document.Records[index];
				if (record.Id != index + 1 || !registry.ById.TryGetValue(record.Type, out var type) ||
					record.Schema > type.Version || type.Kind == SnapshotTypeKind.Enum)
					throw new InvalidDataException("Invalid snapshot object identity, type or schema.");
				nodes[index + 1] = new NodePlan { Type = type };
			}

			Migrate(document.Roots);
			var rootOwner = ReadRoots(document.Roots);
			// IndexGraph already validates the immutable input against the full wire budget.
			// Only migrations require re-encoding. If the first migration occurs late,
			// replay its unchanged prefix so the migrated document still has ONE budget.
			SnapshotWireCodec.Writer validator = null;
			var leaves = new SnapshotWireCodec.Leaf[Math.Min(64, limits.MaxFields)];
			try
			{
				if (migrations != 0)
				{
					validator = new SnapshotWireCodec.Writer(limits, retainBytes: false);
					validator.StartGraph(document.Roots);
				}
				for (var index = 0; index < document.Records.Length; index++)
				{
					if ((index & 127) == 0)
					{
						progress?.Invoke(20 + (int)(25L * index / Math.Max(1, document.Records.Length)));
						checkpoint?.Invoke();
					}
					var node = nodes[index + 1];
					var header = document.Records[index];
					if (validator == null && header.Schema == node.Type.Version &&
						(node.Type.Kind == SnapshotTypeKind.Object || node.Type.Kind == SnapshotTypeKind.Struct) &&
						node.Type.Fields.Length <= leaves.Length)
					{
						var fields = node.Type.Fields;
						var visited = document.ReadFlatFields(header.Offset, fields, leaves);
						if (visited > 0)
						{
							migratedNodes += visited;
							if (migratedNodes > limits.MaxJsonTokens)
								throw new InvalidDataException("Migrated snapshot node limit exceeded.");

							node.Fields = new ValuePlan[fields.Length];
							for (var i = 0; i < fields.Length; i++)
								node.Fields[i] = Value(null, fields[i].Field.FieldType, node, 1, leaf: leaves[i]);
							continue;
						}
					}

					var record = document.ReadRecord(index);
					Migrate(record);
					if (SnapshotJson.Int(record["id"]) != index + 1 || Type(record) != nodes[index + 1].Type)
						throw new InvalidDataException("Snapshot migration changed an object identity or type.");
					if (validator == null && migrations != 0)
					{
						validator = new SnapshotWireCodec.Writer(limits, retainBytes: false);
						validator.StartGraph(document.Roots);
						for (var previous = 0; previous < index; previous++)
						{
							if ((previous & 127) == 0)
								checkpoint?.Invoke();
							validator.AddRecord(document.ReadRecord(previous));
						}
					}
					validator?.AddRecord(record);
					ReadNode(nodes[index + 1], record);
				}
				validator?.FinishGraph(returnBytes: false);
			}
			finally
			{
				validator?.Dispose();
			}
			CheckReachability(rootOwner);
		}

		void Read(JsonObject document)
		{
			SnapshotJson.Properties(document, "format", "version", "roots", "objects");
			if (SnapshotJson.String(document["format"]) != "OpenRA.DirectSnapshot" || SnapshotJson.Int(document["version"]) != 1)
				throw new InvalidDataException("Unknown direct snapshot format.");
			var records = SnapshotJson.Array(document["objects"]);
			var rootValues = SnapshotJson.Array(document["roots"]);
			if (records.Count > limits.MaxObjects || rootValues.Count == 0 || rootValues.Count > limits.MaxRoots)
				throw new InvalidDataException("Snapshot object or root limit exceeded.");
			nodes = new NodePlan[records.Count + 1];
			for (var index = 0; index < records.Count; index++)
			{
				var record = SnapshotJson.Object(records[index]);
				if (SnapshotJson.Int(record["id"]) != index + 1)
					throw new InvalidDataException("Snapshot object IDs must be unique and consecutive.");
				var type = Type(record);
				if (type.Kind == SnapshotTypeKind.Enum)
					throw new InvalidDataException("Enum values cannot appear in the snapshot object table.");
				nodes[index + 1] = new NodePlan { Type = type };
			}

			var rootOwner = ReadRoots(rootValues);
			for (var index = 1; index < nodes.Length; index++)
				ReadNode(nodes[index], SnapshotJson.Object(records[index - 1]));
			CheckReachability(rootOwner);
		}

		NodePlan ReadRoots(JsonArray rootValues)
		{
			if (rootValues.Count == 0 || rootValues.Count > limits.MaxRoots)
				throw new InvalidDataException("Snapshot root limit exceeded.");
			var rootOwner = new NodePlan();
			var names = new HashSet<string>(StringComparer.Ordinal);
			roots = new KeyValuePair<string, ValuePlan>[rootValues.Count];
			for (var index = 0; index < roots.Length; index++)
			{
				var root = SnapshotJson.Object(rootValues[index]);
				SnapshotJson.Properties(root, "name", "value");
				var name = Name(root["name"]);
				if (!names.Add(name))
					throw new InvalidDataException("Duplicate snapshot root name.");
				roots[index] = new KeyValuePair<string, ValuePlan>(name, Value(root["value"], typeof(object), rootOwner, 0));
			}

			return rootOwner;
		}

		SnapshotType Type(JsonObject node)
		{
			if (!registry.ById.TryGetValue(SnapshotJson.String(node["type"]), out var type) || SnapshotJson.Int(node["schema"]) != type.Version)
				throw new InvalidDataException("Unknown snapshot type or schema.");
			return type;
		}

		static string Name(JsonNode node) => CheckName(SnapshotJson.String(node));

		static string CheckName(string name)
		{
			if (string.IsNullOrWhiteSpace(name))
				throw new InvalidDataException("Snapshot names and resource keys must be nonempty.");
			return name;
		}

		ValuePlan Value(JsonNode source, Type expected, NodePlan owner, int depth,
			bool boxedCallbackTarget = false, SnapshotWireCodec.Leaf leaf = default)
		{
			budget.Value(depth);
			owner.InlineDepth = Math.Max(owner.InlineDepth, depth);
			// Indexed leaves have already matched the exact property names,
			// counts and token types. Both representations use the same validation.
			var value = leaf.Kind == null ? SnapshotJson.Object(source) : null;
			var kind = leaf.Kind ?? SnapshotJson.String(value["kind"]);
			ValuePlan result;
			Type actual;
			switch (kind)
			{
				case "null":
					if (value != null)
						SnapshotJson.Properties(value, "kind");
					result = ValuePlan.FromScalar(null);
					actual = null;
					break;
				case "string":
					if (value != null)
						SnapshotJson.Properties(value, "kind", "value");
					result = ValuePlan.FromScalar(leaf.Text ?? SnapshotJson.String(value["value"]));
					actual = typeof(string);
					break;
				case "scalar":
					if (value != null)
						SnapshotJson.Properties(value, "kind", "type", "value");
					var scalar = SnapshotScalar.Decode(leaf.ScalarType ?? SnapshotJson.String(value["type"]),
						leaf.Text ?? SnapshotJson.String(value["value"]));
					result = ValuePlan.FromScalar(scalar);
					actual = scalar.GetType();
					break;
				case "reference":
					if (value != null)
						SnapshotJson.Properties(value, "kind", "id");
					if (expected.IsValueType && !boxedCallbackTarget)
						throw new InvalidDataException("Snapshot value fields require inline values.");
					var reference = value == null ? leaf.Reference : SnapshotJson.Int(value["id"]);
					if (reference <= 0 || reference >= nodes.Length)
						throw new InvalidDataException("Invalid snapshot reference ID.");
					result = ValuePlan.FromReference(reference);
					actual = nodes[reference].Type.RuntimeType;
					(owner.References ??= new List<(int, int)>()).Add((reference, depth));
					break;
				case "external":
					if (value != null)
						SnapshotJson.Properties(value, "kind", "key");
					var key = value == null ? CheckName(leaf.Text) : Name(value["key"]);
					if (!externalTypes.TryGetValue(key, out var types))
					{
						types = new List<Type>();
						externalTypes.Add(key, types);
					}
					if (!types.Contains(expected))
						types.Add(expected);
					return ValuePlan.FromExternal(key);
				case "struct":
					SnapshotJson.Properties(value, "kind", "type", "schema", "fields");
					var structType = Type(value);
					if (structType.Kind != SnapshotTypeKind.Struct)
						throw new InvalidDataException("Snapshot inline value is not a registered struct.");
					actual = structType.RuntimeType;
					result = ValuePlan.FromStruct(structType, Fields(value["fields"], structType, owner, depth));
					break;
				case "enum":
					SnapshotJson.Properties(value, "kind", "type", "schema", "value");
					var type = Type(value);
					if (type.Kind != SnapshotTypeKind.Enum)
						throw new InvalidDataException("Snapshot inline value is not a registered enum.");
					var number = Value(value["value"], Enum.GetUnderlyingType(type.RuntimeType), owner, depth + 1);
					result = number.AsEnum(type.RuntimeType);
					actual = type.RuntimeType;
					break;
				default: throw new InvalidDataException("Unknown snapshot value kind.");
			}

			CheckAssignable(expected, actual);
			return result;
		}

		internal static void CheckAssignable(Type expected, Type actual)
		{
			if (actual == null)
			{
				if (expected.IsValueType && Nullable.GetUnderlyingType(expected) == null)
					throw new InvalidDataException("Null snapshot value cannot populate a nonnullable field.");
			}
			else if (!expected.IsAssignableFrom(actual) && Nullable.GetUnderlyingType(expected) != actual)
				throw new InvalidDataException("Snapshot value type is incompatible with its registered field.");
		}

		int ReorderedFieldIndex(SnapshotType type, string name)
		{
			fieldIndexes ??= new Dictionary<SnapshotType, Dictionary<string, int>>();
			if (!fieldIndexes.TryGetValue(type, out var names))
			{
				names = new Dictionary<string, int>(type.Fields.Length, StringComparer.Ordinal);
				for (var i = 0; i < type.Fields.Length; i++)
					names.Add(type.Fields[i].Name, i);
				fieldIndexes.Add(type, names);
			}

			if (!names.TryGetValue(name, out var index))
				throw new InvalidDataException("Unknown or duplicate snapshot field.");
			return index;
		}

		ValuePlan[] Fields(JsonNode source, SnapshotType type, NodePlan owner, int depth)
		{
			var fields = SnapshotJson.Array(source);
			if (fields.Count != type.Fields.Length || fields.Count > limits.MaxFields)
				throw new InvalidDataException("Snapshot field count does not match its registered schema.");
			var result = new ValuePlan[type.Fields.Length];
			for (var position = 0; position < fields.Count; position++)
			{
				var field = SnapshotJson.Object(fields[position]);
				SnapshotJson.Properties(field, "name", "value");
				// Capture emits schema order. Migrated and older records may reorder fields.
				var name = SnapshotJson.String(field["name"]);
				var index = name == type.Fields[position].Name ? position : ReorderedFieldIndex(type, name);
				if (result[index].IsSet)
					throw new InvalidDataException("Unknown or duplicate snapshot field.");
				result[index] = Value(field["value"], type.Fields[index].Field.FieldType, owner, depth + 1);
			}
			return result;
		}

		void ReadNode(NodePlan node, JsonObject record)
		{
			switch (node.Type.Kind)
			{
				case SnapshotTypeKind.Object:
				case SnapshotTypeKind.Struct:
					SnapshotJson.Properties(record, "id", "type", "schema", "fields");
					node.Fields = Fields(record["fields"], node.Type, node, 0);
					break;
				case SnapshotTypeKind.Array: ReadArray(node, record); break;
				case SnapshotTypeKind.Collection: ReadCollection(node, record); break;
				case SnapshotTypeKind.Delegate: ReadDelegate(node, record); break;
				default: throw new InvalidDataException("Invalid snapshot object kind.");
			}
		}

		void ReadArray(NodePlan node, JsonObject record)
		{
			var packed = record.ContainsKey("packed");
			var repeated = record.ContainsKey("runs");
			SnapshotJson.Properties(record, "id", "type", "schema", "lengths", "lowerBounds", packed ? "packed" : repeated ? "runs" : "items");
			var lengths = SnapshotJson.Array(record["lengths"]);
			var lower = SnapshotJson.Array(record["lowerBounds"]);
			var rank = node.Type.RuntimeType.GetArrayRank();
			if (rank > limits.MaxArrayRank || lengths.Count != rank || lower.Count != rank)
				throw new InvalidDataException("Snapshot array rank mismatch.");
			node.Lengths = new int[rank];
			node.LowerBounds = new int[rank];
			long count = 1;
			for (var dimension = 0; dimension < rank; dimension++)
			{
				var length = SnapshotJson.Int(lengths[dimension]);
				var start = SnapshotJson.Int(lower[dimension]);
				if (length < 0 || length > limits.MaxCollectionItems || (long)start + length - 1 > int.MaxValue)
					throw new InvalidDataException("Invalid snapshot array bounds.");
				node.Lengths[dimension] = length;
				node.LowerBounds[dimension] = start;
				count *= length;
				if (count > limits.MaxCollectionItems)
					throw new InvalidDataException("Snapshot array element limit exceeded.");
			}

			if (node.Type.RuntimeType.IsSZArray && node.LowerBounds[0] != 0)
				throw new InvalidDataException("Vector snapshots require zero lower bounds.");
			if (packed)
			{
				node.PackedShape = packedArrays.TryShape(node.Type.RuntimeType.GetElementType());
				packedArrays.CountArrayItems(budget, (int)count, node.PackedShape);
				node.PackedData = packedArrays.Read(SnapshotJson.Object(record["packed"]), node.PackedShape, (int)count, budget, 1);
				node.InlineDepth = node.PackedShape.Depth + 1;
				return;
			}
			budget.Items((int)count);
			if (repeated)
			{
				ReadArrayRuns(node, SnapshotJson.Array(record["runs"]), (int)count);
				return;
			}
			var items = SnapshotJson.Array(record["items"]);
			if (count != items.Count)
				throw new InvalidDataException("Snapshot array dimensions do not match its items.");
			node.ArrayValues = new ValuePlan[items.Count];
			for (var index = 0; index < items.Count; index++)
				node.ArrayValues[index] = Value(items[index], node.Type.RuntimeType.GetElementType(), node, 1);
		}

		void ReadArrayRuns(NodePlan node, JsonArray runs, int count)
		{
			if (runs.Count > count)
				throw new InvalidDataException("Snapshot array run count exceeds its dimensions.");
			node.ArrayValues = new ValuePlan[runs.Count];
			node.RunLengths = new int[runs.Count];
			var remaining = count;
			for (var index = 0; index < runs.Count; index++)
			{
				var run = SnapshotJson.Array(runs[index]);
				if (run.Count != 2)
					throw new InvalidDataException("Snapshot array runs require a length and value.");
				var length = SnapshotJson.Int(run[0]);
				if (length <= 0 || length > remaining)
					throw new InvalidDataException("Snapshot array run exceeds its remaining dimensions.");
				remaining -= length;
				node.RunLengths[index] = length;
				var before = budget.ValueCount;
				node.ArrayValues[index] = Value(run[1], node.Type.RuntimeType.GetElementType(), node, 1);
				budget.RepeatValues(budget.ValueCount - before, length - 1);
			}
			if (remaining != 0)
				throw new InvalidDataException("Snapshot array runs do not fill its dimensions.");
		}

		void ReadCollection(NodePlan node, JsonObject record)
		{
			var hasColumns = record.ContainsKey("columns");
			if (hasColumns)
				SnapshotJson.Properties(record, "id", "type", "schema", "count", "columns", "comparer", "state");
			else
				SnapshotJson.Properties(record, "id", "type", "schema", "items", "comparer", "state");
			var adapter = node.Type.Collection;
			var items = hasColumns ? null : SnapshotJson.Array(record["items"]);
			node.CollectionCount = hasColumns ? SnapshotJson.Int(record["count"]) : items.Count;
			budget.Items(node.CollectionCount);
			var comparerKind = SnapshotJson.String(SnapshotJson.Object(record["comparer"])["kind"]);
			if (comparerKind != "null" && (comparerKind != "external" || adapter.ComparerType == null))
				throw new InvalidDataException("Snapshot comparers must be registered external resources.");
			node.Comparer = Value(record["comparer"], adapter.ComparerType ?? typeof(object), node, 1);
			if (adapter.StateType == null && SnapshotJson.String(SnapshotJson.Object(record["state"])["kind"]) != "null")
				throw new InvalidDataException("Unregistered snapshot collection state.");
			node.State = Value(record["state"], adapter.StateType ?? typeof(object), node, 1);
			if (hasColumns)
			{
				ReadCollectionColumns(node, SnapshotJson.Array(record["columns"]));
				return;
			}
			node.Items = new ValuePlan[items.Count][];
			for (var index = 0; index < items.Count; index++)
			{
				var row = SnapshotJson.Array(items[index]);
				if (row.Count != adapter.ItemTypes.Length)
					throw new InvalidDataException("Snapshot collection row does not match its adapter.");
				var values = new ValuePlan[row.Count];
				for (var column = 0; column < row.Count; column++)
					values[column] = Value(row[column], adapter.ItemTypes[column], node, 1);
				node.Items[index] = values;
			}
		}

		void ReadCollectionColumns(NodePlan node, JsonArray columns)
		{
			var itemTypes = node.Type.Collection.ItemTypes;
			if (columns.Count != itemTypes.Length)
				throw new InvalidDataException("Snapshot collection columns do not match its adapter.");
			node.Columns = new ColumnPlan[columns.Count];
			for (var column = 0; column < columns.Count; column++)
			{
				var source = SnapshotJson.Object(columns[column]);
				var plan = new ColumnPlan();
				node.Columns[column] = plan;
				if (source.ContainsKey("packed"))
				{
					SnapshotJson.Properties(source, "packed");
					plan.PackedShape = packedArrays.TryShape(itemTypes[column]);
					plan.PackedData = packedArrays.Read(SnapshotJson.Object(source["packed"]), plan.PackedShape, node.CollectionCount, budget, 1);
					node.InlineDepth = Math.Max(node.InlineDepth, plan.PackedShape.Depth + 1);
				}
				else
				{
					SnapshotJson.Properties(source, "items");
					var items = SnapshotJson.Array(source["items"]);
					if (items.Count != node.CollectionCount)
						throw new InvalidDataException("Snapshot collection column count differs from its row count.");
					plan.Items = new ValuePlan[items.Count];
					for (var index = 0; index < items.Count; index++)
						plan.Items[index] = Value(items[index], itemTypes[column], node, 1);
				}
			}
		}

		void ReadDelegate(NodePlan node, JsonObject record)
		{
			SnapshotJson.Properties(record, "id", "type", "schema", "invocations");
			var invocations = SnapshotJson.Array(record["invocations"]);
			if (invocations.Count == 0 || invocations.Count > limits.MaxInvocations)
				throw new InvalidDataException("Snapshot invocation limit exceeded.");
			budget.Items(invocations.Count);
			node.Invocations = new InvocationPlan[invocations.Count];
			for (var index = 0; index < invocations.Count; index++)
			{
				var invocation = SnapshotJson.Object(invocations[index]);
				SnapshotJson.Properties(invocation, "callback", "bound", "target");
				if (!registry.Callbacks.TryGetValue(SnapshotJson.String(invocation["callback"]), out var method))
					throw new InvalidDataException("Unknown snapshot callback ID.");
				var bound = SnapshotJson.Bool(invocation["bound"]);
				var parameters = method.GetParameters();
				if (bound && method.IsStatic && parameters.Length == 0)
					throw new InvalidDataException("Invalid bound static callback.");
				var targetType = bound ? method.IsStatic ? parameters[0].ParameterType : method.DeclaringType : typeof(object);
				ValidateCallbackSignature(node.Type.RuntimeType, method, bound);
				var targetKind = SnapshotJson.String(SnapshotJson.Object(invocation["target"])["kind"]);
				if (targetKind == "struct")
					throw new InvalidDataException("Boxed struct callback targets require an object reference.");
				var target = Value(invocation["target"], targetType, node, 1, boxedCallbackTarget: true);
				if (bound && !method.IsStatic && targetKind == "null")
					throw new InvalidDataException("Bound instance callbacks require a target.");
				if (!bound && targetKind != "null")
					throw new InvalidDataException("Open snapshot callbacks cannot have a bound target.");
				node.Invocations[index] = new InvocationPlan { Method = method, Bound = bound, Target = target };
			}
		}


		static void ValidateCallbackSignature(Type delegateType, MethodInfo method, bool bound)
		{
			var invoke = delegateType.GetMethod("Invoke");
			var expected = invoke.GetParameters();
			var parameters = method.GetParameters();
			var parameterOffset = method.IsStatic && bound ? 1 : 0;
			var receiverOffset = !method.IsStatic && !bound ? 1 : 0;
			if (expected.Length != parameters.Length - parameterOffset + receiverOffset || !SignatureAssignable(invoke.ReturnType, method.ReturnType))
				throw new InvalidDataException("Snapshot callback signature does not match its registered delegate.");
			if (receiverOffset != 0)
			{
				var receiverType = method.DeclaringType.IsValueType ? method.DeclaringType.MakeByRefType() : method.DeclaringType;
				if (!SignatureAssignable(receiverType, expected[0].ParameterType))
					throw new InvalidDataException("Snapshot open callback receiver is incompatible.");
			}
			for (var index = receiverOffset; index < expected.Length; index++)
				if (!SignatureAssignable(parameters[index - receiverOffset + parameterOffset].ParameterType, expected[index].ParameterType))
					throw new InvalidDataException("Snapshot callback parameter is incompatible.");
		}

		static bool SignatureAssignable(Type destination, Type source) => destination == source ||
			(!destination.IsValueType && !source.IsValueType && !destination.IsByRef && !source.IsByRef && destination.IsAssignableFrom(source));

		void CheckReachability(NodePlan rootOwner)
		{
			var depths = Enumerable.Repeat(int.MaxValue, nodes.Length).ToArray();
			var pending = new Queue<(int Id, int Depth)>();
			foreach (var reference in rootOwner.References ?? Enumerable.Empty<(int Id, int Depth)>())
				pending.Enqueue(reference);
			while (pending.Count != 0)
			{
				var current = pending.Dequeue();
				if (current.Depth >= depths[current.Id])
					continue;
				depths[current.Id] = current.Depth;
				foreach (var child in nodes[current.Id].References ?? Enumerable.Empty<(int Id, int Depth)>())
					if ((long)current.Depth + child.Depth <= limits.MaxDepth)
						pending.Enqueue((child.Id, current.Depth + child.Depth));
			}

			for (var index = 1; index < nodes.Length; index++)
				if (depths[index] == int.MaxValue || (long)depths[index] + nodes[index].InlineDepth > limits.MaxDepth)
					throw new InvalidDataException("Snapshot contains an unreachable object or exceeds its graph depth limit: " +
						$"id={index}, type={nodes[index].Type.Id}, depth={depths[index]}, inline={nodes[index].InlineDepth}.");

			// Reachability has been validated. Do not retain its edge lists while
			// allocating the replacement world alongside the decoded value plans.
			for (var index = 1; index < nodes.Length; index++)
				nodes[index].References = null;
		}

		void ResolveExternals(ISnapshotExternalReferences resolver)
		{
			foreach (var binding in externalTypes)
			{
				var value = resolver?.Resolve(binding.Key);
				if (value == null)
					throw new InvalidDataException("Snapshot external resource is unavailable: " + binding.Key);
				foreach (var expected in binding.Value)
					CheckAssignable(expected, value.GetType());
				externals.Add(binding.Key, value);
			}
		}

		void Allocate()
		{
			objects = new object[nodes.Length];
			delegateStates = new byte[nodes.Length];
			var identities = new HashSet<object>(externals.Values, SnapshotReferenceComparer.Instance);
			try
			{
				for (var index = 1; index < nodes.Length; index++)
				{
					if ((index & 127) == 0)
						{
							progress?.Invoke(45 + (int)(10L * index / Math.Max(1, nodes.Length)));
							checkpoint?.Invoke();
						}
					var node = nodes[index];
					object value;
					switch (node.Type.Kind)
					{
						case SnapshotTypeKind.Object:
						case SnapshotTypeKind.Struct: value = FormatterServices.GetUninitializedObject(node.Type.RuntimeType); break;
						case SnapshotTypeKind.Array:
							var array = node.Type.CreateArray((int[])node.Lengths.Clone(), (int[])node.LowerBounds.Clone());
							CheckArray(node, array);
							value = array;
							break;
						case SnapshotTypeKind.Collection:
							value = node.Type.Collection.Create(node.CollectionCount, Materialize(node.Comparer));
							if (value != null && value.GetType() == node.Type.RuntimeType && node.Type.Collection.Count(value) != 0)
								throw new InvalidDataException("Snapshot collection factory must return an empty collection.");
							break;
						case SnapshotTypeKind.Delegate: continue;
						default: throw new InvalidDataException("Invalid snapshot allocation kind.");
					}

					if (value == null || value.GetType() != node.Type.RuntimeType || !identities.Add(value))
						throw new InvalidDataException("Snapshot factories must return unique private objects of their registered type.");
					objects[index] = value;
				}

				for (var index = 1; index < nodes.Length; index++)
					if (nodes[index].Type.Kind == SnapshotTypeKind.Delegate)
						BuildDelegate(index, 0);
			}
			catch (Exception exception) when (exception is ArgumentException || exception is InvalidOperationException || exception is TargetInvocationException || exception is MemberAccessException || exception is SerializationException)
			{
				throw new InvalidDataException("Snapshot allocation failed.", exception);
			}
		}

		static void CheckArray(NodePlan node, Array array)
		{
			if (array == null || array.GetType() != node.Type.RuntimeType || array.Rank != node.Lengths.Length)
				throw new InvalidDataException("Snapshot array factory returned an incompatible array.");
			for (var dimension = 0; dimension < array.Rank; dimension++)
				if (array.GetLength(dimension) != node.Lengths[dimension] || array.GetLowerBound(dimension) != node.LowerBounds[dimension])
					throw new InvalidDataException("Snapshot array factory returned an incompatible shape.");
		}

		Delegate BuildDelegate(int id, int depth)
		{
			if (objects[id] != null)
				return (Delegate)objects[id];
			if (depth > limits.MaxDepth || delegateStates[id] != 0)
				throw new InvalidDataException("Invalid cyclic snapshot delegate dependency.");
			delegateStates[id] = 1;
			var node = nodes[id];
			var invocations = new Delegate[node.Invocations.Length];
			for (var index = 0; index < invocations.Length; index++)
			{
				var invocation = node.Invocations[index];
				if (invocation.Target.Reference != 0 && nodes[invocation.Target.Reference].Type.Kind == SnapshotTypeKind.Delegate)
					BuildDelegate(invocation.Target.Reference, depth + 1);
				invocations[index] = invocation.Bound ? invocation.Method.CreateDelegate(node.Type.RuntimeType, Materialize(invocation.Target)) : invocation.Method.CreateDelegate(node.Type.RuntimeType);
			}
			var result = Delegate.Combine(invocations);
			objects[id] = result;
			delegateStates[id] = 2;
			return result;
		}

		object Materialize(ValuePlan value) => value.Materialize(this);

		void SetFields(object target, SnapshotType type, ValuePlan[] fields)
		{
			for (var index = 0; index < fields.Length; index++)
				type.Fields[index].Field.SetValue(target, Materialize(fields[index]));
		}

		void Populate()
		{
			try
			{
				for (var index = 1; index < nodes.Length; index++)
				{
					if ((index & 127) == 0)
						{
							progress?.Invoke(55 + (int)(15L * index / Math.Max(1, nodes.Length)));
							checkpoint?.Invoke();
						}
					var node = nodes[index];
					if (node.Type.Kind == SnapshotTypeKind.Object || node.Type.Kind == SnapshotTypeKind.Struct)
					{
						SetFields(objects[index], node.Type, node.Fields);
						node.Fields = null;
					}
					else if (node.Type.Kind == SnapshotTypeKind.Array)
					{
						PopulateArray((Array)objects[index], node);
						node.ArrayValues = null;
						node.RunLengths = null;
						node.PackedData = null;
					}
				}

				// Key/comparer callbacks observe restored object fields and sequences before hashing.
				PopulateCollections(false);
				PopulateCollections(true);
				for (var index = 1; index < nodes.Length; index++)
					if (nodes[index].Type.Kind == SnapshotTypeKind.Collection)
						nodes[index].Type.Collection.RestoreState?.Invoke(objects[index], Materialize(nodes[index].State));
				for (var index = 1; index < nodes.Length; index++)
				{
					if ((index & 127) == 0)
						{
							progress?.Invoke(55 + (int)(15L * index / Math.Max(1, nodes.Length)));
							checkpoint?.Invoke();
						}
					var node = nodes[index];
					if (node.Type.Kind != SnapshotTypeKind.Collection)
						continue;
					var adapter = node.Type.Collection;
					if (adapter.Count(objects[index]) != node.CollectionCount)
						throw new InvalidDataException("Snapshot collection lost or duplicated entries.");
					if (adapter.Contains != null)
						foreach (var row in CollectionRows(node))
							if (!adapter.Contains(objects[index], row))
								throw new InvalidDataException("Snapshot collection membership changed while its graph was populated.");
				}
			}
			catch (Exception exception) when (exception is ArgumentException || exception is InvalidOperationException || exception is TargetInvocationException || exception is MemberAccessException)
			{
				throw new InvalidDataException("Snapshot graph population failed.", exception);
			}
		}

		void PopulateCollections(bool afterItems)
		{
			for (var index = 1; index < nodes.Length; index++)
			{
				if ((index & 127) == 0)
					{
						progress?.Invoke(70 + (int)(10L * index / Math.Max(1, nodes.Length)));
						checkpoint?.Invoke();
					}
				var node = nodes[index];
				if (node.Type.Kind != SnapshotTypeKind.Collection || node.Type.Collection.PopulateAfterItems != afterItems)
					continue;
				foreach (var row in CollectionRows(node))
					node.Type.Collection.Add(objects[index], row);
			}
		}

		IEnumerable<object[]> CollectionRows(NodePlan node)
		{
			if (node.Columns == null)
			{
				foreach (var row in node.Items)
					yield return row.Select(Materialize).ToArray();
				yield break;
			}
			var readers = new BinaryReader[node.Columns.Length];
			try
			{
				for (var column = 0; column < readers.Length; column++)
					if (node.Columns[column].PackedData != null)
						readers[column] = new BinaryReader(new MemoryStream(node.Columns[column].PackedData, false));
				for (var index = 0; index < node.CollectionCount; index++)
				{
					var values = new object[readers.Length];
					for (var column = 0; column < readers.Length; column++)
						values[column] = readers[column] == null ? Materialize(node.Columns[column].Items[index]) :
							node.Columns[column].PackedShape.Read(readers[column]);
					yield return values;
				}
			}
			finally
			{
				foreach (var reader in readers)
					reader?.Dispose();
			}
		}

		IEnumerable<object> ArrayItems(NodePlan node, int count)
		{
			if (node.PackedData != null)
			{
				using var reader = new BinaryReader(new MemoryStream(node.PackedData, false));
				for (var index = 0; index < count; index++)
					yield return node.PackedShape.Read(reader);
				yield break;
			}

			for (var index = 0; index < node.ArrayValues.Length; index++)
			{
				var length = node.RunLengths == null ? 1 : node.RunLengths[index];
				for (var repeat = 0; repeat < length; repeat++)
					yield return Materialize(node.ArrayValues[index]);
			}
		}

		void PopulateArray(Array array, NodePlan node)
		{
			var coordinates = (int[])node.LowerBounds.Clone();
			foreach (var value in ArrayItems(node, array.Length))
			{
				array.SetValue(value, coordinates);
				for (var dimension = coordinates.Length - 1; dimension >= 0; dimension--)
				{
					if ((long)coordinates[dimension] + 1 < (long)node.LowerBounds[dimension] + node.Lengths[dimension])
					{
						coordinates[dimension]++;
						break;
					}
					coordinates[dimension] = node.LowerBounds[dimension];
				}
			}
		}
	}
}
