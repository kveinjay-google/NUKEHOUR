using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using OpenRA.Saves;

namespace OpenRA.Mods.Common.Saves
{
	// The full slot map participates in the codec's array/allocation budget. Positive
	// values identify rows, negative values encode the free chain, and zero is unused.
	public sealed class SnapshotHashTableState
	{
		public int[] Slots;
		public int UsedCount;
		public int FreeHead;
		public int Version;
	}

	public static class SnapshotCollectionContinuation
	{
		public static void RegisterState(SnapshotTypeRegistry registry)
		{
			registry.RegisterObject(typeof(SnapshotHashTableState), "collections.hash-table-state", 1,
				typeof(SnapshotHashTableState).GetFields().Select(field => new SnapshotField(field.Name, field)).ToArray());
		}

		public static SnapshotCollectionAdapter Dictionary<TKey, TValue>() => Dictionary(typeof(Dictionary<TKey, TValue>));

		// The schema selects concrete types already used by the application. Keep the
		// adapter itself non-generic so iOS never needs to JIT a reflected adapter
		// instantiation for an inaccessible nested value type.
		[DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(Dictionary<,>))]
		[DynamicDependency(DynamicallyAccessedMemberTypes.All, "System.Collections.Generic.Dictionary`2+Entry", "System.Private.CoreLib")]
		public static SnapshotCollectionAdapter Dictionary(Type collection)
		{
			RequireDefinition(collection, typeof(Dictionary<,>));
			var comparer = collection.GetProperty("Comparer");
			var constructor = collection.GetConstructor(new[] { typeof(int), comparer.PropertyType });
			var defaultComparer = comparer.GetValue(constructor.Invoke(new object[] { 0, null }));
			var storage = new Storage(collection, "hashCode", "next");
			return new SnapshotCollectionAdapter(collection, collection.GetGenericArguments(),
				value => ((IDictionary)value).Count, DictionaryRows,
				(count, selectedComparer) => constructor.Invoke(new[] { (object)count, selectedComparer }),
				(value, row) => ((IDictionary)value).Add(row[0], row[1]),
				comparer.PropertyType, value => Comparer(comparer.GetValue(value), defaultComparer),
				true, (value, row) => ((IDictionary)value).Contains(row[0]),
				typeof(SnapshotHashTableState), storage.Capture, storage.Restore, true);
		}

		public static SnapshotCollectionAdapter HashSet<T>() => HashSet(typeof(HashSet<T>));

