using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Activities;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Terrain;
using OpenRA.Mods.Common.Traits;
using OpenRA.Saves;
using OpenRA.Support;

namespace OpenRA.Mods.Common.Saves
{
	public sealed class GameSaveSnapshotBindings : ISnapshotExternalReferences
	{
		const BindingFlags Fields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
		// This parser is immutable and reconstructed from application code, never
		// from a pattern supplied by a save document.
		internal static readonly Regex IniSectionPattern = (Regex)typeof(IniFile).GetField("sectionPattern", Fields)
			.GetValue(new IniFile(Array.Empty<Stream>()));
		internal static readonly ISound CompletedSound = new FinishedSound();
		sealed class FinishedSound : ISound
		{
			public float Volume { get; set; }
			public float SeekPosition => 0;
			public bool Complete => true;
			public void SetPosition(WPos position) { }
		}
		readonly Dictionary<object, string> keys = new Dictionary<object, string>(ReferenceEqualityComparer.Instance);
		readonly Dictionary<string, object> values = new Dictionary<string, object>(StringComparer.Ordinal);
		readonly Dictionary<string, PaletteReference> palettes = new Dictionary<string, PaletteReference>(StringComparer.Ordinal);
		readonly HashSet<object> traversed = new HashSet<object>(ReferenceEqualityComparer.Instance);
		readonly Dictionary<Type, FieldInfo[]> fieldCache = new Dictionary<Type, FieldInfo[]>();
		readonly HashSet<object> mutableTraits;
		readonly DefaultTileCache terrainCache;
		ResourcePath resourcePath;

		// Preserve the exact UTF-8 path and lowercase resource identity used by
		// existing saves. Siblings reuse the parent prefix and encoding buffers.
		sealed class ResourcePath
		{
			public readonly StringBuilder Text = new StringBuilder(512);
			readonly char[] chars = new char[1024];
			readonly byte[] utf8 = new byte[Encoding.UTF8.GetMaxByteCount(1024)];

			public string Identity()
			{
				Span<byte> digest = stackalloc byte[32];
				if (Text.Length <= chars.Length)
				{
					Text.CopyTo(0, chars, 0, Text.Length);
					var count = Encoding.UTF8.GetBytes(chars, 0, Text.Length, utf8, 0);
					SHA256.HashData(utf8.AsSpan(0, count), digest);
				}
				else
					SHA256.HashData(Encoding.UTF8.GetBytes(Text.ToString()), digest);

				const string Hex = "0123456789abcdef";
				const string Prefix = "resource/";
				Span<char> key = stackalloc char[Prefix.Length + 64];
				Prefix.AsSpan().CopyTo(key);
				for (var i = 0; i < digest.Length; i++)
				{
					key[Prefix.Length + 2 * i] = Hex[digest[i] >> 4];
					key[Prefix.Length + 2 * i + 1] = Hex[digest[i] & 15];
				}

				return new string(key);
			}
		}

