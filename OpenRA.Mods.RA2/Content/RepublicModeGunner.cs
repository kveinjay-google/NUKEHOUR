using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Content
{
	public static partial class RepublicModeProfile
	{
		static void ApplyGunner(IniSection source, IniFile rules, ActorInfo donor, Dictionary<string, string> donors,
			Action<string, MiniYamlNode[]> set, Action<string> remove)
		{
			var modes = new[] { "", "ifv-repair", "ifv-mg", "ifv-flak", "ifv-hero", "ifv-sniper", "ifv-tesla",
				"ifv-demo", "ifv-psi", "ifv-deso", "ifv-chrono", "ifv-terror", "ifv-cow" };
			var slots = new[] { "primary", "repair", "mg", "flak", "hero", "sniper", "tesla", "demo", "psi", "desolator", "chrono", "terror", "cow" };
			var passengers = donors.Keys.Select(name => (name, mode: Value(rules.GetSection(name, true), "IFVMode")))
				.Where(p => int.TryParse(p.mode, out var mode) && mode > 0 && mode < modes.Length)
				.Select(p => Field(ActorName(p.name), modes[int.Parse(p.mode, CultureInfo.InvariantCulture)])).ToArray();
			set("Cargo", new[] { new MiniYamlNode("PassengerConditions", new MiniYaml(null,
				donor.TraitInfo<CargoInfo>().PassengerConditions.Keys.Select(name => new MiniYamlNode("-" + name, new MiniYaml(null))))) });
			set("RepublicGunner", new[] { new MiniYamlNode("PassengerConditions", new MiniYaml(null, passengers)) });

			// Keep the original chrome and target priorities, extending their mode exclusions.
			foreach (var trait in donor.TraitInfos<TraitInfo>().Where(t => t is not ArmamentInfo))
			{
				var condition = trait.GetType().GetField("RequiresCondition")?.GetValue(trait) as OpenRA.Support.VariableExpression;
				if (condition == null || !condition.Expression.Contains("ifv-demo", StringComparison.Ordinal)) continue;
				var expression = condition.Expression.Replace("!ifv-demo", "(!ifv-demo && !ifv-psi && !ifv-terror && !ifv-cow)", StringComparison.Ordinal);
				if (trait.GetType().Name == "WithVoxelTurretInfo" && trait.InstanceName == "hitech")
					expression += " || ifv-psi || ifv-terror || ifv-cow";
				set(TraitName(trait), new[] { Field("RequiresCondition", expression) });
			}
			foreach (var attack in donor.TraitInfos<AttackBaseInfo>())
				set(TraitName(attack), new[] { Field("Armaments", string.Join(", ", attack.Armaments.Append("republic-suicide").Distinct())) });
			foreach (var barrel in donor.TraitInfos<ArmamentInfo>()) remove(TraitName(barrel));
			var noPassenger = string.Join(" && ", modes.Skip(1).Select(mode => "!" + mode));
			for (var mode = 0; mode < modes.Length; mode++)
			{
				var normal = Value(source, "Weapon" + (mode + 1));
				if (normal == null || !rules.GetSection(normal, true).Any()) continue;
				var elite = Value(source, "EliteWeapon" + (mode + 1)) ?? normal;
				var active = mode == 0 ? noPassenger : modes[mode];
				void Barrel(string suffix, string weapon, string condition)
				{
					var fields = new List<MiniYamlNode>
					{
						Field("Weapon", "legacy-custom-" + weapon.ToLowerInvariant()),
						Field("RequiresCondition", condition), Field("LocalOffset", "188,0,600"),
						Field("Name", mode is 7 or 11 ? "republic-suicide" : "primary")
					};
					if (mode == 1)
						fields.AddRange(new[] { Field("Cursor", "goldwrench"), Field("OutsideRangeCursor", "goldwrench"),
							Field("TargetRelationships", "Ally"), Field("ForceTargetRelationships", "None") });
					set("Armament@Republic-" + slots[mode] + suffix, fields.ToArray());
				}
				if (normal.Equals(elite, StringComparison.OrdinalIgnoreCase)) Barrel("", normal, active);
				else
				{
					Barrel("", normal, "(" + active + ") && !rank-elite");
					Barrel("-elite", elite, "(" + active + ") && rank-elite");
				}
			}
			// The source suicide weapon supplies the blast once, then destroys its transport.
			remove("FireWarheadsOnDeath@demo");
			set("FireWarheadsOnDeath", new[] { Field("RequiresCondition", "true") });
			set("GrantConditionOnAttack@RepublicSuicide", new[] { Field("Condition", "republic-suicide-fired"), Field("ArmamentNames", "republic-suicide") });
			set("KillsSelf@RepublicSuicide", new[] { Field("RequiresCondition", "republic-suicide-fired") });
			set("AutoTargetPriority@RepublicSpecial", new[] { Field("RequiresCondition", "ifv-demo || ifv-psi || ifv-terror || ifv-cow"),
				Field("ValidTargets", "Infantry, Vehicle, Water, Structure, Defense"), Field("InvalidTargets", "NoAutoTarget") });
		}
	}
}
