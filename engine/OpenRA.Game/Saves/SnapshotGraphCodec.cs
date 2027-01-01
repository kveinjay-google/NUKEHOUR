using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;

namespace OpenRA.Saves
{
	// Registrations are copied at construction. The caller captures at a quiescent simulation boundary.
	// Capture finishes in memory before the caller can publish or replace any save file.
	public sealed class SnapshotGraphCodec
	{
		readonly SnapshotTypeRegistry registry;
		readonly SnapshotLimits limits;

		public SnapshotGraphCodec(SnapshotTypeRegistry registry, SnapshotLimits limits = null)
		{
			this.registry = (registry ?? throw new ArgumentNullException(nameof(registry))).Copy();
			this.limits = limits ?? new SnapshotLimits();
			this.limits.Validate();
			foreach (var type in this.registry.ById.Values)
				if (type.Fields.Length > this.limits.MaxFields)
					throw new ArgumentException("Registered snapshot field count exceeds the configured limit.", nameof(registry));
		}

		public byte[] Capture(IReadOnlyDictionary<string, object> roots, ISnapshotExternalReferences resolver = null,
			Action checkpoint = null, Action<int> progress = null)
		{
			if (roots == null)
				throw new ArgumentNullException(nameof(roots));
			return new CaptureSession(registry, limits, resolver, checkpoint, progress).Capture(roots);
		}

		// Restoration always builds a private graph. No field assignments target externally bound resources.
		// Validation is the caller's final compatibility/invariant gate before committing a restored world.
		public IReadOnlyDictionary<string, object> Restore(byte[] bytes, ISnapshotExternalReferences resolver = null,
			Action<IReadOnlyDictionary<string, object>> validate = null, Action checkpoint = null, Action<int> progress = null)
		{
			var restored = new SnapshotGraphReader(registry, limits, checkpoint, progress).Restore(bytes, resolver);
			validate?.Invoke(restored);
			return restored;
		}

		sealed class CaptureSession
		{
			readonly SnapshotTypeRegistry registry;
			readonly SnapshotLimits limits;
			readonly ISnapshotExternalReferences resolver;
			readonly Action checkpoint;
			readonly Action<int> progress;
			readonly SnapshotBudget budget;
			readonly SnapshotPackedArrays packedArrays;
			readonly Dictionary<object, int> ids = new Dictionary<object, int>(SnapshotReferenceComparer.Instance);
			readonly Dictionary<string, object> externalValues = new Dictionary<string, object>(StringComparer.Ordinal);
			readonly Dictionary<object, string> externalKeys = new Dictionary<object, string>(SnapshotReferenceComparer.Instance);
			readonly List<(object Value, SnapshotType Type, int Depth)> pending = new List<(object, SnapshotType, int)>();

			public CaptureSession(SnapshotTypeRegistry registry, SnapshotLimits limits, ISnapshotExternalReferences resolver, Action checkpoint, Action<int> progress)
			{
				this.registry = registry;
				this.limits = limits;
				this.resolver = resolver;
				this.checkpoint = checkpoint;
				this.progress = progress;
				budget = new SnapshotBudget(limits);
				packedArrays = new SnapshotPackedArrays(registry, limits);
			}

			public byte[] Capture(IReadOnlyDictionary<string, object> roots)
			{
				if (roots.Count == 0 || roots.Count > limits.MaxRoots)
					throw new InvalidDataException("Invalid snapshot root count.");
				var rootNodes = new JsonArray();
				foreach (var root in roots.OrderBy(pair => pair.Key, StringComparer.Ordinal))
				{
					Name(root.Key);
					rootNodes.Add(new JsonObject { ["name"] = root.Key, ["value"] = Value(root.Value, 0) });
				}

				using var trace = DiagnosticTrace.Scope(DiagnosticSubsystem.Storage, "Save.EncodeGraph");
				using var writer = new SnapshotWireCodec.Writer(limits);
				writer.StartGraph(rootNodes);
				for (var index = 0; index < pending.Count; index++)
				{
					if ((index & 127) == 0)
					{
						trace.Progress(index, pending.Count);
						progress?.Invoke((int)(70L * index / Math.Max(1, pending.Count)));
						checkpoint?.Invoke();
					}
					var entry = pending[index];
					if (entry.Type.Kind == SnapshotTypeKind.Object || entry.Type.Kind == SnapshotTypeKind.Struct)
					{
						writer.StartRecord();
						var output = Typed(entry.Type, writer, 2);
						output.Integer("id", index + 1);
						Fields(output, entry.Value, entry.Type, entry.Depth);
						continue;
					}

					var record = Typed(entry.Type, null, 2).Json;
					record["id"] = index + 1;
					switch (entry.Type.Kind)
					{
						case SnapshotTypeKind.Array: CaptureArray(record, (Array)entry.Value, entry.Depth); break;
						case SnapshotTypeKind.Collection: CaptureCollection(record, entry.Value, entry.Type.Collection, entry.Depth); break;
						case SnapshotTypeKind.Delegate: CaptureDelegate(record, (Delegate)entry.Value, entry.Depth); break;
						default: throw new InvalidDataException("Invalid snapshot object kind.");
					}

					writer.AddRecord(record);
				}

				progress?.Invoke(75);
				return writer.FinishGraph();
			}