		public GameSaveSnapshotBindings(World world)
		{
			mutableTraits = new HashSet<object>(world.ActorsWithTrait<object>()
				.Select(pair => pair.Trait).Where(trait => trait is not OpenRA.Traits.TraitInfo), ReferenceEqualityComparer.Instance);
			Bind("parser/ini-section-v1", IniSectionPattern);
			Bind("host/world", world);
			Bind("host/map", world.Map);
			Bind("host/mod", Game.ModData);
			Bind("host/lobby", world.LobbyInfo);
			foreach (var client in world.LobbyInfo.Clients)
			{
				if (client.Slot != null)
					Bind("host/client/slot/" + Escape(client.Slot), client);
				else if (client.Bot == null && client.IsAdmin)
					Bind("host/client/spectator", client);
				else
					throw new InvalidDataException("Snapshot lobby has an unsupported observer identity.");
			}
			Bind("host/orders", typeof(World).GetField("OrderManager", Fields).GetValue(world));
			Bind("host/speed", world.GameSpeed);
			Bind("host/settings", typeof(World).GetField("gameSettings", Fields).GetValue(world));
			Bind("host/rules", world.Map.Rules);
			Bind("host/sequences", world.Map.Sequences);
			Bind("host/renderer", Game.Renderer);
			Bind("host/sound", Game.Sound);
			Bind("host/object-creator", Game.ModData.ObjectCreator);
			Bind("host/files", Game.ModData.DefaultFileSystem);
			Bind("comparer/ordinal", StringComparer.Ordinal);
			Bind("comparer/ordinal-ignore-case", StringComparer.OrdinalIgnoreCase);
			Bind("comparer/invariant", StringComparer.InvariantCulture);
			Bind("comparer/invariant-ignore-case", StringComparer.InvariantCultureIgnoreCase);
			foreach (var actor in world.Map.Rules.Actors.Values.OrderBy(info => info.Name, StringComparer.Ordinal))
			{
				Bind("actor-info/" + Escape(actor.Name), actor);
				var ordinals = new Dictionary<string, int>(StringComparer.Ordinal);
				foreach (var info in actor.TraitInfos<OpenRA.Traits.TraitInfo>())
				{
					var type = info.GetType();
					var identity = Escape(type.Assembly.GetName().Name + "/" + type.FullName) + "/" +
						(info.InstanceName == null ? "unnamed" : "named/" + Escape(info.InstanceName));
					ordinals.TryGetValue(identity, out var ordinal);
					ordinals[identity] = ordinal + 1;
					BindTree("actor-info/" + Escape(actor.Name) + "/trait/" + identity + "/" + ordinal, info);
				}
			}
			foreach (var weapon in world.Map.Rules.Weapons.OrderBy(pair => pair.Key, StringComparer.Ordinal))
				BindTree("weapon/" + Escape(weapon.Key), weapon.Value);
			BindTree("terrain", world.Map.Rules.TerrainInfo);
			BindTree("map-grid", world.Map.Grid);
			BindTree("map-players", world.Map.PlayerDefinitions);
			BindTree("map-actors", world.Map.ActorDefinitions);
			foreach (var image in world.Map.Sequences.Images.OrderBy(name => name, StringComparer.Ordinal))
				foreach (var sequence in world.Map.Sequences.Sequences(image).OrderBy(name => name, StringComparer.Ordinal))
					BindTree("sequence/" + Escape(image) + "/" + Escape(sequence), world.Map.Sequences.GetSequence(image, sequence));
			foreach (var font in Game.Renderer.Fonts.OrderBy(pair => pair.Key, StringComparer.Ordinal))
				Bind("font/" + Escape(font.Key), font.Value);
			var nativeTypes = new HashSet<string>(StringComparer.Ordinal)
			{
				"OpenRA.Mods.Cnc.Traits.ModelRenderer", "OpenRA.Mods.Cnc.Traits.VoxelCache",
				"OpenRA.Mods.Common.Traits.ProductionQueueFromSelection",
				typeof(GameSaveSnapshotProvider).FullName
			};
			var traitOrdinals = new Dictionary<Type, int>();
			foreach (var trait in world.WorldActor.TraitsImplementing<object>())
			{
				var type = trait.GetType();
				traitOrdinals.TryGetValue(type, out var ordinal);
				traitOrdinals[type] = ordinal + 1;
				if (nativeTypes.Contains(type.FullName))
				{
					var key = "host/trait/" + type.FullName + "/" + ordinal;
					Bind(key, trait);
					if (type.Name == "VoxelCache")
						BindTree(key + "/models", type.GetField("models", Fields).GetValue(trait));
				}
				if (trait is TerrainRenderer)
				{
					terrainCache = (DefaultTileCache)type.GetField("tileCache", Fields).GetValue(trait);
					Bind("host/tile-cache", terrainCache);
					Bind("tile/missing", terrainCache.MissingTile);
					BindTree("tile/templates", typeof(DefaultTileCache).GetField("templates", Fields).GetValue(terrainCache));
				}
			}

			// Only construction walks the resource trees. Do not retain the
			// placeholder world's mutable traits through graph restoration.
			resourcePath = null;
			traversed = null;
			mutableTraits = null;
			fieldCache = null;
		}

		// Only for the provider's private, single-operation catalogs. Public
		// CreateBindings callers can still capture and restore repeatedly.
		internal void ReleaseCaptureIndex()
		{
			keys.Clear();
			keys.TrimExcess();
		}

		internal void ReleaseRestoreIndex()
		{
			values.Clear();
			values.TrimExcess();
		}

		public MersenneTwister CaptureTerrainRandom() => terrainCache == null ? null :
			(MersenneTwister)typeof(DefaultTileCache).GetField("random", Fields).GetValue(terrainCache);

		public void RestoreTerrainRandom(MersenneTwister random)
		{
			if ((terrainCache == null) != (random == null))
				throw new InvalidDataException("Snapshot terrain cache identity differs.");
			if (terrainCache != null)
				typeof(DefaultTileCache).GetField("random", Fields).SetValue(terrainCache, random);
		}

		public bool TryGetKey(object value, out string key)
		{
			if (ReferenceEquals(value, CompletedSound))
			{
				key = "presentation/completed-sound-v1";
				return true;
			}
			if (ReferenceEquals(value, Comparer<WPos>.Default))
			{
				key = "comparer/wpos-default";
				return true;
			}
			if (value is PaletteReference palette)
			{
				key = "palette/" + Escape(palette.Name);
				return true;
			}
			return keys.TryGetValue(value, out key);
		}

