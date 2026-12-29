using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using OpenRA.Saves;

namespace OpenRA.Mods.Common.Saves
{
	public static class GameSaveSnapshotRegistry
	{
		const string ResourceName = "OpenRA.Mods.Common.Saves.snapshot-schema-v1.json";
		const BindingFlags InstanceFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

		// Only this application-owned embedded schema resolves CLR identities. Save
		// documents can select its durable IDs, but cannot supply binding metadata.
		public static SnapshotTypeRegistry Create()
		{
			using var stream = typeof(GameSaveSnapshotRegistry).Assembly.GetManifestResourceStream(ResourceName)
				?? throw new InvalidOperationException("The trusted snapshot schema is missing.");
			using var document = JsonDocument.Parse(stream);
			var root = document.RootElement;
			if (root.GetProperty("format").GetString() != "OpenRA.TrustedSnapshotSchema" || root.GetProperty("version").GetInt32() != 1)
				throw new InvalidDataException("Unsupported application snapshot schema.");
			var registry = new SnapshotTypeRegistry();
			SnapshotCollectionContinuation.RegisterState(registry);
			foreach (var record in root.GetProperty("types").EnumerateArray())
			{
				var type = ResolveTrustedType(record.GetProperty("runtimeType").GetString());
				var id = record.GetProperty("id").GetString();
				var version = record.GetProperty("schema").GetInt32();
				switch (record.GetProperty("kind").GetString())
				{
					case "enum": registry.RegisterEnum(type, id, version); break;
					case "delegate": registry.RegisterDelegate(type, id, version); break;
					case "array":
						registry.RegisterArray(type, id, version, (lengths, bounds) =>
							type == type.GetElementType().MakeArrayType() ? Array.CreateInstance(type.GetElementType(), lengths[0]) :
							Array.CreateInstance(type.GetElementType(), lengths, bounds));
						break;
					case "weak-table":
						registry.RegisterCollection(id, version, SnapshotCollectionContinuation.WeakTable(type));
						break;
					case "dictionary":
					case "hash-set":
						var adapter = record.GetProperty("kind").GetString() == "dictionary" ?
							SnapshotCollectionContinuation.Dictionary(type) : SnapshotCollectionContinuation.HashSet(type);
						registry.RegisterCollection(id, version, adapter);
						break;
					case "struct": registry.RegisterStruct(type, id, version, ReadFields(record)); break;
					case "object": registry.RegisterObject(type, id, version, ReadFields(record)); break;
					default: throw new InvalidDataException("Unknown trusted snapshot schema kind.");
				}
			}
			foreach (var record in root.GetProperty("callbacks").EnumerateArray())
			{
				var declaringType = ResolveTrustedType(record.GetProperty("declaringType").GetString());
				var arguments = record.GetProperty("genericArguments").EnumerateArray().Select(value => ResolveTrustedType(value.GetString())).ToArray();
				var parameterTypes = record.GetProperty("parameters").EnumerateArray().Select(value => ResolveTrustedType(value.GetString())).ToArray();
				var returnType = ResolveTrustedType(record.GetProperty("returnType").GetString());
				var methods = declaringType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
					.Where(method => method.Name == record.GetProperty("name").GetString() && method.IsStatic == record.GetProperty("isStatic").GetBoolean())
					.Where(method => method.GetGenericArguments().Length == arguments.Length)
					.Select(method => arguments.Length == 0 ? method : method.MakeGenericMethod(arguments))
					.Where(method => method.ReturnType == returnType && method.GetParameters().Select(parameter => parameter.ParameterType).SequenceEqual(parameterTypes)).ToArray();
				if (methods.Length != 1)
					throw new InvalidDataException("Trusted snapshot callback changed: " + declaringType.FullName + "." + record.GetProperty("name").GetString());
				registry.RegisterCallback(record.GetProperty("id").GetString(), methods[0]);
			}
			return registry;
		}

