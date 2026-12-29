using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Missions;

namespace OpenRA.Mods.RA2.Content
{
	public static partial class LegacyMapRuleCompatibility
	{
		static readonly HashSet<string> SourceOnlyUnits = new(StringComparer.Ordinal){"stln","clnt","vlad","lunr"};
		static readonly Dictionary<string,string> SourceProductionFactions = new(StringComparer.OrdinalIgnoreCase)
		{
			{"Americans","america"},{"Alliance","korea"},{"French","france"},{"Germans","germany"},{"British","england"},
			{"Africans","libya"},{"Arabs","iraq"},{"Confederation","cuba"},{"Russians","russia"},{"YuriCountry","yuri"}
		};
		// The original Moon Patrol map lists these unregistered countries in its Owner mask.
		static readonly HashSet<string> UnregisteredRetailCountries = new(StringComparer.OrdinalIgnoreCase)
		{
			"China", "Italy", "Turkey", "Japan",
		};

		static bool TryProductionPrerequisites(Ruleset rules, string value, out string[] requested, List<MiniYamlNode> output = null)
		{
			requested = value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
				.Select(p => p.ToLowerInvariant() switch { "proc" => "refinery", var prerequisite => prerequisite }).ToArray();
			var known = rules == null ? new HashSet<string>() : rules.Actors.Values
				.SelectMany(a => a.TraitInfos<ProvidesPrerequisiteInfo>().Select(p => p.Prerequisite ?? a.Name))
				.ToHashSet(StringComparer.OrdinalIgnoreCase);
			if (requested.Length > 32)
				return false;

			var buildings = requested.Where(p => !known.Contains(p)).Distinct().ToArray();
			if (buildings.Length != 0 && (output == null || rules == null || buildings.Any(p =>
				!rules.Actors.TryGetValue(p, out var actor) || !actor.HasTraitInfo<BuildingInfo>())))
				return false;

			foreach (var building in buildings)
				AddRule(output, new MiniYamlNode(building, new MiniYaml(null, new[]
				{
					new MiniYamlNode("ProvidesPrerequisite@LegacyMapBuilding", new MiniYaml(null, new[]
					{
						new MiniYamlNode("Prerequisite", building),
					})),
				})));
			return true;
		}
		static bool SourceEnablesProduction(ActorInfo actor, IniSection section)
		{
			if(!SourceOnlyUnits.Contains(actor.Name)||actor.HasTraitInfo<BuildableInfo>()||Get(section,"TechLevel")==null)return false;
			// Retail rules use 11 for units above the normal tech ceiling, such as LUNR.
			var techLevel = ParseNumber(section.Name, "TechLevel", Get(section, "TechLevel"), -1, 11);
			return techLevel is >= 0 and <= 10;
		}

		static int ParseBuildLimit(string section, string raw) =>
			Math.Max(0, ParseNumber(section, "BuildLimit", raw, -1, 10000));

		static void ConvertSourceOnlyProduction(Map map, IniFile file, List<MiniYamlNode> output, List<string> report)
		{
			foreach(var name in SourceOnlyUnits.OrderBy(n=>n,StringComparer.Ordinal))
			{
				if(!map.Rules.Actors.TryGetValue(name,out var actor))continue;
				var section=file.GetSection(name,true);if(!SourceEnablesProduction(actor,section))continue;
				var owners=(Get(section,"Owner")??"").Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
				var houses = file.GetSection("Houses", true).Select(row => row.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
				var countries = file.GetSection("Countries", true).Select(row => row.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
				owners = owners.Where(n => !UnregisteredRetailCountries.Contains(n) || houses.Contains(n) ||
					countries.Contains(n) || file.GetSection(n, true).Any()).ToArray();
				if(owners.Length==0||owners.Any(n=>!SourceProductionFactions.ContainsKey(n)))
					throw new InvalidDataException($"[{name}] 可生产单位需要已适配的 Owner 国家列表。");
				var guard="legacy-map-owner-"+name;
				if (!TryProductionPrerequisites(map.Rules, Clean(Get(section,"Prerequisite") ?? ""), out var requested, output))
					throw new InvalidDataException($"[{name}] Prerequisite 包含未适配的前置条件，或超过32项。");
				var prerequisites = requested.Append("~" + guard).ToArray();
				var fields=new List<MiniYamlNode>{new("Queue",name=="vlad"?"Ship":"Infantry"),new("BuildAtProductionType",name=="vlad"?"Ship":"Infantry"),
					new("BuildPaletteOrder","900"),new("Prerequisites",string.Join(", ",prerequisites))};
				if (Get(section, "BuildLimit") is string limit && Clean(limit).Length != 0)
					fields.Add(new("BuildLimit", ParseBuildLimit(name, limit).ToString(CultureInfo.InvariantCulture)));
				AddRule(output,new MiniYamlNode(name,new MiniYaml(null,new[]{new MiniYamlNode("Buildable",new MiniYaml(null,fields))})));
				AddRule(output,new MiniYamlNode("Player",new MiniYaml(null,new[]{new MiniYamlNode("ProvidesPrerequisite@"+guard,new MiniYaml(null,new[]{
					new MiniYamlNode("Prerequisite",guard),new MiniYamlNode("Factions",string.Join(", ",owners.Select(n=>SourceProductionFactions[n]).Distinct()))}))})));
				Note(report,section,"TechLevel",Get(section,"TechLevel"),"原版隐藏单位按地图声明开放生产；队列、国家权限和前置条件仅作用于本地图");
			}
		}
	}
}
