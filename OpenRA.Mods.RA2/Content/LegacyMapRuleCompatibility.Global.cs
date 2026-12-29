using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.Common.Traits;

namespace OpenRA.Mods.RA2.Content
{
	public static partial class LegacyMapRuleCompatibility
	{
		static void ConvertGeneral(Ruleset rules, IniSection section, List<MiniYamlNode> output, List<string> report)
		{
			var handled = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (var config in new[] { ("Amer", "AmericanParatroopers"), ("Ally", "AlliedParatroopers"), ("Sov", "SovietParatroopers") })
			{
				var typeField = config.Item1 + "ParaDropInf";
				var countField = config.Item1 + "ParaDropNum";
				var types = Get(section, typeField);
				var counts = Get(section, countField);
				if (types == null && counts == null) continue;
				var powerActors = rules.Actors.Values.Select(a => (Actor: a, Powers: a.TraitInfos<ParatroopersPowerInfo>().Where(p => p.OrderName == config.Item2).ToArray())).Where(a => a.Powers.Length != 0).ToArray();
				var defaultItems = powerActors.FirstOrDefault().Powers?.FirstOrDefault()?.DropItems;
				var typeList = types == null ? new[] { defaultItems?.FirstOrDefault() ?? (config.Item1 == "Sov" ? "e2" : "e1") } : Clean(types).Split(',', StringSplitOptions.TrimEntries).Select(t => t.ToLowerInvariant()).ToArray();
				var countList = counts == null ? new[] { defaultItems?.Length ?? 6 } : Clean(counts).Split(',').Select(c => ParseNumber(section.Name, countField, c, 0, 64)).ToArray();
				if (powerActors.Length == 0 || typeList.Length != countList.Length || countList.Sum() > 64 || typeList.Any(t => !rules.Actors.ContainsKey(t)))
				{
					if (types != null) Note(report, section, typeField, types, "兼容回退：单位列表未知或与数量不匹配，保留现有空降编组");
					if (counts != null) Note(report, section, countField, counts, "兼容回退：编组数量不匹配或总数超过64，保留现有空降编组");
				}
				else
				{
					var items = string.Join(", ", typeList.SelectMany((t, i) => Enumerable.Repeat(t, countList[i])));
					foreach (var entry in powerActors)
					{
						var actorOverrides = new Overrides();
						foreach (var power in entry.Powers) actorOverrides.Set(TraitKey(power), "DropItems", items);
						AddRule(output, new MiniYamlNode(entry.Actor.Name, new MiniYaml(null, actorOverrides.Nodes())));
					}
					if (types != null) Note(report, section, typeField, types, $"{config.Item2} 空降单位列表；对应能力数 {powerActors.Sum(a => a.Powers.Length)}");
					if (counts != null) Note(report, section, countField, counts, $"{config.Item2} 空降总人数 {countList.Sum()}，每次最多64人");
				}
				handled.Add(typeField); handled.Add(countField);
			}
			handled.Add("CrateRadius");
			if (Get(section, "AIMinorSuperReadyPercent") is string readyPercent)
			{
				handled.Add("AIMinorSuperReadyPercent");
				Note(report, section, "AIMinorSuperReadyPercent", readyPercent, "由地图 AI 触发条件 5/6 读取");
			}

			foreach (var pair in section.Where(p => !handled.Contains(p.Key))) Note(report, section, pair.Key, pair.Value, "兼容回退：保留现有工程师/幸存者及全局行为配置");
		}

