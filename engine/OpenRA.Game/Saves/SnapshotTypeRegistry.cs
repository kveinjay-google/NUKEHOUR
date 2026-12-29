#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made available
 * to you under the terms of the GNU General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version. For more information, see COPYING.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;

namespace OpenRA.Saves
{
	public interface ISnapshotExternalReferences
	{
		bool TryGetKey(object value, out string key);
		object Resolve(string key);
	}

	public sealed class SnapshotField
	{
		public string Name { get; }
		public FieldInfo Field { get; }
		internal Func<object, object> ReadValue { get; }
		internal bool UsesProjection { get; }

		// A trusted schema may project a runtime field without mutating the captured object.
		// The projection is never serialized, and restoration always writes the registered field.
		public SnapshotField(string name, FieldInfo field, Func<object, object> readValue = null)
		{
			SnapshotTypeRegistry.CheckName(name, nameof(name));
			Name = name;
			Field = field ?? throw new ArgumentNullException(nameof(field));
			if (field.IsStatic || field.IsLiteral || field.FieldType.IsPointer || field.FieldType.IsByRef || field.FieldType.IsByRefLike)
				throw new ArgumentException("Snapshot fields must be ordinary instance fields.", nameof(field));
			UsesProjection = readValue != null;
			ReadValue = readValue ?? new Func<object, object>(field.GetValue);
		}
	}

	// Each delegate is supplied by trusted application code. Saved data never selects a CLR method.
	// Enumerate must return one row per entry, with exactly one value per ItemTypes element.
	public sealed class SnapshotCollectionAdapter
	{
		public Type CollectionType { get; }
		internal Type[] ItemTypes { get; }
		internal Func<object, int> Count { get; }
		internal Func<object, IEnumerable<object[]>> Enumerate { get; }
		internal Func<int, object, object> Create { get; }
		internal Action<object, object[]> Add { get; }
		internal Type ComparerType { get; }
		internal Func<object, object> ReadComparer { get; }
		internal bool PopulateAfterItems { get; }
		internal Func<object, object[], bool> Contains { get; }
		internal Type StateType { get; }
		internal Func<object, object> ReadState { get; }
		internal Action<object, object> RestoreState { get; }
		public bool PreservesContinuation { get; }

		public SnapshotCollectionAdapter(Type collectionType, Type[] itemTypes, Func<object, int> count,
			Func<object, IEnumerable<object[]>> enumerate, Func<int, object, object> create, Action<object, object[]> add,
			Type comparerType = null, Func<object, object> readComparer = null,
			bool populateAfterItems = false, Func<object, object[], bool> contains = null,
			Type stateType = null, Func<object, object> readState = null, Action<object, object> restoreState = null, bool preservesContinuation = false)
		{
			if (collectionType == null || !collectionType.IsClass || collectionType.IsAbstract || collectionType.ContainsGenericParameters)
				throw new ArgumentException("A concrete collection type is required.", nameof(collectionType));
			if (itemTypes == null || itemTypes.Length == 0 || itemTypes.Any(t => t == null || t.ContainsGenericParameters || t.IsPointer || t.IsByRef || t.IsByRefLike))
				throw new ArgumentException("Concrete collection item types are required.", nameof(itemTypes));
			if ((comparerType == null) != (readComparer == null))
				throw new ArgumentException("Comparer type and reader must be supplied together.");
			if (populateAfterItems && contains == null)
				throw new ArgumentException("Hash and sorted collections require a final membership check.", nameof(contains));

			if ((stateType == null) != (readState == null) || (stateType == null) != (restoreState == null))
				throw new ArgumentException("Collection state type, reader and restorer must be supplied together.");

			CollectionType = collectionType;
			ItemTypes = (Type[])itemTypes.Clone();
			Count = count ?? throw new ArgumentNullException(nameof(count));
			Enumerate = enumerate ?? throw new ArgumentNullException(nameof(enumerate));
			Create = create ?? throw new ArgumentNullException(nameof(create));
			Add = add ?? throw new ArgumentNullException(nameof(add));
			ComparerType = comparerType;
			ReadComparer = readComparer;
			PopulateAfterItems = populateAfterItems;
			Contains = contains;
			StateType = stateType;
			ReadState = readState;
			RestoreState = restoreState;
			PreservesContinuation = preservesContinuation;
		}
	}