			void Name(string name)
			{
				if (string.IsNullOrWhiteSpace(name))
					throw new InvalidDataException("Snapshot names and external keys must be nonempty.");
				budget.String(name);
			}

			// Collection compression needs inspectable JSON. Plain object fields can
			// stream directly. Both paths share discovery, traversal and validation.
			readonly struct Output
			{
				public readonly SnapshotWireCodec.Writer Wire;
				public readonly JsonObject Json;
				public readonly int Level;

				public Output(SnapshotWireCodec.Writer wire, int level, int count)
				{
					Wire = wire;
					Level = level;
					Json = wire == null ? new JsonObject() : null;
					wire?.Container(count, level, true);
				}

				public void Text(string name, string text)
				{
					if (Wire != null)
						Wire.TextProperty(name, text);
					else
						Json[name] = text;
				}

				public void Integer(string name, int value)
				{
					if (Wire != null)
						Wire.IntegerProperty(name, value);
					else
						Json[name] = value;
				}
			}

			Output Typed(SnapshotType type, SnapshotWireCodec.Writer wire, int level)
			{
				budget.String(type.Id);
				var output = new Output(wire, level, 4);
				output.Text("type", type.Id);
				output.Integer("schema", type.Version);
				return output;
			}

			string ExternalKey(object value)
			{
				if (resolver == null || !resolver.TryGetKey(value, out var key))
					return null;
				Name(key);
				if ((externalValues.TryGetValue(key, out var existing) && !ReferenceEquals(existing, value)) ||
					(externalKeys.TryGetValue(value, out var previousKey) && previousKey != key))
					throw new InvalidDataException("Snapshot external keys must have stable unique bindings.");
				externalValues[key] = value;
				externalKeys[value] = key;
				return key;
			}

			void Child(Output parent, object value, int depth, Type declaredType = null)
			{
				parent.Wire?.Property("value");
				var child = Value(value, depth, declaredType, parent.Wire, parent.Level + 1);
				if (parent.Json != null)
					parent.Json["value"] = child;
			}

			JsonObject Value(object value, int depth, Type declaredType = null,
				SnapshotWireCodec.Writer wire = null, int level = 0)
			{
				budget.Value(depth);
				Output result;
				if (value == null)
				{
					result = new Output(wire, level, 1);
					result.Text("kind", "null");
					return result.Json;
				}

				var external = ExternalKey(value);
				if (external != null)
				{
					result = new Output(wire, level, 2);
					result.Text("kind", "external");
					result.Text("key", external);
					return result.Json;
				}

				var runtimeType = value.GetType();
				if (value is string text)
				{
					budget.String(text);
					result = new Output(wire, level, 2);
					result.Text("kind", "string");
					result.Text("value", text);
					return result.Json;
				}

				if (SnapshotScalar.IsScalar(runtimeType))
				{
					result = new Output(wire, level, 3);
					result.Text("kind", "scalar");
					result.Text("type", SnapshotScalar.Id(runtimeType));
					result.Text("value", SnapshotScalar.Encode(value));
					return result.Json;
				}

				if (!registry.ByType.TryGetValue(runtimeType, out var type))
					throw new InvalidDataException("Unregistered snapshot type: " + runtimeType.FullName);

				if (type.Kind == SnapshotTypeKind.Struct && declaredType != null && declaredType.IsValueType)
				{
					result = Typed(type, wire, level);
					result.Text("kind", "struct");
					Fields(result, value, type, depth);
					return result.Json;
				}

				if (type.Kind == SnapshotTypeKind.Enum)
				{
					result = Typed(type, wire, level);
					result.Text("kind", "enum");
					Child(result, Convert.ChangeType(value, Enum.GetUnderlyingType(runtimeType), CultureInfo.InvariantCulture), depth + 1);
					return result.Json;
				}

				if (!ids.TryGetValue(value, out var id))
				{
					if (pending.Count >= limits.MaxObjects)
						throw new InvalidDataException("Snapshot object limit exceeded.");
					id = pending.Count + 1;
					ids.Add(value, id);
					pending.Add((value, type, depth));
				}

				result = new Output(wire, level, 2);
				result.Text("kind", "reference");
				result.Integer("id", id);
				return result.Json;
			}