		public object Resolve(string key)
		{
			if (key == "presentation/completed-sound-v1")
				return CompletedSound;
			if (key == "comparer/wpos-default")
				return Comparer<WPos>.Default;
			if (values.TryGetValue(key, out var value))
				return value;
			if (key.StartsWith("palette/", StringComparison.Ordinal))
			{
				var name = Uri.UnescapeDataString(key.Substring("palette/".Length));
				if (name.Length == 0 || name.Length > 256)
					throw new InvalidDataException("Invalid snapshot palette name.");
				if (!palettes.TryGetValue(name, out var palette))
					palettes.Add(name, palette = new PaletteReference(name, 0, null, null));
				return palette;
			}
			throw new InvalidDataException("Snapshot resource is unavailable: " + key);
		}

		public void CompletePresentation(WorldRenderer renderer)
		{
			var rendererPalettes = (Dictionary<string, PaletteReference>)typeof(WorldRenderer).GetField("palettes", Fields).GetValue(renderer);
			foreach (var pair in palettes)
			{
				var source = renderer.Palette(pair.Key);
				foreach (var name in new[] { "hardwarePalette", "<Palette>k__BackingField", "<TextureIndex>k__BackingField" })
				{
					var field = typeof(PaletteReference).GetField(name, Fields);
					field.SetValue(pair.Value, field.GetValue(source));
				}

				// Restored and newly created renderables must share the renderer's canonical
				// reference so future palette replacements and subsequent saves retain identity.
				rendererPalettes[pair.Key] = pair.Value;
			}
		}

		void Bind(string key, object value, StringBuilder sourcePath = null)
		{
			if (value == null || value.GetType().IsValueType || value is string)
				return;
			if (keys.ContainsKey(value))
				return;
			if (values.TryGetValue(key, out var previous) && !ReferenceEquals(previous, value))
				throw new InvalidOperationException("Duplicate snapshot resource identity: " + key +
					" at " + (sourcePath?.ToString() ?? key) + " (" + previous.GetType().FullName + ", " + value.GetType().FullName + ")");
			keys.Add(value, key);
			values.Add(key, value);
		}

		void BindTree(string path, object value)
		{
			resourcePath ??= new ResourcePath();
			VisitResource(resourcePath.Text.Clear().Append(path), value);
		}

		void VisitResource(StringBuilder path, object value)
		{
			if (value == null)
				return;
			var type = value.GetType();
			if (type.IsPrimitive || type.IsEnum || value is string or decimal)
				return;
			if (!type.IsValueType)
			{
				if (keys.ContainsKey(value))
					return;
				RejectMutableResource(value, mutableTraits, path);
				if (!traversed.Add(value))
					return;
				if (traversed.Count > 1000000)
					throw new InvalidOperationException("Snapshot resource catalog exceeded its object bound.");
				Bind(resourcePath.Identity(), value, path);
			}
			if (value is Sprite or Sheet or ITexture or IShader or IModel or Delegate or Type or MemberInfo)
				return;
			var prefixLength = path.Length;
			if (value is Array array)
			{
				if (array.GetType().GetElementType().IsPrimitive)
					return;
				var index = 0;
				foreach (var item in array)
				{
					VisitResource(path.Append("/item/").Append(index++), item);
					path.Length = prefixLength;
				}
				return;
			}
			if (value is IDictionary dictionary)
			{
				foreach (var key in dictionary.Keys.Cast<object>().OrderBy(Key, StringComparer.Ordinal))
				{
					var name = Key(key);
					VisitResource(path.Append("/key/").Append(name), key);
					path.Length = prefixLength;
					VisitResource(path.Append("/value/").Append(name), dictionary[key]);
					path.Length = prefixLength;
				}
				return;
			}
			if (!fieldCache.TryGetValue(type, out var fields))
				fieldCache[type] = fields = GetResourceFields(type);
			foreach (var field in fields)
			{
				VisitResource(path.Append("/field/").Append(field.DeclaringType.FullName).Append('/').Append(field.Name), field.GetValue(value));
				path.Length = prefixLength;
			}
		}

		// The release audit consumes this exact policy when it checks resource-path
		// compatibility against the application-owned schema ledger.
		public static FieldInfo[] GetResourceFields(Type type) => SnapshotResourceFields.GetFields(type);

		static void RejectMutableResource(object value, HashSet<object> mutableTraits, StringBuilder path)
		{
			if (value is Actor or Player or Activity or MersenneTwister || mutableTraits.Contains(value))
				throw new InvalidDataException("Mutable simulation state cannot be a snapshot resource: " + value.GetType().FullName + " at " + path);
		}

		static string Key(object value) => value is Type type ? type.AssemblyQualifiedName : Convert.ToString(value, CultureInfo.InvariantCulture);
		static string Escape(string value) => Uri.EscapeDataString(value);
	}
}
