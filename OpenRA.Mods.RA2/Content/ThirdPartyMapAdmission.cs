using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using OpenRA.Mods.Common;
using OpenRA.Mods.Cnc.Traits.Render;
using OpenRA.Mods.Cnc.FileFormats;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.Common.Lint;
using OpenRA.Mods.Common.Graphics;
using OpenRA.Mods.Common.Terrain;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Mods.RA2.UtilityCommands;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Content
{
	/// <summary>Runs on the engine thread, before map discovery. A parse success alone is never admission.</summary>
	public static class ThirdPartyMapAdmission
	{
		public static void RefreshAccepted(ModData modData, IReadOnlyList<string> admittedMaps)
		{
			// Call on the engine thread after ProcessPending, while in the menu.
			if (admittedMaps.Count == 0)
				return;

			var grid = modData.Manifest.Get<MapGrid>();
			foreach (var location in modData.MapCache.MapLocations)
				foreach (var file in admittedMaps)
					if (location.Key.Contains(file))
						modData.MapCache.LoadMap(file, location.Key, location.Value, grid, null);
		}

		internal static readonly HashSet<string> LegacySections = new(StringComparer.OrdinalIgnoreCase)
		{
			"basic", "map", "isomappack5", "overlaypack", "overlaydatapack", "preview", "previewpack", "digest",
			"waypoints", "structures", "units", "infantry", "aircraft", "terrain", "lighting", "smudges", "header", "ranking",
		};

		public static void ValidateLegacyStructure(string path)
		{
			if (new FileInfo(path).Length > ThirdPartyMapImporter.MaximumEntryBytes) throw new InvalidDataException("Legacy map exceeds 32 MiB.");
			using var input = File.OpenRead(path);
			var file = new IniFile(input);
			_ = LegacyMapTriggerCompatibility.Analyze(file, deferExternalAiReferences: true);
			// Editors use GUIDs and human-readable names for scenario records.
			// Admit only records referenced by the validated scenario tables.
			var scenarioSections = new HashSet<string>(new[] { "TeamTypes", "TaskForces", "ScriptTypes" }
				.SelectMany(table => file.GetSection(table, true).Select(row => row.Value)), StringComparer.OrdinalIgnoreCase);
			foreach (var section in file.Sections)
			{
				if (section.Name == "specialflags")
				{
					LegacyMapRuleCompatibility.ValidateSpecialFlags(section);
					continue;
				}
				if (section.Name.Equals("Area Guard", StringComparison.OrdinalIgnoreCase))
				{
					LegacyMapRuleCompatibility.ValidateDefaultAreaGuard(section);
					continue;
				}
				if (section.Any() && !LegacySections.Contains(section.Name) && !scenarioSections.Contains(section.Name) && !LegacyMapScenarioCompatibility.Sections.Contains(section.Name, StringComparer.OrdinalIgnoreCase) && !LegacyMapRuleCompatibility.IsCandidateSection(section.Name))
					throw new InvalidDataException($"Unsupported scripted/custom-rule INI section [{section.Name}]. This section needs a map-local compatibility adapter; unknown rules cannot be executed.");
			}
			var map = file.GetSection("Map");
			var size = Integers(map.GetValue("Size", ""), 4);
			var bounds = Integers(map.GetValue("LocalSize", ""), 4);
			if (size[2] < 8 || size[3] < 8 || size[2] > 512 || size[3] > 256 || bounds[0] < 0 || bounds[1] < 0 || bounds[2] < 1 || bounds[3] < 1 ||
				(long)bounds[0] + bounds[2] > size[2] + 1 || (long)bounds[1] + bounds[3] > size[3] + 1)
				throw new InvalidDataException("Invalid map dimensions/bounds; maximum converted map is 512 × 512 cells.");
			if (!file.GetSection("IsoMapPack5", true).Any()) throw new InvalidDataException("Missing IsoMapPack5 terrain data.");
			if (file.GetSection("Basic").GetValue("MultiplayerOnly", "no").ToLowerInvariant() is not ("yes" or "true" or "1"))
				throw new InvalidDataException("Only multiplayer/skirmish maps are supported, not campaign missions.");
			var spawns = file.GetSection("Waypoints", true).Where(kv => int.TryParse(kv.Key, out var i) && i >= 0 && i < 8).ToArray();
			if (spawns.Length < 2 || spawns.Select(k => k.Value).Distinct().Count() != spawns.Length)
				throw new InvalidDataException("At least two distinct player start waypoints are required.");
		}

		static int[] Integers(string value, int count)
		{
			var parts = value.Split(',');
			if (parts.Length != count || parts.Any(p => !int.TryParse(p.Trim(), out _))) throw new InvalidDataException("Malformed map dimensions.");
			return parts.Select(p => int.Parse(p.Trim())).ToArray();
		}

		static void ValidatePreview(ZipArchiveEntry preview)
		{
			if (preview == null) return;
			if (preview.Length > 4 * 1024 * 1024) throw new InvalidDataException("Preview PNG exceeds 4 MiB.");
			using var input = preview.Open(); using var bytes = new MemoryStream();
			ThirdPartyMapImporter.CopyBounded(input, bytes, 4 * 1024 * 1024);
			var data = bytes.ToArray();
			if (data.Length < 33 || !data.Take(8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) throw new InvalidDataException("Invalid preview PNG signature.");
			uint Big(int p) => (uint)(data[p] << 24 | data[p + 1] << 16 | data[p + 2] << 8 | data[p + 3]);
			var offset = 8; var header = false; var ended = false;
			while (offset <= data.Length - 12)
			{
				var length = Big(offset);
				if (length > data.Length - offset - 12) throw new InvalidDataException("PNG chunk exceeds file bounds.");
				var type = System.Text.Encoding.ASCII.GetString(data, offset + 4, 4);
				if (!header && type != "IHDR") throw new InvalidDataException("PNG header must be first.");
				if (type == "IHDR")
				{
					if (header || length != 13 || Big(offset + 8) < 1 || Big(offset + 8) > 1024 || Big(offset + 12) < 1 || Big(offset + 12) > 1024)
						throw new InvalidDataException("PNG dimensions must be 1–1024 pixels.");
					header = true;
				}
				offset += (int)length + 12;
				if (type == "IEND") { ended = true; break; }
			}
			if (!ended || offset != data.Length) throw new InvalidDataException("Invalid PNG termination.");
			using var decoded = new MemoryStream(data, false);
			_ = new OpenRA.FileFormats.Png(decoded);
		}

		public static void ValidatePackageStructure(string path, bool converted = false)
		{
			using var zip = ZipFile.OpenRead(path);
			ThirdPartyMapImporter.ValidateArchive(zip);
			ValidatePreview(zip.GetEntry("map.png"));
			var yamlEntry = zip.GetEntry("map.yaml");
			var bin = zip.GetEntry("map.bin");
			if (yamlEntry == null || bin == null || yamlEntry.Length > 2 * 1024 * 1024 || bin.Length < 17)
				throw new InvalidDataException("Package requires exact root map.yaml and map.bin with valid bounded data.");
			if (zip.Entries.Any(e => e.FullName != "map.yaml" && e.FullName != "map.bin" && e.FullName != "map.png" &&
				!(converted && e.FullName == LegacyMapOverlayCompatibility.VeinOverlayMetadata &&
					e.Length <= 10L * 512 * 512 && e.Length % 10 == 0)))
				throw new InvalidDataException("Package contains custom assets/rules/scripts. Only standard-mod map.yaml, map.bin and optional map.png are currently supported.");
			using var stream = yamlEntry.Open();
			var nodes = MiniYaml.FromStream(stream, "map.yaml");
			var yaml = nodes.ToDictionary(n => n.Key, n => n.Value);
			if (!yaml.TryGetValue("RequiresMod", out var mod) || mod.Value != "ra2") throw new InvalidDataException("Map requires another mod; RequiresMod must be ra2.");
			if (!yaml.TryGetValue("MapSize", out var mapSize)) throw new InvalidDataException("Missing MapSize.");
			var size = Integers(mapSize.Value, 2);
			if (size.Any(n => n < 8 || n > 512)) throw new InvalidDataException("MapSize must be between 8 and 512 cells per dimension.");
			if (!yaml.TryGetValue("Bounds", out var mapBounds)) throw new InvalidDataException("Missing Bounds.");
			var bounds = Integers(mapBounds.Value, 4);
			if (bounds[0] < 0 || bounds[1] < 0 || bounds[2] < 1 || bounds[3] < 1 || (long)bounds[0] + bounds[2] > size[0] || (long)bounds[1] + bounds[3] > size[1])
				throw new InvalidDataException("Bounds extend outside MapSize.");
			var frozenProfile = converted && yaml.TryGetValue("Rules", out var frozenRules) && frozenRules.Nodes
				.Where(n => n.Key.Equals("World", StringComparison.OrdinalIgnoreCase)).SelectMany(n => n.Value.Nodes)
				.Any(n => n.Key == "LegacyMapCompatibility" && n.Value.Nodes.Any(f => f.Key == "SourceSha256" && f.Value.Value?.Length == 64 && f.Value.Value.All(Uri.IsHexDigit)) &&
					n.Value.Nodes.Any(f => f.Key == "AdapterVersion" && f.Value.Value == LegacyMapCompatibilityProfile.AdapterVersion.ToString()));
			foreach (var key in new[] { "Rules", "Sequences", "Weapons", "Voices", "Notifications", "Music", "ModelSequences", "FluentMessages" })
				if (yaml.TryGetValue(key, out var value) && (!string.IsNullOrWhiteSpace(value.Value) || value.Nodes.Length != 0) && !(converted && (frozenProfile || key == "Rules" || key == "Weapons")))
					throw new InvalidDataException($"Custom {key} are unsupported by this admission profile; use the current standard RA2 mod rules.");
			if (yaml.TryGetValue("Actors", out var actors)) ValidateActorBudget(actors.Nodes.Length, converted);
		}

		public static void ValidateActorBudget(int count, bool converted)
		{
			var limit = converted ? 16384 : 8192;
			if (count < 0 || count > limit) throw new InvalidDataException($"Map exceeds bounded {limit} placed actors.");
		}

		// Startup consumes only the admitted files. A previous batch's compatibility
		// report can be tens of megabytes and is only needed for an explicit query.
		public static void ProcessPendingAtStartup(ModData modData, string supportPath, Action<int, int, string> progress = null)
			=> ProcessPendingCore(modData, supportPath, progress, null, null, readReportWhenIdle: false);

		public static ThirdPartyMapImportResult ProcessPending(ModData modData, string supportPath = null, Action<int, int, string> progress = null, string retailSupportPath = null, Action<string> onAdmitted = null)
			=> ProcessPendingCore(modData, supportPath, progress, retailSupportPath, onAdmitted, readReportWhenIdle: true);

		static ThirdPartyMapImportResult ProcessPendingCore(ModData modData, string supportPath, Action<int, int, string> progress,
			string retailSupportPath, Action<string> onAdmitted, bool readReportWhenIdle)
		{
			if (modData == null) throw new ArgumentNullException(nameof(modData));
			supportPath ??= Platform.SupportDir;
			ThirdPartyMapImportResult IdleResult() => readReportWhenIdle ? ThirdPartyMapImporter.ReadLatestReport(supportPath) : null;
			lock (ThirdPartyMapImporter.Sync)
			{
				var root = ThirdPartyMapImporter.Root(supportPath);
				var pending = Path.Combine(root, "pending");
				if (!Directory.Exists(pending)) return IdleResult();
				CleanupTerminalPayloads(root, pending);
				var candidates = Directory.EnumerateFiles(pending, "*.json").Take(ThirdPartyMapImporter.MaximumMaps).ToArray();
				if (candidates.Length == 0) return IdleResult();
				if (!new RetailContentCatalog().Inspect(Path.Combine(retailSupportPath ?? supportPath, "Content", "ra2")).CanLaunchBaseGame) return IdleResult();
				var updates = new List<ThirdPartyMapFileResult>(candidates.Length);
				var completed = 0;
				progress?.Invoke(0, candidates.Length, "");
				foreach (var metadata in candidates)
				{
					ThirdPartyMapFileResult result;
					try
					{
						using var stream = File.OpenRead(metadata);
						using var doc = JsonDocument.Parse(stream);
						result = ThirdPartyMapImporter.ReadResult(doc.RootElement);
					}
					catch (Exception e) when (ThirdPartyMapImporter.Recoverable(e)) { Log.Write("debug", "Map intake metadata error: " + e.Message); continue; }
					progress?.Invoke(completed, candidates.Length, result.SourceName);
					string temporary = null;
					try
					{
						result.Stage = "engine-validation";
						if (!ValidCandidateIdentity(result))
							throw new InvalidDataException("Invalid candidate metadata.");
						var source = Path.Combine(pending, result.Sha256 + result.Format);
						if (new FileInfo(source).Length > ThirdPartyMapImporter.MaximumSourceBytes) throw new InvalidDataException("Candidate exceeds size limit.");
						using (var input = File.OpenRead(source))
							if (!Convert.ToHexString(SHA256.Create().ComputeHash(input)).Equals(result.Sha256, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Candidate content hash changed after staging.");
						temporary = Path.Combine(root, Guid.NewGuid().ToString("N") + ".oramap");
						var legacy = result.Format != ".oramap";
						if (legacy)
						{
							ValidateLegacyStructure(source);
							using var stream = File.OpenRead(source);
							result.CompatibilityChanges = ImportRA2MapCommand.ConvertMapStrict(modData, stream, result.SourceName, temporary);
						}
						else File.Copy(source, temporary);
						ValidatePackageStructure(temporary, legacy);
						ValidateEngineMap(modData, temporary);
						var destination = Path.Combine(supportPath, "maps", modData.Manifest.Id, "nukehour-storage-v1", "third-party-" + result.Sha256 + ".oramap");
						Directory.CreateDirectory(Path.GetDirectoryName(destination));
						File.Move(temporary, destination, true);
						result.Status = ThirdPartyMapStatus.Accepted; result.Stage = "admitted";
						result.Reason = "Compatible skirmish map admitted to the map list.";
					}
					catch (Exception e) when (ThirdPartyMapImporter.Recoverable(e))
					{
						result.Status = ThirdPartyMapStatus.Rejected; result.Reason = e.Message;
					}
					finally
					{
						try { if (temporary != null && File.Exists(temporary)) File.Delete(temporary); }
						catch (Exception e) when (ThirdPartyMapImporter.Recoverable(e)) { Log.Write("debug", "Map temporary cleanup deferred: " + e.Message); }
					}
					try
					{
						var state = result.Status == ThirdPartyMapStatus.Accepted ? "accepted" : "rejected";
						ThirdPartyMapImporter.WriteFileResult(Path.Combine(root, state, Path.GetFileName(metadata)), result);
						// Preserve the complete candidate until its terminal receipt has been persisted.
						// Remove metadata first so failed payload cleanup can never reclassify an admitted map.
						File.Delete(metadata);
						if (ValidCandidateIdentity(result))
						{
							var completedSource = Path.Combine(pending, result.Sha256 + result.Format);
							if (File.Exists(completedSource)) File.Delete(completedSource);
						}
					}
					catch (Exception e) when (ThirdPartyMapImporter.Recoverable(e))
					{
						Log.Write("debug", "Map result persistence/cleanup deferred: " + e.Message);
						result.Reason += " Result persistence or cleanup will need retry: " + e.Message;
					}
					if (result.Status == ThirdPartyMapStatus.Accepted)
						onAdmitted?.Invoke("third-party-" + result.Sha256 + ".oramap");
					updates.Add(result);
					progress?.Invoke(++completed, candidates.Length, result.SourceName);
				}

				// Keep the old report out of the peak while each map loads its rules and sequences.
				var results = ThirdPartyMapImporter.ReadLatestReport(supportPath)?.Files.ToList() ?? new List<ThirdPartyMapFileResult>();
				foreach (var result in updates)
				{
					var useHash = ValidCandidateIdentity(result);
					results.RemoveAll(r => (useHash ? r.Sha256 == result.Sha256 : r.SourceName == result.SourceName) && r.Status != ThirdPartyMapStatus.Duplicate);
					results.Add(result);
				}

				try { return ThirdPartyMapImporter.SaveReport(supportPath, results); }
				catch (Exception e) when (ThirdPartyMapImporter.Recoverable(e))
				{
					Log.Write("debug", "Map report persistence deferred: " + e.Message);
					return new ThirdPartyMapImportResult { Files = results, ReportPath = ThirdPartyMapImporter.GetReportPath(supportPath) };
				}
			}
		}

		static void CleanupTerminalPayloads(string root, string pending)
		{
			try
			{
				foreach (var source in Directory.EnumerateFiles(pending).Take(ThirdPartyMapImporter.MaximumEntries))
				{
					var hash = Path.GetFileNameWithoutExtension(source);
					if (hash.Length != 64 || !hash.All(Uri.IsHexDigit) || !new[] { ".map", ".mpr", ".yrm", ".oramap" }.Contains(Path.GetExtension(source)) ||
						File.Exists(Path.Combine(pending, hash + ".json"))) continue;
					if (!File.Exists(Path.Combine(root, "accepted", hash + ".json")) && !File.Exists(Path.Combine(root, "rejected", hash + ".json"))) continue;
					try { File.Delete(source); }
					catch (Exception e) when (ThirdPartyMapImporter.Recoverable(e)) { Log.Write("debug", "Terminal map payload cleanup deferred: " + e.Message); }
				}
			}
			catch (Exception e) when (ThirdPartyMapImporter.Recoverable(e)) { Log.Write("debug", "Terminal map cleanup scan deferred: " + e.Message); }
		}

		static bool ValidCandidateIdentity(ThirdPartyMapFileResult result) => result?.Sha256 != null && result.Sha256.Length == 64 &&
			result.Sha256.All(Uri.IsHexDigit) && new[] { ".map", ".mpr", ".yrm", ".oramap" }.Contains(result.Format);

		static void ValidateActorSequenceReferences(Map map, ActorInfo actor, RenderSpritesInfo render, string[] factions, HashSet<int> tokens, List<string> errors)
		{
			var images = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			if (render != null)
			{
				images.Add(render.GetImage(actor, null).ToLowerInvariant());
				foreach (var faction in factions)
					images.Add(render.GetImage(actor, faction).ToLowerInvariant());
			}
			foreach (var trait in actor.TraitInfos<TraitInfo>())
			{
				var fields = Utility.GetFields(trait.GetType());
				foreach (var field in fields)
				{
					var reference = Utility.GetCustomAttributes<SequenceReferenceAttribute>(field, true).FirstOrDefault();
					if (reference == null) continue;
					IEnumerable<string> targets = images;
					if (!string.IsNullOrEmpty(reference.ImageReference))
					{
						var image = (string)fields.First(f => f.Name == reference.ImageReference).GetValue(trait);
						if (!string.IsNullOrEmpty(image)) targets = new[] { image.ToLowerInvariant() };
						else if (!reference.AllowNullImage) { errors.Add("Missing image reference for " + actor.Name + "." + field.Name); continue; }
						else if (!reference.FallbackToActorImage) continue;
					}
					foreach (var sequence in LintExts.GetFieldValues(trait, field, reference.DictionaryReference).Where(v => !string.IsNullOrEmpty(v)))
						foreach (var image in targets)
						{
							if (!map.Sequences.HasImage(image)) { errors.Add("Missing sequence image: " + image); continue; }
							var names = reference.Prefix ? map.Sequences.Sequences(image).Where(s => s.StartsWith(sequence, StringComparison.Ordinal)).ToArray() : new[] { sequence };
							foreach (var name in names)
							{
								if (!map.Sequences.HasSequence(image, name)) { errors.Add("Missing sequence: " + image + "." + name); continue; }
								if (map.Sequences.GetSequence(image, name) is DefaultSpriteSequence sprite) tokens.UnionWith(sprite.ReferencedSpriteTokens);
							}
						}
				}
			}
		}

		internal static (string Vxl, string Hva) ResolveVoxelFiles(string image, string definition)
		{
			var names = (definition ?? image).Split(',', StringSplitOptions.RemoveEmptyEntries);
			var vxl = names.Length > 0 ? names[0].Trim() : image;
			return (vxl, names.Length > 1 ? names[1].Trim() : vxl);
		}

		internal static void ValidateVoxel(Map map, string vxlName, string hvaName)
		{
			using var vxl = map.Open(vxlName + ".vxl"); using var hva = map.Open(hvaName + ".hva");
			if (vxl.Length > 32 * 1024 * 1024 || vxl.Length < 802 || hva.Length < 24 || hva.Length > 16 * 1024 * 1024)
				throw new InvalidDataException("Voxel assets exceed decoding limits: " + vxlName);
			using var vreader = new BinaryReader(vxl, System.Text.Encoding.ASCII, true);
			vxl.Position = 20; var limbs = vreader.ReadUInt32(); vxl.Position = 28; var body = vreader.ReadUInt32();
			if (limbs < 1 || limbs > 32 || 802L + 28L * limbs + body + 92L * limbs > vxl.Length) throw new InvalidDataException("Invalid voxel limb bounds: " + vxlName);
			long cells = 0;
			for (var i = 0; i < limbs; i++)
			{
				vxl.Position = 802L + 28L * limbs + body + 92L * i + 88;
				cells += vreader.ReadByte() * vreader.ReadByte() * vreader.ReadByte();
			}
			if (cells > 16 * 1024 * 1024) throw new InvalidDataException("Voxel cell budget exceeded: " + vxlName);
			using var hreader = new BinaryReader(hva, System.Text.Encoding.ASCII, true);
			hva.Position = 16; var frames = hreader.ReadUInt32(); var hvaLimbs = hreader.ReadUInt32();
			if (frames < 1 || frames > 4096 || (hvaLimbs != limbs && hvaLimbs != 1) || 24L + 16L * hvaLimbs + 48L * frames * hvaLimbs > hva.Length)
				throw new InvalidDataException("Invalid voxel animation bounds: " + hvaName);
			vxl.Position = 0; hva.Position = 0;
			_ = new VxlReader(vxl); _ = new HvaReader(hva, hvaName);
		}

		public static bool AllowsOffMapScenarioWaypoint(ActorInfo actor, CPos cell, bool scenario)
		{
			// Ambient sounds and reinforcement entry points legitimately sit outside
			// the terrain allocation. These markers occupy no cells; units/spawns do.
			return scenario && actor.Name == "waypoint" && cell.Layer == 0 &&
				actor.TraitInfos<IOccupySpaceInfo>().All(t => t.OccupiedCells(actor, cell).Count == 0);
		}

		public static void ValidateEngineMap(ModData modData, string packagePath)
		{
			using var input = File.OpenRead(packagePath);
			if (!modData.ModFiles.TryParsePackage(input, packagePath, out var package)) throw new InvalidDataException("Map package could not be opened.");
			using var map = new Map(modData, package);
			if (map.RequiresMod != modData.Manifest.Id || map.Visibility != MapVisibility.Lobby) throw new InvalidDataException("Map is not a compatible skirmish/lobby map.");
			if (map.InvalidCustomRules) throw new InvalidDataException("Map rules failed: " + map.InvalidCustomRulesException?.Message);
			LegacyMapCompatibilityProfile.ValidateMap(map, modData.RuntimeMapOverlay?.Fingerprint);
			using (var veins = map.Package.GetStream(LegacyMapOverlayCompatibility.VeinOverlayMetadata))
				LegacyMapOverlayCompatibility.ReadVeinOverlays(veins, map.Contains);
			var errors = new List<string>();
			if (map.Rules.TerrainInfo is DefaultTerrain terrain)
				foreach (var type in map.AllCells.Select(c => map.Tiles[c].Type).Distinct())
					if (terrain.Templates.TryGetValue(type, out var template) && template is DefaultTerrainTemplateInfo art)
						foreach (var image in art.Images ?? Array.Empty<string>())
							if (!map.Exists(image)) errors.Add("Missing terrain asset: " + image);
			foreach (var lint in new ILintMapPass[] { new CheckPlayers(), new CheckOwners(), new CheckMapTiles(), new CheckMapMetadata() })
				lint.Run(errors.Add, _ => { }, modData, map);
			var scenario = map.Rules.Actors["world"].TraitInfos<OpenRA.Mods.RA2.Traits.RetailCampaignRuntimeInfo>().Any(t => t.MapScenario);
			var spawns = new HashSet<CPos>();
			var spriteTokens = new HashSet<int>();
			var voxelAssets = new HashSet<string>();
			var checkedActorTypes = new HashSet<ActorInfo>();
			var players = new MapPlayers(map.PlayerDefinitions).Players.Values;
			var factions = players.Select(p => p.Faction).Distinct().ToArray();
			foreach (var definition in map.ActorDefinitions)
			{
				if (!map.Rules.Actors.TryGetValue(definition.Value.Value.ToLowerInvariant(), out var actor)) { errors.Add("Unknown actor: " + definition.Value.Value); continue; }
				var reference = new ActorReference(definition.Value.Value, definition.Value.ToDictionary());
				var location = reference.GetOrDefault<LocationInit>();
				if (location == null) { errors.Add("Actor missing location: " + definition.Key); continue; }
				if (location.Value.Layer != 0) { errors.Add("Unsupported actor layer for " + definition.Key + ": " + location.Value.Layer); continue; }
				if (!map.Tiles.Contains(location.Value) && !AllowsOffMapScenarioWaypoint(actor, location.Value, scenario)) { errors.Add("Actor outside map cell bounds: " + definition.Key); continue; }
				if (definition.Value.Value == "mpspawn")
				{
					if (!map.Contains(location.Value)) errors.Add("Spawn outside playable bounds: " + location.Value);
					if (!spawns.Add(location.Value)) errors.Add("Duplicate spawn point: " + location.Value);
					var spawnTerrain = map.GetTerrainInfo(location.Value).Type;
					if (spawnTerrain is "Water" or "Rock" or "Cliff" or "Impassable") errors.Add("Unusable spawn terrain: " + spawnTerrain);
				}
				if (!checkedActorTypes.Add(actor)) continue;

				var voxels = actor.TraitInfoOrDefault<RenderVoxelsInfo>();
				if (voxels != null)
				{
					var image = voxels.Image ?? actor.Name;
					if (!map.Rules.ModelSequences.TryGetValue(image, out var model)) errors.Add("Missing voxel sequences: " + image);
					else foreach (var sequence in model.Value.Nodes)
					{
						var (vxl, hva) = ResolveVoxelFiles(image, sequence.Value.Value);
						if (!map.Exists(vxl + ".vxl") || !map.Exists(hva + ".hva")) errors.Add("Missing voxel model assets: " + vxl + "/" + hva);
						else if (voxelAssets.Add(vxl + "|" + hva)) ValidateVoxel(map, vxl, hva);
					}
				}
				var render = actor.TraitInfoOrDefault<RenderSpritesInfo>();
				ValidateActorSequenceReferences(map, actor, render, factions, spriteTokens, errors);
				if (render != null)
				{
					var image = render.GetImage(actor, null).ToLowerInvariant();
					// RenderSprites may be retained for decorations on voxel-only actors (e.g. BPLN).
					// Explicit SequenceReference fields were validated above; an unused actor image
					// does not require a same-named 2D sprite sheet when its voxel model is valid.
					if (!map.Sequences.HasImage(image) && voxels == null) errors.Add("Missing sprite sequences for actor: " + actor.Name);
					if (map.Sequences.HasImage(image)) foreach (var name in map.Sequences.Sequences(image))
						if (map.Sequences.GetSequence(image, name) is DefaultSpriteSequence sequence)
							spriteTokens.UnionWith(sequence.ReferencedSpriteTokens);
				}
			}
			var count = players.Count(p => p.Playable);
			if (count < 2 || count > 8 || spawns.Count < count) errors.Add("Requires 2–8 playable players and a distinct spawn for every player.");
			map.Sequences.SpriteCache.ValidateReservationAssets(spriteTokens);
			if (errors.Count != 0) throw new InvalidDataException(string.Join(" | ", errors.Take(12)));
		}
	}
}