			void Fields(Output parent, object value, SnapshotType type, int depth)
			{
				var fields = parent.Json != null ? new JsonArray() : null;
				parent.Wire?.Property("fields");
				parent.Wire?.Container(type.Fields.Length, parent.Level + 1, false);
				foreach (var field in type.Fields)
				{
					budget.String(field.Name);
					var fieldValue = field.ReadValue(value);
					SnapshotGraphReader.CheckAssignable(field.Field.FieldType, fieldValue?.GetType());
					try
					{
						var entry = new Output(parent.Wire, parent.Level + 2, 2);
						entry.Text("name", field.Name);
						Child(entry, fieldValue, depth + 1, field.Field.FieldType);
						fields?.Add(entry.Json);
					}
					catch (InvalidDataException error)
					{
						throw new InvalidDataException("Snapshot field " + field.Field.DeclaringType.FullName + "." + field.Field.Name + ": " + error.Message, error);
					}
				}

				if (parent.Json != null)
					parent.Json["fields"] = fields;
			}

			void CaptureArray(JsonObject record, Array array, int depth)
			{
				if (array.Rank > limits.MaxArrayRank || array.LongLength > limits.MaxCollectionItems)
					throw new InvalidDataException("Snapshot array limit exceeded.");
				var lengths = new JsonArray();
				var lower = new JsonArray();
				for (var dimension = 0; dimension < array.Rank; dimension++)
				{
					if (array.GetLength(dimension) > limits.MaxCollectionItems)
						throw new InvalidDataException("Snapshot array dimension limit exceeded.");
					lengths.Add(array.GetLength(dimension));
					lower.Add(array.GetLowerBound(dimension));
				}
				record["lengths"] = lengths;
				record["lowerBounds"] = lower;
				var shape = array.Length > 0 ? packedArrays.TryShape(array.GetType().GetElementType()) : null;
				if (shape != null)
				{
					var packed = packedArrays.Capture(array, shape, budget, depth + 1, resolver);
					if (packed != null)
					{
						packedArrays.CountArrayItems(budget, array.Length, shape);
						record["packed"] = packed;
						return;
					}
				}
				budget.Items(array.Length);
				var items = new JsonArray();
				foreach (var item in array)
					items.Add(Value(item, depth + 1, array.GetType().GetElementType()));
				CaptureArrayItems(record, items);
			}

			static void CaptureArrayItems(JsonObject record, JsonArray items)
			{
				if (items.Count < 32)
				{
					record["items"] = items;
					return;
				}

				// Compare encoded values so distinct object identities and external bindings
				// survive even when their runtime Equals implementations consider them equal.
				var runs = new List<(JsonNode Value, int Count)>();
				foreach (var value in items)
				{
					if (runs.Count != 0 && SameValue(runs[runs.Count - 1].Value, value))
					{
						var previous = runs[runs.Count - 1];
						runs[runs.Count - 1] = (previous.Value, previous.Count + 1);
					}
					else
						runs.Add((value, 1));
				}

				if (runs.Count * 2 > items.Count)
				{
					record["items"] = items;
					return;
				}

				items.Clear();
				var encoded = new JsonArray();
				foreach (var run in runs)
					encoded.Add(new JsonArray(JsonValue.Create(run.Count), run.Value));
				record["runs"] = encoded;
			}

			static bool SameValue(JsonNode left, JsonNode right)
			{
				if (left is JsonObject leftObject && right is JsonObject rightObject)
				{
					if (leftObject.Count != rightObject.Count)
						return false;
					foreach (var property in leftObject)
						if (!rightObject.TryGetPropertyValue(property.Key, out var value) || !SameValue(property.Value, value))
							return false;
					return true;
				}
				if (left is JsonArray leftArray && right is JsonArray rightArray)
				{
					if (leftArray.Count != rightArray.Count)
						return false;
					for (var index = 0; index < leftArray.Count; index++)
						if (!SameValue(leftArray[index], rightArray[index]))
							return false;
					return true;
				}
				if (left is JsonValue leftValue && right is JsonValue rightValue)
				{
					if (leftValue.TryGetValue<string>(out var leftText) && rightValue.TryGetValue<string>(out var rightText))
						return leftText == rightText;
					return leftValue.ToJsonString() == rightValue.ToJsonString();
				}
				return left == null && right == null;
			}