	public sealed class SnapshotLimits
	{
		// Bounded capacity for the 4,096-unit stress fixture and continued long games.
		// Keep graph, envelope and reader ceilings aligned; never accept unbounded input.
		public int MaxBytes { get; init; } = 256 * 1024 * 1024;
		public int MaxObjects { get; init; } = 3000000;
		public int MaxRoots { get; init; } = 128;
		public int MaxFields { get; init; } = 512;
		public int MaxDepth { get; init; } = 128;
		public int MaxJsonDepth { get; init; } = 256;
		public int MaxJsonTokens { get; init; } = 192000000;
		public int MaxValues { get; init; } = 32000000;
		public int MaxCollectionItems { get; init; } = 1000000;
		public int MaxTotalItems { get; init; } = 16000000;
		public int MaxStringBytes { get; init; } = 1024 * 1024;
		public int MaxTotalStringBytes { get; init; } = 32 * 1024 * 1024;
		public int MaxArrayRank { get; init; } = 8;
		public int MaxInvocations { get; init; } = 65536;
		public int MaxMigrations { get; init; } = 3000000;

		internal void Validate()
		{
			if (MaxBytes <= 0 || MaxObjects <= 0 || MaxRoots <= 0 || MaxFields <= 0 || MaxDepth <= 0 || MaxDepth > 256 ||
				MaxJsonDepth <= 0 || MaxJsonDepth > 1024 || MaxJsonTokens <= 0 || MaxValues <= 0 || MaxCollectionItems <= 0 ||
				MaxTotalItems <= 0 || MaxStringBytes <= 0 || MaxTotalStringBytes <= 0 || MaxArrayRank <= 0 || MaxArrayRank > 32 ||
				MaxInvocations <= 0 || MaxMigrations <= 0 || MaxBytes > 256 * 1024 * 1024 || MaxObjects > 3000000 ||
				MaxRoots > 4096 || MaxFields > 4096 || MaxJsonTokens > 192000000 || MaxValues > 32000000 ||
				MaxCollectionItems > 4000000 || MaxTotalItems > 16000000 || MaxStringBytes > 16 * 1024 * 1024 ||
				MaxTotalStringBytes > 128 * 1024 * 1024 || MaxInvocations > 65536 || MaxMigrations > 3000000)
				throw new ArgumentOutOfRangeException(nameof(SnapshotLimits), "Snapshot limits must be positive and remain within the codec allocation ceilings.");
		}
	}

	internal enum SnapshotTypeKind { Object, Struct, Enum, Array, Collection, Delegate }

	internal sealed class SnapshotType
	{
		public Type RuntimeType;
		public string Id;
		public int Version;
		public SnapshotTypeKind Kind;
		public SnapshotField[] Fields = Array.Empty<SnapshotField>();
		public Func<int[], int[], Array> CreateArray;
		public SnapshotCollectionAdapter Collection;
	}


	// Delegate.Method may describe an unboxing stub whose MethodInfo is not Equals() to
	// the registry's reflected method. Match the same closed compiled method internally.
	// These metadata identities never enter the snapshot format.
	internal sealed class SnapshotMethodComparer : IEqualityComparer<MethodInfo>
	{
		public static readonly SnapshotMethodComparer Instance = new SnapshotMethodComparer();
		public bool Equals(MethodInfo left, MethodInfo right) => ReferenceEquals(left, right) ||
			(left != null && right != null && left.Module == right.Module && left.MetadataToken == right.MetadataToken &&
				left.DeclaringType == right.DeclaringType && left.GetGenericArguments().SequenceEqual(right.GetGenericArguments()));
		public int GetHashCode(MethodInfo method) => HashCode.Combine(method.Module, method.MetadataToken, method.DeclaringType);
	}