		static void ConvertCrateRadius(Ruleset rules, IniSection section, List<MiniYamlNode> output, List<string> report)
		{
			const string crateRadius = "CrateRadius";
			if (Get(section, crateRadius) is string rawRadius)
			{
				if (rules.Actors.TryGetValue("crate", out var crate) &&
					decimal.TryParse(Clean(rawRadius), NumberStyles.Float, CultureInfo.InvariantCulture, out var cells) &&
					cells >= 0 && cells <= int.MaxValue / 1024m)
				{
					// Retail truncates the INI distance to whole leptons (256 per cell).
					var range = new WDist((int)(cells * 256) * 4);
					var actorOverrides = new Overrides();
					foreach (var action in crate.TraitInfos<CrateActionInfo>())
					{
						var key = TraitKey(action);
						switch (key)
						{
							case "Ra2ScriptedCrateAction@cloak":
								actorOverrides.Set(key, "CloakRadius", range.ToString());
								break;
							case "GrantExternalConditionCrateAction@armor":
							case "GrantExternalConditionCrateAction@firepower":
							case "GrantExternalConditionCrateAction@speed":
							case "LevelUpCrateAction":
								actorOverrides.Set(key, "Range", range.ToString());
								break;
						}
					}

					if (actorOverrides.Nodes().Count > 0)
					{
						AddRule(output, new MiniYamlNode(crate.Name, new MiniYaml(null, actorOverrides.Nodes())));
						Note(report, section, crateRadius, rawRadius, $"范围型奖励箱作用半径={range}");
					}
				}
				else
					Note(report, section, crateRadius, rawRadius, "保留当前范围型奖励箱作用半径");
			}
		}

		static void ConvertCratePopulation(Ruleset rules, IniSection section, List<MiniYamlNode> output, List<string> report)
		{
			var spawner = rules.Actors.TryGetValue("world", out var world) ? world.TraitInfoOrDefault<CrateSpawnerInfo>() : null;
			var overrides = new Overrides();
			foreach (var pair in section)
			{
				var field = pair.Key.ToLowerInvariant() switch
				{
					"crateminimum" => "Minimum",
					"cratemaximum" => "Maximum",
					_ => null,
				};
				if (pair.Key.Equals("CrateRegen", StringComparison.OrdinalIgnoreCase) && spawner?.InitialCratesPerHuman == true &&
					float.TryParse(Clean(pair.Value), NumberStyles.Float, CultureInfo.InvariantCulture, out var regen) &&
					float.IsFinite(regen) && regen >= 0)
				{
					overrides.Set(TraitKey(spawner), "RetailCrateRegen", regen.ToString(CultureInfo.InvariantCulture));
					Note(report, section, pair.Key, pair.Value, $"随机箱存续时间参数 CrateRegen={regen}");
				}
				else if (field != null && spawner?.InitialCratesPerHuman == true &&
					int.TryParse(Clean(pair.Value), NumberStyles.Integer, CultureInfo.InvariantCulture, out var count))
				{
					overrides.Set(TraitKey(spawner), field, count.ToString(CultureInfo.InvariantCulture));
					Note(report, section, pair.Key, pair.Value, $"开局随机箱数量限制 {field}={count}");
				}
				else if (!pair.Key.Equals("CrateRadius", StringComparison.OrdinalIgnoreCase))
					Note(report, section, pair.Key, pair.Value, "兼容回退：保留当前奖励箱规则");
			}

			if (overrides.Nodes().Count != 0)
				AddRule(output, new MiniYamlNode("World", new MiniYaml(null, overrides.Nodes())));
		}