		static SnapshotField[] ReadFields(JsonElement record) => record.GetProperty("fields").EnumerateArray().Select(entry =>
		{
			var declaringType = ResolveTrustedType(entry.GetProperty("declaringType").GetString());
			var field = declaringType.GetField(entry.GetProperty("name").GetString(), InstanceFields);
			if (field == null || field.FieldType != ResolveTrustedType(entry.GetProperty("type").GetString()))
				throw new InvalidDataException("Trusted snapshot field changed: " + declaringType.FullName + "." + entry.GetProperty("name").GetString());
			Func<object, object> readValue = null;
			// ReadOnlyDictionary lazily builds these two views over m_dictionary.
			// Store the backing dictionary once and let Keys/Values rebuild on access.
			// Keep both field IDs on the wire so cold and enumerated scripts agree.
			if ((field.Name == "_keys" || field.Name == "_values") && declaringType.IsGenericType &&
				declaringType.GetGenericTypeDefinition() == typeof(System.Collections.ObjectModel.ReadOnlyDictionary<,>))
				readValue = _ => null;
			// Native playback handles expire with their original audio context.
			// Retain loop cue/timing state and let it advance from a completed sample.
			// This scaled UI sprite is a lazy presentation cache; the getter rebuilds
			// it from the retained image/sequence after restoration.
			if (declaringType.FullName == "OpenRA.Mods.RA2.Traits.DebugEliteProductionIconOverlay" && field.Name == "sprite")
				readValue = _ => null;
			// Keep each emitter's position and schedule, but never serialize the
			// audio backend or mutate the live set while taking a snapshot.
			if (declaringType == typeof(Traits.Sound.AmbientSound) && field.Name == "currentSounds" &&
				field.FieldType == typeof(System.Collections.Generic.HashSet<ISound>))
				readValue = _ => new System.Collections.Generic.HashSet<ISound>();
			if (field.FieldType == typeof(ISound))
				readValue = owner => field.GetValue(owner) == null ? null : GameSaveSnapshotBindings.CompletedSound;
			if (declaringType.FullName == "OpenRA.Mods.Common.FileFormats.IniFile" && field.Name == "sectionPattern")
				readValue = owner => GameSaveSnapshotBindings.IniSectionPattern;
			if (declaringType.FullName == "OpenRA.Mods.Common.Traits.TerrainLighting" && field.Name == "CellChanged")
				readValue = owner => FilterTerrainListeners((Delegate)field.GetValue(owner));
			if (declaringType.FullName == "OpenRA.Traits.Shroud" && field.Name == "OnShroudChanged" ||
				declaringType.FullName == "OpenRA.Mods.Common.Traits.MissionObjectives" && field.Name == "ObjectiveAdded" ||
				declaringType.IsGenericType && declaringType.GetGenericTypeDefinition() == typeof(CellLayer<>) && field.Name == "CellEntryChanged" ||
				declaringType.FullName == "OpenRA.Mods.Common.Traits.PlayerRadarTerrain" && field.Name == "CellTerrainColorChanged")
				readValue = owner => FilterWidgetListeners((Delegate)field.GetValue(owner));
			return new SnapshotField(entry.GetProperty("id").GetString(), field, readValue);
		}).ToArray();

		static Delegate FilterTerrainListeners(Delegate callbacks) => callbacks == null ? null : Delegate.Combine(callbacks.GetInvocationList()
			.Where(callback => callback.Target is not OpenRA.Graphics.TerrainSpriteLayer).ToArray());

		static Delegate FilterWidgetListeners(Delegate callbacks) => callbacks == null ? null : Delegate.Combine(callbacks.GetInvocationList()
			.Where(callback => callback.Target?.GetType().Namespace != "OpenRA.Widgets" &&
				callback.Target?.GetType().Namespace?.Contains(".Widgets") != true).ToArray());

		internal static Type ResolveTrustedType(string name) => Type.GetType(name,
			assemblyName => AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(assembly => assembly.GetName().Name == assemblyName.Name)
				?? Assembly.Load(assemblyName), null, true);
	}
}
