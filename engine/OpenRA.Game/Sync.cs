#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA
{
	[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
	public sealed class SyncAttribute : Attribute
	{
		// Optional static int Method(object trait) for this synced member on iOS.
		public string IosHashMethod { get; set; }

		// Only opt in for readers that cast to the declaring class and read this exact member.
		public bool AllowInheritedIosReader { get; set; }
	}

	// Marker interface
	public interface ISync { }

	public static class Sync
	{
		static readonly ConcurrentCache<Type, Func<object, int>> HashFunctions =
			new(GenerateHashFunc);

		internal static Func<object, int> GetHashFunction(ISync sync)
		{
			return HashFunctions[sync.GetType()];
		}

		internal static int Hash(ISync sync)
		{
			return GetHashFunction(sync)(sync);
		}

		static readonly Dictionary<Type, MethodInfo> CustomHashFunctions = new()
		{
			{ typeof(int2), ((Func<int2, int>)HashInt2).Method },
			{ typeof(CPos), ((Func<CPos, int>)HashCPos).Method },
			{ typeof(CVec), ((Func<CVec, int>)HashCVec).Method },
			{ typeof(WDist), ((Func<WDist, int>)HashUsingHashCode).Method },
			{ typeof(WPos), ((Func<WPos, int>)HashUsingHashCode).Method },
			{ typeof(WVec), ((Func<WVec, int>)HashUsingHashCode).Method },
			{ typeof(WAngle), ((Func<WAngle, int>)HashUsingHashCode).Method },
			{ typeof(WRot), ((Func<WRot, int>)HashUsingHashCode).Method },
			{ typeof(Actor), ((Func<Actor, int>)HashActor).Method },
			{ typeof(Player), ((Func<Player, int>)HashPlayer).Method },
			{ typeof(Target), ((Func<Target, int>)HashTarget).Method },
		};

		static void EmitSyncOpcodes(Type type, ILGenerator il)
		{
			if (CustomHashFunctions.TryGetValue(type, out var hashFunction))
				il.EmitCall(OpCodes.Call, hashFunction, null);
			else if (type == typeof(bool))
			{
				var falseValue = il.DefineLabel();
				var complete = il.DefineLabel();
				il.Emit(OpCodes.Brfalse, falseValue);
				il.Emit(OpCodes.Ldc_I4, 0xaaa);
				il.Emit(OpCodes.Br, complete);
				il.MarkLabel(falseValue);
				il.Emit(OpCodes.Ldc_I4, 0x555);
				il.MarkLabel(complete);
			}
			else if (type != typeof(int))
				throw new NotImplementedException($"SyncAttribute on member of unhashable type: {type.FullName}");

			il.Emit(OpCodes.Xor);
		}

		static Func<object, int> GenerateHashFunc(Type t)
		{
			// iOS forbids Reflection.Emit.
			if (OperatingSystem.IsIOS())
				return GenerateIosHashFunc(t);

			var d = new DynamicMethod($"hash_{t.Name}", typeof(int), new Type[] { typeof(object) }, t);
			var il = d.GetILGenerator();
			var this_ = il.DeclareLocal(t).LocalIndex;
			il.Emit(OpCodes.Ldarg_0);
			il.Emit(OpCodes.Castclass, t);
			il.Emit(OpCodes.Stloc, this_);
			il.Emit(OpCodes.Ldc_I4_0);

			const BindingFlags Binding = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
			foreach (var field in t.GetFields(Binding).Where(x => x.HasAttribute<SyncAttribute>()))
			{
				il.Emit(OpCodes.Ldloc, this_);
				il.Emit(OpCodes.Ldfld, field);

				EmitSyncOpcodes(field.FieldType, il);
			}

			foreach (var prop in t.GetProperties(Binding).Where(x => x.HasAttribute<SyncAttribute>()))
			{
				il.Emit(OpCodes.Ldloc, this_);
				il.EmitCall(OpCodes.Call, prop.GetGetMethod(true), null);

				EmitSyncOpcodes(prop.PropertyType, il);
			}

			il.Emit(OpCodes.Ret);
			return (Func<object, int>)d.CreateDelegate(typeof(Func<object, int>));
		}

		static (FieldInfo[] Fields, PropertyInfo[] Properties) SyncMembers(Type t)
		{
			const BindingFlags Binding = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
			return (t.GetFields(Binding).Where(x => x.HasAttribute<SyncAttribute>()).ToArray(),
				t.GetProperties(Binding).Where(x => x.HasAttribute<SyncAttribute>()).ToArray());
		}

		static Func<object, int> GenerateIosHashFunc(Type t)
		{
			// Dense maps can have thousands of trees. Bind once per concrete type so
			// their sync checks don't box values or invoke methods via reflection.
			var (fields, properties) = SyncMembers(t);
			try
			{
				if (fields.Length + properties.Length == 1)
				{
					var reader = TryBindIosReader(t, fields.Length == 1 ? fields[0] : properties[0]);
					if (reader != null)
						return reader;
				}
				else if (fields.Length == 0 && properties.Length == 2)
				{
					// Preserve both the order of the two reads and the original boolean XOR.
					var pausedFirst = properties[0].Name == nameof(IPausedTrait.IsTraitPaused);
					if (MapsToGetter(t, properties[pausedFirst ? 0 : 1], typeof(IPausedTrait), nameof(IPausedTrait.IsTraitPaused)) &&
						MapsToGetter(t, properties[pausedFirst ? 1 : 0], typeof(IDisabledTrait), nameof(IDisabledTrait.IsTraitDisabled)))
					{
						if (pausedFirst)
							return static value => HashBool(((IPausedTrait)value).IsTraitPaused) ^ HashBool(((IDisabledTrait)value).IsTraitDisabled);

						return static value => HashBool(((IDisabledTrait)value).IsTraitDisabled) ^ HashBool(((IPausedTrait)value).IsTraitPaused);
					}
				}

				if (fields.Length + properties.Length > 1)
				{
					var combined = TryCombineIosReaders(t, fields, properties);
					if (combined != null)
						return combined;
				}
			}
			catch (Exception e) when (e is ArgumentException or AmbiguousMatchException or MemberAccessException or
				NotImplementedException or NotSupportedException or InvalidOperationException or TypeLoadException)
			{
				// Optional metadata or delegate bindings may be unavailable on AOT runtimes.
			}

			return BindReflectionReader(fields, properties);
		}

		static bool MapsToGetter(Type t, PropertyInfo property, Type contract, string name)
		{
			// A subclass may reimplement an inherited interface without changing the synced property.
			if (property.Name != name || property.PropertyType != typeof(bool) || !contract.IsAssignableFrom(t) ||
				property.GetGetMethod(true) is not MethodInfo getter)
				return false;

			var map = t.GetInterfaceMap(contract);
			var expected = contract.GetProperty(name)?.GetMethod;
			return expected != null && map.InterfaceMethods.Length == 1 && map.InterfaceMethods[0] == expected &&
				map.TargetMethods.Length == 1 && map.TargetMethods[0] is MethodInfo target &&
				target.DeclaringType == getter.DeclaringType && target.Module == getter.Module &&
				getter.MetadataToken != 0 && target.MetadataToken == getter.MetadataToken;
		}

		static Func<object, int> TryBindIosReader(Type t, MemberInfo member)
		{
			if (member is PropertyInfo property && MapsToGetter(t, property, typeof(IDisabledTrait), nameof(IDisabledTrait.IsTraitDisabled)))
				return static value => HashBool(((IDisabledTrait)value).IsTraitDisabled);

			if (member is PropertyInfo paused && MapsToGetter(t, paused, typeof(IPausedTrait), nameof(IPausedTrait.IsTraitPaused)))
				return static value => HashBool(((IPausedTrait)value).IsTraitPaused);

			// Look up only members that SyncMembers actually returned. In particular, don't
			// import private fields from base classes or resolve a shadowing static reader.
			var attribute = member.GetCustomAttribute<SyncAttribute>(false);
			if (attribute?.IosHashMethod is not string name || member.DeclaringType is not Type owner)
				return null;

			if (owner != t && (!attribute.AllowInheritedIosReader || !t.IsSubclassOf(owner) ||
				(member is PropertyInfo inherited && inherited.GetGetMethod(true)?.IsVirtual != false)))
				return null;

			const BindingFlags MethodBinding = BindingFlags.Static | BindingFlags.NonPublic |
				BindingFlags.Public | BindingFlags.DeclaredOnly;
			var method = owner.GetMethod(name, MethodBinding, null, new[] { typeof(object) }, null);
			if (method == null || method.ReturnType != typeof(int) || method.ContainsGenericParameters)
				return null;

			return (Func<object, int>)Delegate.CreateDelegate(typeof(Func<object, int>), method, throwOnBindFailure: false);
		}

		// Bind once per concrete type, in the same field-then-property order as the
		// desktop and reflection paths. Never accept a partial set of readers.
		static Func<object, int> TryCombineIosReaders(Type t, FieldInfo[] fields, PropertyInfo[] properties)
		{
			var readers = new Func<object, int>[fields.Length + properties.Length];
			for (var i = 0; i < readers.Length; i++)
			{
				readers[i] = TryBindIosReader(t, i < fields.Length ? fields[i] : properties[i - fields.Length]);
				if (readers[i] == null)
					return null;
			}

			return value =>
			{
				var hash = 0;
				foreach (var read in readers)
					hash ^= read(value);

				return hash;
			};
		}

		static Func<object, int> GenerateReflectionHashFunc(Type t)
		{
			var (fields, properties) = SyncMembers(t);
			return BindReflectionReader(fields, properties);
		}

		static Func<object, int> BindReflectionReader(FieldInfo[] fields, PropertyInfo[] properties)
		{
			return value =>
			{
				var hash = 0;
				foreach (var field in fields)
					hash ^= HashSyncValue(field.FieldType, field.GetValue(value));

				foreach (var property in properties)
					hash ^= HashSyncValue(property.PropertyType, property.GetValue(value));

				return hash;
			};
		}

		public static int HashBool(bool value) => value ? 0xaaa : 0x555;

		static int HashSyncValue(Type type, object value)
		{
			if (CustomHashFunctions.TryGetValue(type, out var hashFunction))
				return (int)hashFunction.Invoke(null, new[] { value });

			if (type == typeof(bool))
				return HashBool((bool)value);

			if (type == typeof(int))
				return (int)value;

			throw new NotImplementedException($"SyncAttribute on member of unhashable type: {type.FullName}");
		}

		public static int HashInt2(int2 i2)
		{
			return ((i2.X * 5) ^ (i2.Y * 3)) / 4;
		}

		public static int HashCPos(CPos i2)
		{
			return i2.Bits;
		}

		public static int HashCVec(CVec i2)
		{
			return ((i2.X * 5) ^ (i2.Y * 3)) / 4;
		}

		public static int HashActor(Actor a)
		{
			if (a != null)
				return (int)(a.ActorID << 16);
			return 0;
		}

		public static int HashPlayer(Player p)
		{
			if (p != null)
				return (int)(p.PlayerActor.ActorID << 16) * 0x567;
			return 0;
		}

		public static int HashTarget(Target t)
		{
			switch (t.Type)
			{
				case TargetType.Actor:
					return (int)(t.Actor.ActorID << 16) * 0x567;

				case TargetType.FrozenActor:
					var actor = t.FrozenActor.Actor;
					if (actor == null)
						return 0;

					return (int)(actor.ActorID << 16) * 0x567;

				case TargetType.Terrain:
					return HashUsingHashCode(t.CenterPosition);

				case TargetType.Invalid:
				default:
					return 0;
			}
		}

		public static int HashUsingHashCode<T>(T t)
		{
			return t.GetHashCode();
		}

		public static void RunUnsynced(World world, Action fn)
		{
			RunUnsynced(Game.Settings.Debug.SyncCheckUnsyncedCode, world, () => { fn(); return true; });
		}

		public static void RunUnsynced(bool checkSyncHash, World world, Action fn)
		{
			RunUnsynced(checkSyncHash, world, () => { fn(); return true; });
		}

		static int unsyncCount = 0;

		public static T RunUnsynced<T>(World world, Func<T> fn)
		{
			return RunUnsynced(Game.Settings.Debug.SyncCheckUnsyncedCode, world, fn);
		}

		public static T RunUnsynced<T>(bool checkSyncHash, World world, Func<T> fn)
		{
			unsyncCount++;

			// Detect sync changes in top level entry point only. Do not recalculate sync hash during reentry.
			var sync = unsyncCount == 1 && checkSyncHash && world != null ? world.SyncHash() : 0;

			// Running this inside a try with a finally statement means unsyncCount is decremented as soon as fn completes
			try
			{
				return fn();
			}
			finally
			{
				unsyncCount--;

				// When the world is disposing all actors and effects have been removed
				// So do not check the hash for a disposing world since it definitively has changed
				if (unsyncCount == 0 && checkSyncHash && world != null && !world.Disposing && sync != world.SyncHash())
					throw new InvalidOperationException("RunUnsynced: sync-changing code may not run here");
			}
		}

		public static void AssertUnsynced(string message)
		{
			if (unsyncCount == 0)
				throw new InvalidOperationException(message);
		}
	}
}
