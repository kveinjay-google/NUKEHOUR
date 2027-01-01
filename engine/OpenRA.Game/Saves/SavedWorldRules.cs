using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Text;
using OpenRA.FileSystem;
using OpenRA.GameRules;

namespace OpenRA.Saves
{
	// Retain the resolved declarations used to construct this world. Re-merging a
	// saved graph with a newer mod's defaults changes trait identities and rules.
	public sealed class SavedWorldRules
	{
		public const int MaximumBytes = 16 * 1024 * 1024;
		const int Version = 1;
		static readonly Encoding Utf8 = new UTF8Encoding(false, true);
		static readonly string[] SectionNames =
		{
			"Rules", "Weapons", "Voices", "Notifications", "Music", "ModelSequences",
			"Sequences", "Terrain", "Grid", "Players", "MapActors", "Speed", "OrderGenerator", "Tileset"
		};

		// Keep the original section layout and every legacy byte. Only new classic
		// saves tag a short, host-generated YAML section. The envelope preserves
		// its exact text and Capture reuses archived rules on every subsequent save.
		const string ClassicYuriMarker = "# " + Manifest.ClassicYuriStorageVersion + "\n";

		readonly IReadOnlyDictionary<string, string> sections;
		internal bool IsClassicYuri => sections["Speed"].StartsWith(ClassicYuriMarker, StringComparison.Ordinal);
		public int ByteLength { get; }
		public string Tileset => sections["Tileset"];
		internal string SequenceDefinitions => sections["Sequences"];
		internal string DefaultOrderGenerator => sections["OrderGenerator"];

		internal SavedWorldRules(IReadOnlyDictionary<string, string> source)
		{
			if (source == null || source.Count != SectionNames.Length)
				throw new InvalidDataException("The saved rules are incomplete.");
			var copy = new Dictionary<string, string>(StringComparer.Ordinal);
			long bytes = sizeof(int);
			foreach (var name in SectionNames)
			{
				if (!source.TryGetValue(name, out var value) || value == null)
					throw new InvalidDataException("Missing saved rule section: " + name);
				bytes += sizeof(int) + Utf8.GetByteCount(value);
				if (bytes > MaximumBytes)
					throw new InvalidDataException("The saved rules exceed their size limit.");
				copy.Add(name, value);
			}
			if (string.IsNullOrWhiteSpace(copy["Tileset"]) || copy["Tileset"].Length > 256 ||
				string.IsNullOrWhiteSpace(copy["OrderGenerator"]) || copy["OrderGenerator"].Length > 256)
				throw new InvalidDataException("Invalid saved rules identity.");
			sections = new ReadOnlyDictionary<string, string>(copy);
			ByteLength = (int)bytes;
		}

		public static SavedWorldRules Capture(World world)
		{
			if (world.Map.SavedRules != null)
				return world.Map.SavedRules;
			var map = world.Map;
			if (map.Rules.SourceDefinitions == null)
				throw new InvalidDataException("The current rules have no saved declarations.");
			var source = new Dictionary<string, string>(map.Rules.SourceDefinitions, StringComparer.Ordinal)
			{
				["Sequences"] = map.Sequences.SourceDefinitions,
				["Terrain"] = Game.ModData.TerrainSourceDefinitions[map.Tileset],
				["Grid"] = CaptureGrid(map.Grid),
				["Players"] = map.PlayerDefinitions.WriteToString(),
				["MapActors"] = map.ActorDefinitions.WriteToString(),
				["Speed"] = CaptureSpeed(world.GameSpeed, Game.ModData.Manifest.IsClassicYuri),
				["OrderGenerator"] = Game.ModData.Manifest.DefaultOrderGenerator,
				["Tileset"] = map.Tileset
			};
			return new SavedWorldRules(source);
		}

		static string CaptureSpeed(GameSpeed speed, bool classicYuri) =>
			(classicYuri ? ClassicYuriMarker : "") + FieldSaver.Save(speed).Nodes.WriteToString();

		internal static string CaptureGrid(MapGrid grid)
		{
			// Size.ToString is a display format; the YAML loader requires two integers.
			return FieldSaver.Save(grid).Nodes.Select(node => node.Key == nameof(MapGrid.TileSize)
				? new MiniYamlNode(node.Key, FormattableString.Invariant($"{grid.TileSize.Width},{grid.TileSize.Height}"))
				: node).WriteToString();
		}

		internal Ruleset CreateRules(ModData modData)
		{
			if (modData.Manifest.Id == "ra2" && IsClassicYuri != modData.Manifest.IsClassicYuri)
				throw new InvalidDataException("请切换至存档对应的游戏版本 / Switch to the game version used by this save.");

			var actors = Nodes("Rules").ToDictionaryWithConflictLog(node => node.Key.ToLowerInvariant(),
				node => new ActorInfo(modData.ObjectCreator, node.Key.ToLowerInvariant(), node.Value), "SavedRules");
			var weapons = Nodes("Weapons").ToDictionaryWithConflictLog(node => node.Key.ToLowerInvariant(),
				node => new WeaponInfo(node.Value), "SavedWeapons");
			var voices = Nodes("Voices").ToDictionaryWithConflictLog(node => node.Key.ToLowerInvariant(),
				node => new SoundInfo(node.Value), "SavedVoices");
			var notifications = Nodes("Notifications").ToDictionaryWithConflictLog(node => node.Key.ToLowerInvariant(),
				node => new SoundInfo(node.Value), "SavedNotifications");
			var music = Nodes("Music").ToDictionaryWithConflictLog(node => node.Key.ToLowerInvariant(),
				node => new MusicInfo(node.Key, node.Value), "SavedMusic");
			var models = Nodes("ModelSequences").ToDictionaryWithConflictLog(node => node.Key.ToLowerInvariant(),
				node => node, "SavedModelSequences");
			var terrain = modData.TerrainLoader.ParseTerrain(new TerrainFileSystem(sections["Terrain"]), TerrainFileSystem.Filename);
			if (terrain.Id != Tileset)
				throw new InvalidDataException("The saved terrain identity does not match the map.");
			var declarations = SectionNames.Take(6).ToDictionary(name => name, name => sections[name], StringComparer.Ordinal);
			return new Ruleset(actors, weapons, voices, notifications, music, terrain, models, declarations);
		}