		[DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(HashSet<>))]
		[DynamicDependency(DynamicallyAccessedMemberTypes.All, "System.Collections.Generic.HashSet`1+Entry", "System.Private.CoreLib")]
		public static SnapshotCollectionAdapter HashSet(Type collection)
		{
			RequireDefinition(collection, typeof(HashSet<>));
			var element = collection.GetGenericArguments()[0];
			var comparer = collection.GetProperty("Comparer");
			var constructor = collection.GetConstructor(new[] { typeof(int), comparer.PropertyType });
			var defaultComparer = comparer.GetValue(constructor.Invoke(new object[] { 0, null }));
			var countProperty = collection.GetProperty("Count");
			var add = collection.GetMethod("Add", new[] { element });
			var contains = collection.GetMethod("Contains", new[] { element });
			var storage = new Storage(collection, "HashCode", "Next");
			return new SnapshotCollectionAdapter(collection, new[] { element },
				value => (int)countProperty.GetValue(value),
				value => ((IEnumerable)value).Cast<object>().Select(item => new[] { item }),
				(count, selectedComparer) => constructor.Invoke(new[] { (object)count, selectedComparer }),
				(value, row) =>
				{
					if (!(bool)add.Invoke(value, row))
						throw new InvalidDataException("Duplicate snapshot set item.");
				}, comparer.PropertyType, value => Comparer(comparer.GetValue(value), defaultComparer),
				true, (value, row) => (bool)contains.Invoke(value, row),
				typeof(SnapshotHashTableState), storage.Capture, storage.Restore, true);
		}

		[DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(ConditionalWeakTable<,>))]
		public static SnapshotCollectionAdapter WeakTable(Type collection)
		{
			RequireDefinition(collection, typeof(ConditionalWeakTable<,>));
			var arguments = collection.GetGenericArguments();
			var constructor = collection.GetConstructor(Type.EmptyTypes);
			var add = collection.GetMethod("Add", arguments);
			var lookup = collection.GetMethod("TryGetValue");
			var pair = typeof(KeyValuePair<,>).MakeGenericType(arguments);
			var key = pair.GetProperty("Key");
			var item = pair.GetProperty("Value");
			return new SnapshotCollectionAdapter(collection, arguments,
				value => ((IEnumerable)value).Cast<object>().Count(),
				value => ((IEnumerable)value).Cast<object>().Select(entry => new[] { key.GetValue(entry), item.GetValue(entry) }),
				(count, comparer) => constructor.Invoke(null),
				(value, row) => add.Invoke(value, row), populateAfterItems: true,
				contains: (value, row) =>
				{
					var lookupArguments = new[] { row[0], null };
					return (bool)lookup.Invoke(value, lookupArguments) && ReferenceEquals(lookupArguments[1], row[1]);
				}, preservesContinuation: true);
		}

		static void RequireDefinition(Type type, Type definition)
		{
			if (!type.IsGenericType || type.ContainsGenericParameters || type.GetGenericTypeDefinition() != definition)
				throw new ArgumentException("Snapshot collection type does not match its trusted adapter.", nameof(type));
		}

		static IEnumerable<object[]> DictionaryRows(object value)
		{
			var enumerator = ((IDictionary)value).GetEnumerator();
			try
			{
				while (enumerator.MoveNext())
					yield return new[] { enumerator.Key, enumerator.Value };
			}
			finally
			{
				(enumerator as IDisposable)?.Dispose();
			}
		}

		static object Comparer(object value, object defaultValue) => ReferenceEquals(value, defaultValue) ? null : value;

		sealed class Storage
		{
			const BindingFlags InstanceFields = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
			readonly FieldInfo entries;
			readonly FieldInfo buckets;
			readonly FieldInfo count;
			readonly FieldInfo freeCount;
			readonly FieldInfo freeList;
			readonly FieldInfo version;
			readonly FieldInfo hash;
			readonly FieldInfo next;
			readonly MethodInfo ensureCapacity;
			readonly PropertyInfo publicCount;

			// This private descriptor is read only. Share neither the collections nor
			// their backing storage. A preallocated or previously used table needs
			// its own continuation even if it currently has no live entries.
			readonly SnapshotHashTableState pristine = new SnapshotHashTableState { Slots = new int[0], FreeHead = -1 };

			public Storage(Type collection, string hashName, string nextName)
			{
				entries = Field(collection, "_entries");
				buckets = Field(collection, "_buckets", typeof(int[]));
				count = Field(collection, "_count", typeof(int));
				freeCount = Field(collection, "_freeCount", typeof(int));
				freeList = Field(collection, "_freeList", typeof(int));
				version = Field(collection, "_version", typeof(int));
				var entryType = entries.FieldType.GetElementType();
				if (entryType == null || !entryType.IsValueType)
					throw new NotSupportedException("Unsupported snapshot hash table storage.");
				hash = Field(entryType, hashName);
				next = Field(entryType, nextName, typeof(int));
				if (hash.FieldType != typeof(uint) && hash.FieldType != typeof(int))
					throw new NotSupportedException("Unsupported snapshot hash code representation.");
				ensureCapacity = collection.GetMethod("EnsureCapacity", new[] { typeof(int) })
					?? throw new NotSupportedException("Snapshot hash table capacity API is unavailable.");
				publicCount = collection.GetProperty("Count");
			}

			static FieldInfo Field(Type type, string name, Type expected = null)
			{
				var result = type.GetField(name, InstanceFields);
				if (result == null || expected != null && result.FieldType != expected)
					throw new NotSupportedException("Unsupported snapshot collection field " + type.FullName + "." + name + ".");
				return result;
			}

			public object Capture(object collection)
			{
				var source = (Array)entries.GetValue(collection);
				var used = (int)count.GetValue(collection);
				var free = (int)freeCount.GetValue(collection);
				var revision = (int)version.GetValue(collection);
				if (source == null && used == 0 && free == 0 && revision == 0 && (int)publicCount.GetValue(collection) == 0)
					return pristine;

				var state = new SnapshotHashTableState
				{
					Slots = new int[source?.Length ?? 0],
					UsedCount = used,
					FreeHead = free == 0 ? -1 : (int)freeList.GetValue(collection),
					Version = revision
				};
				var row = 0;
				for (var index = 0; index < state.UsedCount; index++)
				{
					var entryNext = (int)next.GetValue(source.GetValue(index));
					state.Slots[index] = entryNext >= -1 ? ++row : entryNext + 1;
				}
				Validate(state, (int)publicCount.GetValue(collection));
				return state;
			}

			public void Restore(object collection, object value)
			{
				var state = (SnapshotHashTableState)value;
				var logicalCount = (int)publicCount.GetValue(collection);
				Validate(state, logicalCount);
				var capacity = (int)ensureCapacity.Invoke(collection, new object[] { state.Slots.Length });
				if (capacity != state.Slots.Length)
					throw new NotSupportedException("Snapshot hash table capacity differs on this runtime.");
				var original = (Array)entries.GetValue(collection);
				var destination = Array.CreateInstance(entries.FieldType.GetElementType(), capacity);
				var targetBuckets = (int[])buckets.GetValue(collection);
				if (targetBuckets != null)
					Array.Clear(targetBuckets, 0, targetBuckets.Length);
				for (var index = 0; index < state.UsedCount; index++)
				{
					var row = state.Slots[index];
					if (row < 0)
					{
						var empty = destination.GetValue(index);
						next.SetValue(empty, row - 1);
						destination.SetValue(empty, index);
						continue;
					}
					var entry = original.GetValue(row - 1);
					var code = hash.FieldType == typeof(uint) ? (uint)hash.GetValue(entry) : unchecked((uint)(int)hash.GetValue(entry));
					var bucket = (int)(code % (uint)capacity);
					next.SetValue(entry, targetBuckets[bucket] - 1);
					destination.SetValue(entry, index);
					targetBuckets[bucket] = index + 1;
				}
				entries.SetValue(collection, capacity == 0 ? null : destination);
				count.SetValue(collection, state.UsedCount);
				freeCount.SetValue(collection, state.UsedCount - logicalCount);
				freeList.SetValue(collection, state.FreeHead);
				version.SetValue(collection, state.Version);
			}

			static void Validate(SnapshotHashTableState state, int logicalCount)
			{
				if (state?.Slots == null || state.UsedCount < 0 || state.UsedCount > state.Slots.Length || logicalCount < 0)
					throw new InvalidDataException("Invalid snapshot hash table bounds.");
				var rows = 0;
				var freeSlots = 0;
				for (var index = 0; index < state.Slots.Length; index++)
				{
					var slot = state.Slots[index];
					if (index >= state.UsedCount)
					{
						if (slot != 0)
							throw new InvalidDataException("Snapshot hash table contains entries outside its used range.");
					}
					else if (slot > 0)
					{
						if (slot != ++rows)
							throw new InvalidDataException("Snapshot hash table row order is invalid.");
					}
					else if (slot < 0)
						freeSlots++;
					else
						throw new InvalidDataException("Snapshot hash table has an unaccounted used slot.");
				}
				if (rows != logicalCount)
					throw new InvalidDataException("Snapshot hash table row count differs from its items.");
				var current = state.FreeHead;
				var seen = new HashSet<int>();
				while (current != -1)
				{
					if (current < 0 || current >= state.UsedCount || state.Slots[current] >= 0 || !seen.Add(current))
						throw new InvalidDataException("Invalid snapshot hash table free chain.");
					current = -2 - state.Slots[current];
				}
				if (seen.Count != freeSlots)
					throw new InvalidDataException("Incomplete snapshot hash table free chain.");
			}
		}
	}
}