	public sealed class SnapshotTypeRegistry
	{
		internal readonly Dictionary<Type, SnapshotType> ByType = new Dictionary<Type, SnapshotType>();
		internal readonly Dictionary<string, SnapshotType> ById = new Dictionary<string, SnapshotType>(StringComparer.Ordinal);
		internal readonly Dictionary<string, MethodInfo> Callbacks = new Dictionary<string, MethodInfo>(StringComparer.Ordinal);
		internal readonly Dictionary<MethodInfo, string> CallbackIds = new Dictionary<MethodInfo, string>(SnapshotMethodComparer.Instance);
		internal readonly Dictionary<(string, int), Action<JsonObject>> Migrations = new Dictionary<(string, int), Action<JsonObject>>();

		internal static void CheckName(string name, string parameter)
		{
			if (string.IsNullOrWhiteSpace(name) || name.Length > 512 || name.Any(char.IsControl))
				throw new ArgumentException("A stable nonempty name of at most 512 characters is required.", parameter);
		}

		void Register(SnapshotType descriptor)
		{
			CheckName(descriptor.Id, nameof(descriptor.Id));
			var type = descriptor.RuntimeType;
			if (type == null || type.ContainsGenericParameters || type.IsPointer || type.IsByRef || type.IsByRefLike ||
				type == typeof(void) || SnapshotScalar.IsScalar(type) || Nullable.GetUnderlyingType(type) != null)
				throw new ArgumentException("A concrete nonscalar snapshot type is required.");
			if (descriptor.Version <= 0)
				throw new ArgumentOutOfRangeException(nameof(descriptor.Version));
			if (ByType.ContainsKey(type) || ById.ContainsKey(descriptor.Id))
				throw new ArgumentException("Snapshot runtime types and durable IDs must be unique.");
			ByType.Add(type, descriptor);
			ById.Add(descriptor.Id, descriptor);
		}

		void RegisterFields(Type type, string durableId, int schemaVersion, SnapshotTypeKind kind, SnapshotField[] fields)
		{
			if (type == null || (kind == SnapshotTypeKind.Struct ? !type.IsValueType || type.IsEnum : !type.IsClass || type.IsAbstract || type.IsArray || typeof(Delegate).IsAssignableFrom(type)))
				throw new ArgumentException("The registered type does not match the requested snapshot adapter.", nameof(type));
			if (fields == null || fields.Any(f => f == null || !f.Field.DeclaringType.IsAssignableFrom(type)) ||
				fields.Select(f => f.Name).Distinct(StringComparer.Ordinal).Count() != fields.Length || fields.Select(f => f.Field).Distinct().Count() != fields.Length)
				throw new ArgumentException("Fields must belong to the registered type and have unique names and identities.", nameof(fields));
			Register(new SnapshotType { RuntimeType = type, Id = durableId, Version = schemaVersion, Kind = kind, Fields = (SnapshotField[])fields.Clone() });
		}

		public void RegisterObject(Type type, string durableId, int schemaVersion, params SnapshotField[] fields) => RegisterFields(type, durableId, schemaVersion, SnapshotTypeKind.Object, fields);
		public void RegisterStruct(Type type, string durableId, int schemaVersion, params SnapshotField[] fields) => RegisterFields(type, durableId, schemaVersion, SnapshotTypeKind.Struct, fields);

		public void RegisterEnum(Type type, string durableId, int schemaVersion = 1)
		{
			if (type == null || !type.IsEnum)
				throw new ArgumentException("An enum type is required.", nameof(type));
			Register(new SnapshotType { RuntimeType = type, Id = durableId, Version = schemaVersion, Kind = SnapshotTypeKind.Enum });
		}

		public void RegisterDelegate(Type type, string durableId, int schemaVersion = 1)
		{
			if (type == null || !type.IsSubclassOf(typeof(MulticastDelegate)) || type.IsAbstract)
				throw new ArgumentException("A concrete delegate type is required.", nameof(type));
			Register(new SnapshotType { RuntimeType = type, Id = durableId, Version = schemaVersion, Kind = SnapshotTypeKind.Delegate });
		}