		internal List<MiniYamlNode> Nodes(string section) => MiniYaml.FromString(sections[section], "saved-" + section);
		internal ImmutableArray<MiniYamlNode> PlayerDefinitions => Nodes("Players").ToImmutableArray();
		internal ImmutableArray<MiniYamlNode> ActorDefinitions => Nodes("MapActors").ToImmutableArray();

		internal MapGrid CreateGrid()
		{
			var yaml = new MiniYaml(null, Nodes("Grid"));
			var range = yaml.NodeWithKeyOrDefault(nameof(MapGrid.MaximumTileSearchRange));
			if (range != null && (FieldLoader.GetValue<int>(range.Key, range.Value.Value) is < 0 or > 256))
				throw new InvalidDataException("The saved grid search range exceeds its allocation limit.");
			var offsets = yaml.NodeWithKeyOrDefault(nameof(MapGrid.SubCellOffsets));
			if (offsets != null && (string.IsNullOrWhiteSpace(offsets.Value.Value) || offsets.Value.Value.Count(c => c == ',') > 767))
				throw new InvalidDataException("The saved grid has an invalid subcell count.");
			var grid = new MapGrid(yaml);
			if (grid.TileSize.Width <= 0 || grid.TileSize.Height <= 0 || grid.TileSize.Width > 4096 || grid.TileSize.Height > 4096)
				throw new InvalidDataException("Invalid saved grid tile size.");
			return grid;
		}

		public GameSpeed CreateGameSpeed()
		{
			var speed = FieldLoader.Load<GameSpeed>(new MiniYaml(null, Nodes("Speed")));
			if (speed.Timestep <= 0 || speed.Timestep > 10000 || speed.OrderLatency < 0 || speed.OrderLatency > 1024)
				throw new InvalidDataException("Invalid saved game speed.");
			return speed;
		}

		public byte[] ToBytes()
		{
			// The constructor measured the immutable declarations with the same strict encoder.
			var bytes = new byte[ByteLength];
			BinaryPrimitives.WriteInt32LittleEndian(bytes, Version);
			var offset = sizeof(int);
			foreach (var name in SectionNames)
			{
				var length = Utf8.GetBytes(sections[name].AsSpan(), bytes.AsSpan(offset + sizeof(int)));
				BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(offset), length);
				offset += sizeof(int) + length;
			}

			if (offset != bytes.Length)
				throw new InvalidDataException("Unexpected saved rules size.");
			return bytes;
		}

		public static SavedWorldRules FromBytes(byte[] bytes)
		{
			if (bytes == null || bytes.Length < sizeof(int) || bytes.Length > MaximumBytes)
				throw new InvalidDataException("Invalid saved rules length.");
			try
			{
				using var stream = new MemoryStream(bytes, false);
				using var reader = new BinaryReader(stream, Utf8);
				if (reader.ReadInt32() != Version)
					throw new InvalidDataException("Unsupported saved rules version.");
				var source = new Dictionary<string, string>(StringComparer.Ordinal);
				foreach (var name in SectionNames)
				{
					var length = reader.ReadInt32();
					if (length < 0 || length > stream.Length - stream.Position)
						throw new InvalidDataException("Truncated saved rules section.");
					source.Add(name, Utf8.GetString(bytes, (int)stream.Position, length));
					stream.Position += length;
				}
				if (stream.Position != stream.Length)
					throw new InvalidDataException("Unexpected data after saved rules.");
				return new SavedWorldRules(source);
			}
			catch (Exception error) when (error is EndOfStreamException or DecoderFallbackException)
			{
				throw new InvalidDataException("The saved rules are incomplete or contain invalid text.", error);
			}
		}

		// Terrain loaders get only the archived declaration. Resource images remain
		// mounted by the normal map filesystem, with the original provenance rules.
		internal sealed class TerrainFileSystem : IReadOnlyFileSystem
		{
			internal const string Filename = "saved-terrain.yaml";
			readonly byte[] contents;
			internal TerrainFileSystem(string text) { contents = Utf8.GetBytes(text); }
			public Stream Open(string filename) => filename == Filename
				? new MemoryStream(contents, false) : throw new FileNotFoundException("Unavailable saved terrain declaration.", filename);
			public bool Exists(string filename) => filename == Filename;
			public bool IsExternalFile(string filename) => false;
			public bool TryOpen(string filename, out Stream stream)
			{
				stream = Exists(filename) ? Open(filename) : null;
				return stream != null;
			}
			public bool TryGetPackageContaining(string path, out IReadOnlyPackage package, out string filename)
			{
				package = null;
				filename = null;
				return false;
			}
		}
	}
}
