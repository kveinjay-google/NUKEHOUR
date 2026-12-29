using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Content
{
	// A full Republic package is a rules profile, not a patch over Yuri's roster.
	// Private actor names keep baseline templates and neutral map objects intact.
	public static partial class RepublicModeProfile
	{
		static readonly Dictionary<string, string> Countries = new(StringComparer.OrdinalIgnoreCase)
		{
			["Americans"] = "america", ["Alliance"] = "korea", ["French"] = "france", ["Germans"] = "germany", ["British"] = "england",
			["Africans"] = "libya", ["Arabs"] = "iraq", ["Confederation"] = "cuba", ["Russians"] = "russia"
		};
		static readonly Dictionary<string, string> Images = new(StringComparer.OrdinalIgnoreCase)
		{
			["GI"] = "e1", ["CONS"] = "e2", ["GTNK"] = "mtnk", ["MTNK"] = "apoc", ["RTNK"] = "mgtk",
			["ROCK"] = "jumpjet", ["TRST"] = "terror", ["TRS"] = "sapc", ["MCV"] = "amcv", ["SEAL"] = "ghost",
			["GASPST"] = "gaspysat", ["GAPRIS"] = "atesla", ["GAWETH"] = "gaweat", ["NATSLA"] = "tesla",
			["FALC"] = "orca", ["ENGINEER"] = "engineer", ["PLA"] = "e1", ["ADOG"] = "dog", ["HIND"] = "shad"
		};
		static readonly string[] TypeLists = { "infantrytypes", "vehicletypes", "aircrafttypes", "buildingtypes" };
		public static bool IsFullSource(IniFile source) => ModManagement.IsRepublicRules(source) && source.GetSection("Countries", true).Any();
		public static string ActorName(string source) => "republic-" + source.ToLowerInvariant();
		internal static string Value(IniSection section, string key) => section.FirstOrDefault(p => p.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Value?.Split(';')[0].Trim();
		static string TraitName(TraitInfo info) => info.GetType().Name[..^4] + (info.InstanceName == null ? "" : "@" + info.InstanceName);
		static MiniYamlNode Field(string key, string value) => new(key, value);
		static MiniYamlNode Node(string key, params MiniYamlNode[] fields) => new(key, new MiniYaml(null, fields));
		static string[] Registered(IniFile source) => TypeLists.SelectMany(t => source.GetSection(t, true).Select(p => p.Value.ToLowerInvariant()))
			.Concat(source.Sections.Where(s => Value(s, "BuildCat") != null && Value(s, "Owner") != null).Select(s => s.Name.ToLowerInvariant()))
			.Where(n => n.Length > 0 && LegacyMapRuleCompatibility.IsCandidateSection(n)).Distinct().ToArray();
		internal static Dictionary<string, string> Donors(IniFile source, Ruleset rules, List<string> report)
		{
			var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			foreach (var name in Registered(source))
			{
				var section = source.GetSection(name, true);
				if (!section.Any()) continue;
				var image = Value(section, "Image") ?? name;
				var donor = Images.TryGetValue(image, out var mapped) ? mapped : image.ToLowerInvariant();
				if (name == "capowr") donor = "napowr";
				else if (name == "catech") donor = "gatech";
				else if (name == "ltnk") donor = "htnk";
				else if (name == "sengineer") donor = "engineer";
				else if (rules.Actors.TryGetValue(name, out var own) && (own.HasTraitInfo<BuildableInfo>() || !rules.Actors.ContainsKey(donor))) donor = name;
				if (!rules.Actors.ContainsKey(donor))
				{
					if (Value(section, "TechLevel") is string level && level != "-1" && !string.IsNullOrEmpty(Value(section, "Owner"))) throw new InvalidDataException($"Republic [{name}] has no executable actor template for image {image}.");
					report?.Add($"[{name}] disabled source/map-only object has no template: {image}.");
					continue;
				}
				result.Add(name, donor);
			}
			if (result.Count > 1024) throw new InvalidDataException("Republic actor roster exceeds 1024 entries.");
			return result;
		}
		static bool IsProductionPrerequisite(IniFile source, string name) =>
			new[] { "factory", "barracks" }.Contains(name, StringComparer.OrdinalIgnoreCase) ||
			new[] { "BuildingType", "InfantryType", "UnitType", "AircraftType" }.Contains(
				Value(source.GetSection(name, true), "Factory"), StringComparer.OrdinalIgnoreCase);

		static string Prerequisite(string name) => name.ToLowerInvariant() switch
		{
			"proc" => "republic-refinery", "power" => "republic-power", "tech" => "republic-tech", "radar" => "republic-radar",
			"barracks" => "republic-barracks", "factory" => "republic-factory", var specific => ActorName(specific)
		};
		public static MiniYaml Preview(IniFile source, RepublicContentResources resources = null) => new(null, new[] { new MiniYamlNode("World", new MiniYaml(null, World(source, resources))) });
		static List<MiniYamlNode> World(IniFile source, RepublicContentResources resources = null)
		{
			var nodes = new List<MiniYamlNode> {
				Node("-Faction@yuri"),
				Node("Faction@6", Field("Name", "中国 / China"), Field("Icon", "china"), Field("Description", "共和国之辉 / Republic of China")) };
			// Source countries control both selectable entries and random selection.
			var countryTraits = new Dictionary<string, string> { ["america"] = "1", ["germany"] = "2", ["england"] = "3", ["france"] = "4", ["korea"] = "5", ["cuba"] = "6", ["libya"] = "7", ["iraq"] = "8", ["russia"] = "9" };
			var available = source.GetSection("Countries", true).Select(p => p.Value.Trim())
				.Where(Countries.ContainsKey)
				.Where(country => (Value(source.GetSection(country, true), "Multiplay") == null || Enabled(Value(source.GetSection(country, true), "Multiplay"))) &&
					!Enabled(Value(source.GetSection(country, true), "MultiplayPassive")))
				.Select(country => Countries[country]).ToHashSet(StringComparer.OrdinalIgnoreCase);
			foreach (var country in source.GetSection("Countries", true))
			{
				if (!Countries.TryGetValue(country.Value.Trim(), out var id) || !available.Contains(id)) continue;
				var section = source.GetSection(country.Value.Trim(), true);
				if (Value(section, "UIName") is not string label || resources?.Text?.TryResolve(label, out var title) != true) continue;
				var key = "Faction@" + countryTraits[id];
				var existing = nodes.FindIndex(n => n.Key == key);
				if (existing >= 0) nodes[existing] = Node(key, Field("Name", title), Field("Icon", id == "cuba" ? "china" : id), Field("Description", "共和国之辉 / Republic of China"));
				else nodes.Add(Node(key, Field("Name", title), Field("Icon", id == "cuba" ? "china" : id)));
			}
			foreach (var country in countryTraits)
				if (!available.Contains(country.Key)) nodes.Add(Node("-Faction@" + country.Value));
			var allies = available.Where(country => new[] { "america", "germany", "england", "france", "korea" }.Contains(country)).ToArray();
			var soviets = available.Except(allies).ToArray();
			nodes.Add(Node("Faction@allies", Field("Selectable", allies.Length == 0 ? "False" : "True"), Field("RandomFactionMembers", string.Join(", ", allies))));
			nodes.Add(Node("Faction@soviets", Field("Selectable", soviets.Length == 0 ? "False" : "True"), Field("RandomFactionMembers", string.Join(", ", soviets))));
			nodes.Add(Node("Faction@random", Field("RandomFactionMembers", string.Join(", ", new[] { allies.Length != 0 ? "random-allies" : null, soviets.Length != 0 ? "random-soviets" : null }.Where(side => side != null)))));
			foreach (var suffix in new[] { "pcv", "lightyuri", "mediumyuri", "heavyyuri" }) nodes.Add(Node("-StartingUnits@" + suffix));
			var registered = Registered(source).ToHashSet(StringComparer.OrdinalIgnoreCase);
			foreach (var side in new[] { "allies", "soviets", "china" })
				foreach (var size in new[] { "none", "light", "medium", "heavy" })
				{
					var unit = side == "allies" ? "amcv" : side == "soviets" ? "smcv" : "cmcv";
					var infantry = side == "allies" ? "e1" : side == "soviets" ? "e2" : "pla";
					var tank = side == "allies" ? "mtnk" : side == "soviets" ? "htnk" : "ltnk";
					var supports = new List<string>();
					if (size != "none") supports.AddRange(Enumerable.Repeat(infantry, size == "light" ? 2 : size == "medium" ? 3 : 4));
					if (size is "medium" or "heavy") supports.AddRange(Enumerable.Repeat(tank, size == "medium" ? 1 : 2));
					if (size == "heavy") supports.Add(side == "china" ? "bggy" : side == "allies" ? "fv" : "htk");
					var suffix = size == "none" ? unit : size + side;
					nodes.Add(Node("StartingUnits@" + suffix, Field("Class", size), Field("ClassName", size == "none" ? "options-starting-units.mcv-only" : "options-starting-units." + size),
						Field("Factions", side == "china" ? "cuba" : side == "allies" ? "allies, america, germany, england, france, korea" : "soviets, libya, iraq, russia"),
						Field("BaseActor", ActorName(unit)), Field("BaseActorFacing", "896"), Field("SupportActors", string.Join(", ", supports.Where(registered.Contains).Select(ActorName)))));
				}
			return nodes;
		}
		public static IReadOnlyList<string> Apply(Map map, IniFile source, RepublicContentResources resources = null)
		{
			var report = new List<string> { "Republic mode: isolated source roster and technology; no Yuri roster inheritance." };
			var donors = Donors(source, map.Rules, report);
			var sourceActors = donors.ToDictionary(p => p.Key, p => map.Rules.Actors[p.Value]);
			var actors = new List<MiniYamlNode>();
			var player = new List<MiniYamlNode>();
			foreach (var baseline in map.Rules.Actors.Values.Where(a => a.HasTraitInfo<BuildableInfo>()))
				actors.Add(Node(baseline.Name, Node("Buildable", Field("Prerequisites", "~republic-base-disabled"))));
			foreach (var pair in donors)
			{
				var section = source.GetSection(pair.Key);
				var donor = map.Rules.Actors[pair.Value];
				var donorKey = resources?.BaselineActorKeys.TryGetValue(pair.Value, out var originalKey) == true ? originalKey : pair.Value;
				var nodes = LegacyMapRuleCompatibility.ConvertActorFromSource(donor, section, map.Rules, source, report, sourceActors).ToDictionary(n => n.Key, StringComparer.Ordinal);
				void Set(string trait, params MiniYamlNode[] fields)
				{
					var values = nodes.TryGetValue(trait, out var old) ? old.Value.Nodes.ToDictionary(n => n.Key) : new Dictionary<string, MiniYamlNode>();
					foreach (var field in fields) values[field.Key] = field;
					nodes[trait] = new MiniYamlNode(trait, new MiniYaml(null, values.Values));
				}
				nodes["Inherits"] = Field("Inherits", donorKey);
				foreach (var renderer in new[] { "RenderSprites", "RenderVoxels" })
					if (donor.TraitInfos<TraitInfo>().Any(t => t.GetType().Name == renderer + "Info")) Set(renderer, Field("Image", pair.Value));
				Set("Tooltip", Field("Name", Value(section, "Name") ?? pair.Key));
				if (resources != null) ApplyPresentation(map, section, donor, pair.Key, resources, Set);
				ApplyMechanics(map, source, section, donor, donors, nodes, Set);
				if (donor.HasTraitInfo<BuildableInfo>() || Value(section, "TechLevel") is string tech && tech != "-1")
				{
					var prerequisites = (Value(section, "Prerequisite") ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
					// The shipped GHra2 SEAL refers to CAPILE, but its China barracks is CAHAND.
					// Repair only this known typo and preserve genuinely unknown prerequisites.
					if (pair.Key == "ghost2" && !source.GetSection("CAPILE", true).Any() && donors.ContainsKey("cahand"))
					{
						if (prerequisites.Contains("CAPILE", StringComparer.OrdinalIgnoreCase))
							report?.Add("[GHOST2] Prerequisite CAPILE → CAHAND: repaired missing China barracks reference.");
						prerequisites = prerequisites.Select(name => name.Equals("CAPILE", StringComparison.OrdinalIgnoreCase) ? "CAHAND" : name).ToArray();
					}
					var requirements = prerequisites.Select(name => (IsProductionPrerequisite(source, name) ? "~" : "") + Prerequisite(name)).ToList();
					requirements.AddRange(donor.TraitInfoOrDefault<BuildableInfo>()?.Prerequisites.Where(p => p.StartsWith("~techlevel.", StringComparison.Ordinal) || p.StartsWith("~!superweapon-ban.", StringComparison.Ordinal)) ?? Enumerable.Empty<string>());
					var owners = (Value(section, "Owner") ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Where(Countries.ContainsKey).Select(n => Countries[n]).Distinct().ToArray();
					var guard = "republic-owner-" + pair.Key;
					requirements.Add("~" + guard);
					if (Value(section, "TechLevel") == "-1" || owners.Length == 0) requirements.Add("~republic-base-disabled");
					Set("Buildable", Field("Prerequisites", string.Join(", ", requirements)));
					if (Value(section, "BuildLimit") != null) Set("Buildable", Field("BuildLimit", LegacyMapRuleCompatibility.ParseNumber(section.Name, "BuildLimit", Value(section, "BuildLimit"), -1000, 1000).ToString()));
					if (!donor.HasTraitInfo<BuildableInfo>()) Set("Buildable", Field("Queue", "Building"), Field("BuildPaletteOrder", "100"));
					if (owners.Length != 0) player.Add(Node("ProvidesPrerequisite@Republic-" + pair.Key, Field("Prerequisite", guard), Field("Factions", string.Join(", ", owners))));
				}
				foreach (var prerequisite in donor.TraitInfos<ProvidesPrerequisiteInfo>()) nodes["-" + TraitName(prerequisite)] = Node("-" + TraitName(prerequisite));
				Set("ProvidesPrerequisite@RepublicIdentity", Field("Prerequisite", ActorName(pair.Key)));
				if (donor.HasTraitInfo<BuildingInfo>())
				{
					foreach (var prerequisite in donor.TraitInfos<ProvidesPrerequisiteInfo>().Select(p => p.Prerequisite).Where(p => new[] { "power", "refinery", "radar", "tech", "barracks", "factory" }.Contains(p)).Distinct())
						Set("ProvidesPrerequisite@Republic-" + prerequisite, Field("Prerequisite", "republic-" + prerequisite));
					foreach (var group in new[] { "Power", "Factory", "Barracks", "Radar", "Tech", "Proc" })
						if ((Value(source.GetSection("General", true), "Prerequisite" + group) ?? "").Split(',', StringSplitOptions.TrimEntries).Contains(pair.Key, StringComparer.OrdinalIgnoreCase))
							Set("ProvidesPrerequisite@RepublicSource-" + group, Field("Prerequisite", Prerequisite(group)));
				}
				if (Value(section, "DeploysInto") is string deploy) Set("Transforms", Field("IntoActor", ActorName(deploy)));
				if (Value(section, "UndeploysInto") is string undeploy) Set("Transforms", Field("IntoActor", ActorName(undeploy)));
				if (Value(section, "FreeUnit") is string free && donors.ContainsKey(free)) Set("FreeActor", Field("Actor", ActorName(free)));
				foreach (var freeTrait in donor.TraitInfos<FreeActorInfo>())
					if (Value(section, "FreeUnit") == null && donors.ContainsKey(freeTrait.Actor)) Set(TraitName(freeTrait), Field("Actor", ActorName(freeTrait.Actor)));
				ApplyParadrops(map, source, section, donor, donors, nodes);
				actors.Add(new MiniYamlNode(ActorName(pair.Key), new MiniYaml(null, new[] { Field("Inherits", donorKey) }.Concat(nodes.Values.Where(n => n.Key != "Inherits")))));
			}
			actors.Add(new MiniYamlNode("World", new MiniYaml(null, World(source, resources))));
			ApplyAi(map, source, donors, player);
			actors.Add(new MiniYamlNode("Player", new MiniYaml(null, player)));
			map.RuleDefinitions = (map.RuleDefinitions ?? new MiniYaml(null)).WithNodesAppended(actors);
			map.WeaponDefinitions = (map.WeaponDefinitions ?? new MiniYaml(null)).WithNodesAppended(LegacyMapRuleCompatibility.ConvertWeaponsFromSource(map.Rules, source, report, sourceActors)
				.Concat(LegacyMapRuleCompatibility.RepublicMissilePayloads(map.Rules, source, report))
				.Concat(LegacyMapRuleCompatibility.RepublicWeatherPayload(map.Rules, source, report)));
			if (resources != null) map.WeaponDefinitions = RepublicSoundProfile.WeaponSounds(map.WeaponDefinitions, source, resources.Sounds, resources.Exists);
			if (map.ActorDefinitions != null)
				map.ActorDefinitions = map.ActorDefinitions.Select(n => donors.ContainsKey(n.Value.Value ?? "")
					? n.WithValue(n.Value.WithValue(ActorName(n.Value.Value))) : n).ToArray();
			return report;
		}
	}
}