		public void RegisterCallback(string stableId, MethodInfo method)
		{
			CheckName(stableId, nameof(stableId));
			if (method == null || method.ContainsGenericParameters || method.DeclaringType == null || method.DeclaringType.ContainsGenericParameters)
				throw new ArgumentException("A compiled, closed method is required.", nameof(method));
			if (Callbacks.ContainsKey(stableId) || CallbackIds.ContainsKey(method))
				throw new ArgumentException("Callback IDs and methods must be unique.");
			Callbacks.Add(stableId, method);
			CallbackIds.Add(method, stableId);
		}

		public void RegisterArray(Type type, string durableId, int schemaVersion, Func<int[], int[], Array> create)
		{
			if (type == null || !type.IsArray)
				throw new ArgumentException("An array type is required.", nameof(type));
			Register(new SnapshotType { RuntimeType = type, Id = durableId, Version = schemaVersion, Kind = SnapshotTypeKind.Array,
				CreateArray = create ?? throw new ArgumentNullException(nameof(create)) });
		}

		public void RegisterArray<T>(string durableId, int schemaVersion = 1) => RegisterArray(typeof(T[]), durableId, schemaVersion, (lengths, lowerBounds) => new T[lengths[0]]);

		public void RegisterCollection(string durableId, int schemaVersion, SnapshotCollectionAdapter adapter)
		{
			if (adapter == null)
				throw new ArgumentNullException(nameof(adapter));
			Register(new SnapshotType { RuntimeType = adapter.CollectionType, Id = durableId, Version = schemaVersion, Kind = SnapshotTypeKind.Collection, Collection = adapter });
		}

		public void RegisterList<T>(string durableId, int schemaVersion = 1) => RegisterCollection(durableId, schemaVersion,
			new SnapshotCollectionAdapter(typeof(List<T>), new[] { typeof(T) }, value => ((List<T>)value).Count,
				value => ((List<T>)value).Select(item => new object[] { item }), (count, comparer) => new List<T>(count), (value, row) => ((List<T>)value).Add((T)row[0])));

		public void RegisterQueue<T>(string durableId, int schemaVersion = 1) => RegisterCollection(durableId, schemaVersion,
			new SnapshotCollectionAdapter(typeof(Queue<T>), new[] { typeof(T) }, value => ((Queue<T>)value).Count,
				value => ((Queue<T>)value).Select(item => new object[] { item }), (count, comparer) => new Queue<T>(count), (value, row) => ((Queue<T>)value).Enqueue((T)row[0])));

		// Dictionary and HashSet convenience adapters preserve logical contents. A simulation registry
		// must use a reviewed state adapter when free-slot reuse affects future enumeration order.
		public void RegisterDictionary<TKey, TValue>(string durableId, int schemaVersion = 1) => RegisterCollection(durableId, schemaVersion,
			new SnapshotCollectionAdapter(typeof(Dictionary<TKey, TValue>), new[] { typeof(TKey), typeof(TValue) }, value => ((Dictionary<TKey, TValue>)value).Count,
				value => ((Dictionary<TKey, TValue>)value).Select(item => new object[] { item.Key, item.Value }),
				(count, comparer) => new Dictionary<TKey, TValue>(count, (IEqualityComparer<TKey>)comparer), (value, row) => ((Dictionary<TKey, TValue>)value).Add((TKey)row[0], (TValue)row[1]),
				typeof(IEqualityComparer<TKey>), value => DefaultComparer(((Dictionary<TKey, TValue>)value).Comparer, EqualityComparer<TKey>.Default), true,
				(value, row) => ((Dictionary<TKey, TValue>)value).ContainsKey((TKey)row[0])));

		public void RegisterWeakTable<TKey, TValue>(string durableId, int schemaVersion = 1)
			where TKey : class where TValue : class => RegisterCollection(durableId, schemaVersion,
			new SnapshotCollectionAdapter(typeof(ConditionalWeakTable<TKey, TValue>), new[] { typeof(TKey), typeof(TValue) },
				value => ((IEnumerable<KeyValuePair<TKey, TValue>>)value).Count(),
				value => ((IEnumerable<KeyValuePair<TKey, TValue>>)value).Select(item => new object[] { item.Key, item.Value }),
				(count, comparer) => new ConditionalWeakTable<TKey, TValue>(),
				(value, row) => ((ConditionalWeakTable<TKey, TValue>)value).Add((TKey)row[0], (TValue)row[1]),
				populateAfterItems: true,
				contains: (value, row) => ((ConditionalWeakTable<TKey, TValue>)value).TryGetValue((TKey)row[0], out var item) && ReferenceEquals(item, row[1]),
				preservesContinuation: true));

