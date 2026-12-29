using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Content
{
	public sealed partial class ModManagement
	{
		public static bool IsRepublicRules(IniFile file) => file.Sections.Any(s => s.Name.Equals("CMCV", StringComparison.OrdinalIgnoreCase)) &&
			file.Sections.Any(s => s.Name.Equals("CACNST", StringComparison.OrdinalIgnoreCase));

		public static MiniYaml RepublicPreviewRules(IniFile source) => RepublicModeProfile.IsFullSource(source) ? RepublicModeProfile.Preview(source) : IsRepublicRules(source) ? new MiniYaml(null, new[] { new MiniYamlNode("World", new MiniYaml(null, RepublicWorldOverrides())) }) : null;
		static IReadOnlyList<MiniYamlNode> RepublicWorldOverrides()
		{
			var world = new List<MiniYamlNode> { new("Faction@6", new MiniYaml(null, new[] { new MiniYamlNode("Name", "faction-china-name"), new MiniYamlNode("Icon", "china"), new MiniYamlNode("Description", "Experimental adapted Republic of China tech tree") })) };
			foreach (var item in new[] { ("smcv", "none", "options-starting-units.mcv-only"), ("lightsoviets", "light", "options-starting-units.light"), ("mediumsoviets", "medium", "options-starting-units.medium"), ("heavysoviets", "heavy", "options-starting-units.heavy") })
			{
				world.Add(new MiniYamlNode("StartingUnits@" + item.Item1, new MiniYaml(null, new[] { new MiniYamlNode("Factions", "soviets, libya, iraq, russia") })));
				world.Add(new MiniYamlNode("StartingUnits@Republic" + item.Item1, new MiniYaml(null, new[] { new MiniYamlNode("Class", item.Item2), new MiniYamlNode("ClassName", item.Item3), new MiniYamlNode("Factions", "cuba"), new MiniYamlNode("BaseActor", "cmcv"), new MiniYamlNode("BaseActorFacing", "896") })));
			}
			return world;
		}

		// Creates real actors with baseline visuals and explicitly translated mechanics.
		// Caller must validate/reload the resulting map before publishing the mode.
		public static IReadOnlyList<string> AddRepublicOverlay(Map map, IniFile source)
		{
			if (!IsRepublicRules(source)) return Array.Empty<string>();
			var report = new List<string> { "Experimental Republic compatibility: China replaces Cuba; baseline donor visuals are used. Imported executable patches are never executed; this is not an exact original-engine implementation." };
			var sections = source.Sections.ToDictionary(s => s.Name.ToLowerInvariant());
			string Value(IniSection section, string key) => section.FirstOrDefault(p => p.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Value?.Split(';')[0].Trim();
			var registered = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (var section in source.Sections.Where(s => new[] { "vehicletypes", "infantrytypes", "buildingtypes", "aircrafttypes" }.Contains(s.Name.ToLowerInvariant())))
				foreach (var pair in section) registered.Add(pair.Value.Trim().ToLowerInvariant());
			var donors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["cmcv"] = "smcv", ["cacnst"] = "nacnst" };
			foreach (var name in registered.OrderBy(n => n, StringComparer.Ordinal))
			{
				if (map.Rules.Actors.ContainsKey(name) || !LegacyMapRuleCompatibility.IsCandidateSection(name) || !sections.TryGetValue(name, out var section)) continue;
				var image = Value(section, "Image")?.ToLowerInvariant();
				if (image == "gaspst") image = "gaspysat";
				if (image != null && map.Rules.Actors.ContainsKey(image)) donors[name] = image;
				else report.Add($"[{name}] no baseline image donor; new object remains unavailable.");
			}
			if (donors.Count > 128) throw new InvalidDataException("Republic overlay exceeds 128 new actors.");
			var actors = new List<MiniYamlNode>();
			foreach (var pair in donors.OrderBy(p => p.Key, StringComparer.Ordinal))
			{
				if (!sections.TryGetValue(pair.Key, out var section) || !map.Rules.Actors.TryGetValue(pair.Value, out var donor)) continue;
				var traits = LegacyMapRuleCompatibility.ConvertActorFromSource(donor, section, map.Rules, source, report).ToDictionary(n => n.Key, n => n, StringComparer.Ordinal);
				// The donor already includes generic source overrides. Do not remove an inherited trait twice.
				foreach (var removed in (map.RuleDefinitions == null ? Enumerable.Empty<MiniYamlNode>() : map.RuleDefinitions.Nodes.AsEnumerable()).Where(n => n.Key.Equals(pair.Value, StringComparison.OrdinalIgnoreCase)).SelectMany(n => n.Value.Nodes).Where(n => n.Key.StartsWith('-')))
					traits.Remove(removed.Key);
				void Set(string trait, params MiniYamlNode[] fields)
				{
					var existing = traits.TryGetValue(trait, out var node) ? node.Value.Nodes.ToDictionary(n => n.Key, n => n) : new Dictionary<string, MiniYamlNode>();
					foreach (var field in fields) existing[field.Key] = field;
					traits[trait] = new MiniYamlNode(trait, new MiniYaml(null, existing.Values));
				}
				MiniYamlNode Field(string key, string value) => new(key, value);
				traits["Inherits"] = new MiniYamlNode("Inherits", pair.Value);
				foreach (var renderer in new[] { "RenderSprites", "RenderVoxels" })
					if (donor.TraitInfos<TraitInfo>().Any(t => t.GetType().Name == renderer + "Info")) Set(renderer, Field("Image", pair.Value));
				Set("Tooltip", Field("Name", Value(section, "Name") ?? pair.Key));
				if (donor.HasTraitInfo<BuildableInfo>())
				{
					var requested = (Value(section, "Prerequisite") ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
						.Select(p => p.ToLowerInvariant() switch { "proc" => "refinery", "power" => "power", "tech" => "tech", "radar" => "radar", "barracks" => "barracks", "factory" => "factory", var p2 => p2 }).ToList();
					var known = map.Rules.Actors.Values.SelectMany(a => a.TraitInfos<ProvidesPrerequisiteInfo>().Select(p => p.Prerequisite ?? a.Name)).Concat(donors.Keys).ToHashSet(StringComparer.OrdinalIgnoreCase);
					foreach (var missing in requested.Where(p => !known.Contains(p)).ToArray()) { requested.Remove(missing); report.Add($"[{pair.Key}] unavailable prerequisite {missing} removed in compatibility mode."); }
					requested.Add("~structures.republic");
					if (Value(section, "TechLevel") == "-1") requested.Add("~disabled");
					Set("Buildable", Field("Prerequisites", string.Join(", ", requested)));
				}
				if (donor.HasTraitInfo<BuildingInfo>())
				{
					Set("ProvidesPrerequisite@RepublicIdentity", Field("Prerequisite", pair.Key));
					// Baseline units can use the new factories; donor queues and animations remain available.
					Set("ProvidesPrerequisite@RepublicDonor", Field("Prerequisite", pair.Value));
				}
				if (Value(section, "DeploysInto") is string deploy && donors.ContainsKey(deploy.ToLowerInvariant())) Set("Transforms", Field("IntoActor", deploy.ToLowerInvariant()));
				if (Value(section, "UndeploysInto") is string undeploy && (donors.ContainsKey(undeploy.ToLowerInvariant()) || map.Rules.Actors.ContainsKey(undeploy.ToLowerInvariant())))
				{
					Set("Transforms", Field("IntoActor", undeploy.ToLowerInvariant()), Field("DeployCursor", "undeploy"));
					if (Value(section, "TickTank") != null) report.Add($"[{pair.Key}] TickTank adapted as stationary deployable donor defense; deploy/undeploy works, original turret/movement behavior differs.");
				}
				if (pair.Key == "cacnst")
				{
					traits["-ProvidesPrerequisite@soviets"] = new MiniYamlNode("-ProvidesPrerequisite@soviets", new MiniYaml(null));
					Set("ProvidesPrerequisite@RepublicFaction", Field("Prerequisite", "structures.republic"));
					Set("Transforms", Field("IntoActor", "cmcv"));
				}
				if (Value(section, "FreeUnit") is string free && (donors.ContainsKey(free.ToLowerInvariant()) || map.Rules.Actors.ContainsKey(free.ToLowerInvariant())))
					if (donor.TraitInfos<TraitInfo>().Any(t => t.GetType().Name == "FreeActorInfo")) Set("FreeActor", Field("Actor", free.ToLowerInvariant()));
				actors.Add(new MiniYamlNode(pair.Key, new MiniYaml(null, traits.Values)));
				report.Add($"[{pair.Key}] created playable actor inheriting {pair.Value}; donor visuals/production mechanisms retained.");
			}
			foreach (var section in source.Sections)
				if (map.Rules.Actors.ContainsKey(section.Name.ToLowerInvariant()) && Value(section, "DeploysInto") is string target && donors.ContainsKey(target.ToLowerInvariant()))
					actors.Add(new MiniYamlNode(section.Name.ToLowerInvariant(), new MiniYaml(null, new[] { new MiniYamlNode("Transforms", new MiniYaml(null, new[] { new MiniYamlNode("IntoActor", target.ToLowerInvariant()) })) })));
			var world = RepublicWorldOverrides();
			actors.Add(new MiniYamlNode("World", new MiniYaml(null, world)));
			map.RuleDefinitions = (map.RuleDefinitions ?? new MiniYaml(null)).WithNodesAppended(actors);
			map.WeaponDefinitions = (map.WeaponDefinitions ?? new MiniYaml(null)).WithNodesAppended(LegacyMapRuleCompatibility.ConvertWeaponsFromSource(map.Rules, source, report));
			report.Add("Adaptation limits: native code, original custom art, deployed tick-tank movement and AI type lists are not fully reproduced; medium/heavy China starts currently use its MCV only. Validate generated map rules before enabling play.");
			return report;
		}
	}
}