		static void ConvertPowerups(Ruleset rules, IniSection section, List<MiniYamlNode> output, List<string> report)
		{
			if (!rules.Actors.TryGetValue("crate", out var crate))
			{
				foreach (var pair in section) Note(report, section, pair.Key, pair.Value, "兼容回退：当前规则没有奖励箱对象");
				return;
			}
			var result = new Overrides();
			var supported = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
			{
				["Money"] = "GiveCashCrateAction", ["Reveal"] = "Ra2RevealMapCrateAction", ["Veteran"] = "LevelUpCrateAction", ["HealBase"] = "Ra2HealBaseCrateAction", ["Unit"] = "Ra2UnitCrateAction",
				["Tiberium"] = "Ra2ScriptedCrateAction@ore",
				["Napalm"] = "Ra2ScriptedCrateAction@napalm",
				["Armor"] = "GrantExternalConditionCrateAction@armor", ["Firepower"] = "GrantExternalConditionCrateAction@firepower", ["Speed"] = "GrantExternalConditionCrateAction@speed"
			};
			foreach (var pair in section)
			{
				var parts = Clean(pair.Value).Split(',', StringSplitOptions.TrimEntries);
				var shares = ParseNumber(section.Name, pair.Key, parts[0], 0, 10000);
				if (!supported.TryGetValue(pair.Key, out var action) || !crate.TraitInfos<OpenRA.Traits.TraitInfo>().Any(t => TraitKey(t) == action))
				{
					Note(report, section, pair.Key, pair.Value, $"兼容改写：此奖励没有等效执行机制，权重 {shares} 转为金钱奖励，避免虚假超武/效果");
					var cash = result.Nodes().FirstOrDefault(n => n.Key == "GiveCashCrateAction")?.Value.Nodes.FirstOrDefault(n => n.Key == "SelectionShares")?.Value.Value;
					var originalCash = Get(section, "Money");
					var baseShares = cash == null ? (originalCash == null ? 20 : ParseNumber(section.Name, "Money", Clean(originalCash).Split(',')[0], 0, 10000)) : int.Parse(cash, CultureInfo.InvariantCulture);
					result.Set("GiveCashCrateAction", "SelectionShares", checked(baseShares + shares).ToString(CultureInfo.InvariantCulture));
					continue;
				}
				// Money may have already absorbed unsupported rewards; preserve that sum.
				if (!pair.Key.Equals("Money", StringComparison.OrdinalIgnoreCase) || !result.Nodes().Any(n => n.Key == action)) result.Set(action, "SelectionShares", shares.ToString(CultureInfo.InvariantCulture));
				if (parts.Length > 2)
				{
					var allowed = parts[2].Equals("yes", StringComparison.OrdinalIgnoreCase);
					if (allowed || parts[2].Equals("no", StringComparison.OrdinalIgnoreCase))
					{
						foreach (var reward in crate.TraitInfos<CrateActionInfo>().Select(TraitKey)
							.Where(key => key == action || (pair.Key.Equals("Unit", StringComparison.OrdinalIgnoreCase) &&
								key.StartsWith(action + "@", StringComparison.Ordinal))))
							result.Set(reward, "WaterFallbackReward", allowed ? "" : "cash");
					}
				}

				if (parts.Length > 3 && pair.Key.Equals("Money", StringComparison.OrdinalIgnoreCase)) result.Set(action, "Amount", ParseNumber(section.Name, pair.Key, parts[3], 0, 1000000).ToString(CultureInfo.InvariantCulture));
				else if (parts.Length > 3 && pair.Key.Equals("Veteran", StringComparison.OrdinalIgnoreCase)) result.Set(action, "Levels", ParseNumber(section.Name, pair.Key, parts[3], 0, 3).ToString(CultureInfo.InvariantCulture));
				else if (parts.Length > 3 && new[] { "Armor", "Firepower", "Speed" }.Contains(pair.Key, StringComparer.OrdinalIgnoreCase))
				{
					var multiplier = Scaled(section.Name, pair.Key, parts[3], .01m, 100, 100);
					if (pair.Key.Equals("Armor", StringComparison.OrdinalIgnoreCase)) multiplier = Math.Max(1, (int)decimal.Round(10000m / multiplier));
					var trait = pair.Key.Equals("Armor", StringComparison.OrdinalIgnoreCase) ? "DamageMultiplier" : pair.Key.Equals("Speed", StringComparison.OrdinalIgnoreCase) ? "SpeedMultiplier" : "FirepowerMultiplier";
					foreach (var actor in rules.Actors.Values)
					{
						var modifiers = actor.TraitInfos<OpenRA.Traits.TraitInfo>().Where(t => t.GetType().Name == trait + "Info" && t.InstanceName == "CRATES").ToArray();
						if (modifiers.Length == 0) continue;
						var adjusted = new Overrides();
						foreach (var modifier in modifiers) adjusted.Set(TraitKey(modifier), "Modifier", multiplier.ToString(CultureInfo.InvariantCulture));
						AddRule(output, new MiniYamlNode(actor.Name, new MiniYaml(null, adjusted.Nodes())));
					}
				}
				Note(report, section, pair.Key, pair.Value, $"地图奖励箱 {action} 权重={shares}；参数映射到现有奖励机制；动画/音效及作用范围保留当前资源");
			}
			AddRule(output, new MiniYamlNode("crate", new MiniYaml(null, result.Nodes())));
		}
		static void ConvertFactoryBonuses(Ruleset rules, ActorInfo factory, IniSection section, List<MiniYamlNode> output, List<string> report)
		{
			if (!factory.HasTraitInfo<BuildingInfo>()) return;
			var fields = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
			{
				["UnitsCostBonus"] = new[] { "Vehicle", "Ship" }, ["AircraftCostBonus"] = new[] { "Aircraft" },
				["DefensesCostBonus"] = new[] { "Defense" }, ["InfantryCostBonus"] = new[] { "Infantry" }, ["BuildingsCostBonus"] = new[] { "Building", "Support" }
			};
			var bonuses = section.Where(p => fields.ContainsKey(p.Key)).ToArray();
			var prerequisite = "legacy-factory-" + factory.Name;
			if (Get(section, "FactoryPlant") is string enabled && !Boolean(section.Name, "FactoryPlant", enabled))
			{
				// A native factory now has this provider even without imported bonus fields.
				// Revoke it so FactoryPlant=no cannot leave the inherited discount active.
				if (factory.TraitInfos<ProvidesPrerequisiteInfo>().Any(p => p.Prerequisite == prerequisite))
					AddRule(output, new MiniYamlNode(factory.Name, new MiniYaml(null,
						new[] { new MiniYamlNode("-ProvidesPrerequisite@LegacyFactory", (string)null) })));
				foreach (var pair in bonuses) Note(report, section, pair.Key, pair.Value, "FactoryPlant=no，此减价被明确关闭；保留现有价格");
				return;
			}
			if (bonuses.Length == 0) return;
			AddRule(output, new MiniYamlNode(factory.Name, new MiniYaml(null, new[] { new MiniYamlNode("ProvidesPrerequisite@LegacyFactory", new MiniYaml(null,
				new[] { new MiniYamlNode("Prerequisite", prerequisite), new MiniYamlNode("RequiresCondition", "!build-incomplete && !lowpower") })) })));
			foreach (var bonus in bonuses)
			{
				var percent = Scaled(section.Name, bonus.Key, bonus.Value, .01m, 100, 100);
				var queues = fields[bonus.Key];
				var count = 0;
				foreach (var actor in rules.Actors.Values)
				{
					if (!actor.TraitInfos<BuildableInfo>().Any(b => b.Queue.Overlaps(queues))) continue;
					AddRule(output, new MiniYamlNode(actor.Name, new MiniYaml(null, new[] { new MiniYamlNode("ProductionCostMultiplier@LegacyFactory" + factory.Name + bonus.Key,
						new MiniYaml(null, new[] { new MiniYamlNode("Multiplier", percent.ToString(CultureInfo.InvariantCulture)), new MiniYamlNode("Prerequisites", prerequisite), new MiniYamlNode("Queue", string.Join(", ", queues)) })) })));
					count++;
				}
				Note(report, section, bonus.Key, bonus.Value, $"拥有正常供电的 {factory.Name} 时，{string.Join("/", queues)} 队列价格为 {percent}%；对应可建造对象 {count}");
			}
		}

	}
}