		public void RegisterHashSet<T>(string durableId, int schemaVersion = 1) => RegisterCollection(durableId, schemaVersion,
			new SnapshotCollectionAdapter(typeof(HashSet<T>), new[] { typeof(T) }, value => ((HashSet<T>)value).Count,
				value => ((HashSet<T>)value).Select(item => new object[] { item }), (count, comparer) => new HashSet<T>(count, (IEqualityComparer<T>)comparer),
				(value, row) => RequireAdded(((HashSet<T>)value).Add((T)row[0])), typeof(IEqualityComparer<T>),
				value => DefaultComparer(((HashSet<T>)value).Comparer, EqualityComparer<T>.Default), true, (value, row) => ((HashSet<T>)value).Contains((T)row[0])));

		public void RegisterSortedDictionary<TKey, TValue>(string durableId, int schemaVersion = 1) => RegisterCollection(durableId, schemaVersion,
			new SnapshotCollectionAdapter(typeof(SortedDictionary<TKey, TValue>), new[] { typeof(TKey), typeof(TValue) }, value => ((SortedDictionary<TKey, TValue>)value).Count,
				value => ((SortedDictionary<TKey, TValue>)value).Select(item => new object[] { item.Key, item.Value }),
				(count, comparer) => new SortedDictionary<TKey, TValue>((IComparer<TKey>)comparer), (value, row) => ((SortedDictionary<TKey, TValue>)value).Add((TKey)row[0], (TValue)row[1]),
				typeof(IComparer<TKey>), value => DefaultComparer(((SortedDictionary<TKey, TValue>)value).Comparer, Comparer<TKey>.Default), true,
				(value, row) => ((SortedDictionary<TKey, TValue>)value).ContainsKey((TKey)row[0])));

		public void RegisterSortedSet<T>(string durableId, int schemaVersion = 1) => RegisterCollection(durableId, schemaVersion,
			new SnapshotCollectionAdapter(typeof(SortedSet<T>), new[] { typeof(T) }, value => ((SortedSet<T>)value).Count,
				value => ((SortedSet<T>)value).Select(item => new object[] { item }), (count, comparer) => new SortedSet<T>((IComparer<T>)comparer),
				(value, row) => RequireAdded(((SortedSet<T>)value).Add((T)row[0])), typeof(IComparer<T>),
				value => DefaultComparer(((SortedSet<T>)value).Comparer, Comparer<T>.Default), true, (value, row) => ((SortedSet<T>)value).Contains((T)row[0])));

		static object DefaultComparer(object value, object defaultValue) => ReferenceEquals(value, defaultValue) ? null : value;
		static void RequireAdded(bool added)
		{
			if (!added)
				throw new System.IO.InvalidDataException("Duplicate snapshot collection item.");
		}

		public void AddMigration(string typeId, int fromVersion, Action<JsonObject> migration)
		{
			if (!ById.TryGetValue(typeId, out var descriptor) || fromVersion <= 0 || fromVersion >= descriptor.Version)
				throw new ArgumentException("Migrations must target a registered type's earlier positive schema version.");
			Migrations.Add((typeId, fromVersion), migration ?? throw new ArgumentNullException(nameof(migration)));
		}

		internal SnapshotTypeRegistry Copy()
		{
			var copy = new SnapshotTypeRegistry();
			foreach (var descriptor in ById.Values)
				copy.Register(descriptor);
			foreach (var callback in Callbacks)
				copy.RegisterCallback(callback.Key, callback.Value);
			foreach (var migration in Migrations)
				copy.Migrations.Add(migration.Key, migration.Value);
			return copy;
		}
	}
}