			void CaptureCollection(JsonObject record, object value, SnapshotCollectionAdapter adapter, int depth)
			{
				var count = adapter.Count(value);
				budget.Items(count);
				var comparer = adapter.ReadComparer?.Invoke(value);
				budget.Value(depth + 1);
				if (comparer == null)
					record["comparer"] = new JsonObject { ["kind"] = "null" };
				else
				{
					var key = ExternalKey(comparer) ?? throw new InvalidDataException("Snapshot collection comparers require an external resource key.");
					record["comparer"] = new JsonObject { ["kind"] = "external", ["key"] = key };
				}

				var rows = new object[count][];
				var rowIndex = 0;
				foreach (var row in adapter.Enumerate(value))
				{
					if (rowIndex >= count || row == null || row.Length != adapter.ItemTypes.Length)
						throw new InvalidDataException("Snapshot collection enumeration does not match its registered shape.");
					for (var column = 0; column < row.Length; column++)
						SnapshotGraphReader.CheckAssignable(adapter.ItemTypes[column], row[column]?.GetType());
					rows[rowIndex++] = (object[])row.Clone();
				}

				if (rowIndex != count || adapter.Count(value) != count)
					throw new InvalidDataException("Snapshot collection changed during capture.");
				// Column layouts amortize their schema on larger collections. Each row keeps
				// its enumeration position, including dictionary order and duplicate list items.
				var shapes = count >= 32 ? adapter.ItemTypes.Select(type => packedArrays.TryShape(type)).ToArray() : null;
				if (shapes != null && shapes.Any(shape => shape != null))
					CaptureCollectionColumns(record, rows, adapter, shapes, depth);
				else
				{
					var items = new JsonArray();
					foreach (var row in rows)
					{
						var entry = new JsonArray();
						for (var column = 0; column < row.Length; column++)
							entry.Add(Value(row[column], depth + 1, adapter.ItemTypes[column]));
						items.Add(entry);
					}
					record["items"] = items;
				}
				if (adapter.Count(value) != count)
					throw new InvalidDataException("Snapshot collection changed during capture.");
				var state = adapter.ReadState?.Invoke(value);
				if (adapter.StateType != null)
					SnapshotGraphReader.CheckAssignable(adapter.StateType, state?.GetType());
				record["state"] = Value(state, depth + 1, adapter.StateType);
			}

			void CaptureCollectionColumns(JsonObject record, object[][] rows, SnapshotCollectionAdapter adapter,
				SnapshotPackedArrays.Shape[] shapes, int depth)
			{
				record["count"] = rows.Length;
				var columns = new JsonArray();
				for (var column = 0; column < shapes.Length; column++)
				{
					var values = rows.Select(row => row[column]);
					var packed = shapes[column] == null ? null :
						packedArrays.CaptureValues(values, rows.Length, shapes[column], budget, depth + 1, resolver);
					if (packed != null)
						columns.Add(new JsonObject { ["packed"] = packed });
					else
					{
						var items = new JsonArray();
						foreach (var item in values)
							items.Add(Value(item, depth + 1, adapter.ItemTypes[column]));
						columns.Add(new JsonObject { ["items"] = items });
					}
				}
				record["columns"] = columns;
			}

			void CaptureDelegate(JsonObject record, Delegate value, int depth)
			{
				var callbacks = value.GetInvocationList();
				if (callbacks.Length == 0 || callbacks.Length > limits.MaxInvocations)
					throw new InvalidDataException("Snapshot invocation limit exceeded.");
				budget.Items(callbacks.Length);
				var invocations = new JsonArray();
				foreach (var callback in callbacks)
				{
					if (!registry.CallbackIds.TryGetValue(callback.Method, out var id))
						throw new InvalidDataException("Unregistered snapshot callback: " + callback.Method.DeclaringType?.FullName + "." + callback.Method);
					budget.String(id);
					var bound = callback.Method.IsStatic ? callback.Method.GetParameters().Length == callback.GetType().GetMethod("Invoke").GetParameters().Length + 1 : callback.Target != null;
					invocations.Add(new JsonObject { ["callback"] = id, ["bound"] = bound, ["target"] = Value(callback.Target, depth + 1) });
				}
				record["invocations"] = invocations;
			}
		}
	}

	internal sealed class SnapshotReferenceComparer : IEqualityComparer<object>
	{
		public static readonly SnapshotReferenceComparer Instance = new SnapshotReferenceComparer();
		public new bool Equals(object left, object right) => ReferenceEquals(left, right);
		public int GetHashCode(object value) => RuntimeHelpers.GetHashCode(value);
	}
}
