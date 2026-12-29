using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.Common.Traits;

namespace OpenRA.Mods.RA2.Content
{
	public static partial class RepublicModeProfile
	{
		static void ApplyParadrops(Map map, IniFile source, IniSection section, ActorInfo donor, Dictionary<string, string> donors, Dictionary<string, MiniYamlNode> nodes)
		{
			var special = Value(section, "SuperWeapon") ?? "";
			if (!special.Equals("ParaDropSpecial", StringComparison.OrdinalIgnoreCase) && !special.Equals("AmericanParaDropSpecial", StringComparison.OrdinalIgnoreCase)) return;
			var originalPowers = donor.TraitInfos<ParatroopersPowerInfo>().ToArray();
			foreach (var key in nodes.Keys.Where(k => k.StartsWith("ParatroopersPower", StringComparison.Ordinal)).ToArray()) nodes.Remove(key);
			foreach (var power in originalPowers) nodes["-" + TraitName(power)] = Node("-" + TraitName(power));
			var powers = originalPowers.Length == 0 ? map.Rules.Actors["amradr"].TraitInfos<ParatroopersPowerInfo>().ToArray() : originalPowers;
			var general = source.GetSection("General", true);
			foreach (var power in powers)
			{
				var prefix = special.Equals("AmericanParaDropSpecial", StringComparison.OrdinalIgnoreCase) ? "Amer" : power.OrderName.Contains("Soviet", StringComparison.OrdinalIgnoreCase) || section.Name.StartsWith("NA", StringComparison.OrdinalIgnoreCase) ? "Sov" : "Ally";
				var types = (Value(general, prefix + "ParaDropInf") ?? "E1").Split(',', StringSplitOptions.TrimEntries);
				var counts = (Value(general, prefix + "ParaDropNum") ?? "6").Split(',', StringSplitOptions.TrimEntries);
				if (types.Length != counts.Length) throw new System.IO.InvalidDataException("Republic paratrooper types/counts do not match.");
				var drops = new List<string>();
				for (var i = 0; i < types.Length; i++)
				{
					if (!donors.ContainsKey(types[i])) throw new System.IO.InvalidDataException("Unknown Republic paratrooper: " + types[i]);
					var count = LegacyMapRuleCompatibility.ParseNumber("General", prefix + "ParaDropNum", counts[i], 0, 64);
					if (drops.Count + count > 64) throw new System.IO.InvalidDataException("Republic paratrooper squad exceeds 64 units.");
					drops.AddRange(Enumerable.Repeat(ActorName(types[i]), count));
				}
				var fields = LegacyMapRuleCompatibility.SerializeFields(power).Nodes.ToDictionary(n => n.Key);
				fields["DropItems"] = Field("DropItems", string.Join(", ", drops));
				fields["UnitType"] = Field("UnitType", donors.ContainsKey(power.UnitType) ? ActorName(power.UnitType) : power.UnitType);
				fields["Prerequisites"] = Field("Prerequisites", string.Join(", ", power.Prerequisites.Select(p => p.Replace("techparadrops.", "republic-techparadrops."))));
				nodes["ParatroopersPower@Republic-" + prefix] = new MiniYamlNode("ParatroopersPower@Republic-" + prefix, new MiniYaml(null, fields.Values));
			}
			foreach (var prerequisite in donor.TraitInfos<ProvidesPrerequisiteInfo>().Where(p => p.Prerequisite?.StartsWith("techparadrops.", StringComparison.Ordinal) == true))
			{
				var fields = LegacyMapRuleCompatibility.SerializeFields(prerequisite).Nodes.Where(n => n.Key != "Prerequisite").Append(Field("Prerequisite", "republic-" + prerequisite.Prerequisite));
				nodes["ProvidesPrerequisite@Republic-" + prerequisite.InstanceName] = new MiniYamlNode("ProvidesPrerequisite@Republic-" + prerequisite.InstanceName, new MiniYaml(null, fields));
			}
		}
	}
}
