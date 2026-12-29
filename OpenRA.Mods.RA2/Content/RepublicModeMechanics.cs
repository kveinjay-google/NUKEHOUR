using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Content
{
	public static partial class RepublicModeProfile
	{
		static bool Enabled(string value) => value != null && new[] { "yes", "true", "1" }.Contains(value.ToLowerInvariant());
		static string Number(IniSection source, string key, int min, int max) => LegacyMapRuleCompatibility.ParseNumber(source.Name, key, Value(source, key), min, max).ToString(CultureInfo.InvariantCulture);
		static string[] References(string value, Dictionary<string, string> donors, bool includeEquivalent = false) => value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
			.SelectMany(n => includeEquivalent ? donors.Where(p => p.Key.Equals(n, StringComparison.OrdinalIgnoreCase) || p.Value.Equals(n, StringComparison.OrdinalIgnoreCase)).Select(p => ActorName(p.Key)) : new[] { donors.ContainsKey(n) ? ActorName(n) : n.ToLowerInvariant() }).Distinct().ToArray();
		static void ApplyMechanics(Map map, IniFile rules, IniSection source, ActorInfo donor, Dictionary<string, string> donors, Dictionary<string, MiniYamlNode> nodes, Action<string, MiniYamlNode[]> set)
		{
			void Set(string trait, params MiniYamlNode[] fields) => set(trait, fields);
			void Remove(string trait) { nodes.Remove(trait); nodes["-" + trait] = Node("-" + trait); }
			foreach (var trait in donor.TraitInfos<TraitInfo>())
				foreach (var field in trait.GetType().GetFields().Where(f => f.GetCustomAttribute<ActorReferenceAttribute>() != null || (f.Name == "Actors" && trait is BaseSpawnerMasterInfo)))
				{
					var value = field.GetValue(trait);
					if (value is string text && donors.ContainsKey(text)) Set(TraitName(trait), Field(field.Name, ActorName(text)));
					else if (value is IEnumerable<string> array)
					{
						var references = (trait is RearmableInfo && field.Name == nameof(RearmableInfo.RearmActors))
							|| (trait is RepairableInfo && field.Name == nameof(RepairableInfo.RepairActors))
							? array.SelectMany(n => References(n, donors, true))
							: array.Select(n => donors.ContainsKey(n) ? ActorName(n) : n);
						Set(TraitName(trait), Field(field.Name, string.Join(", ", references.Distinct())));
					}
				}
			foreach (var prefix in new[] { "V3Rocket", "DMisl" })
			{
				var general = rules.GetSection("General", true);
				if (!string.Equals(Value(general, prefix + "Type"), source.Name, StringComparison.OrdinalIgnoreCase)) continue;
				foreach (var death in donor.TraitInfos<ExplodesForMasterInfo>().Where(t => t.InstanceName != "Airborne"))
				{
					var elite = death.InstanceName == "Elite";
					if (Value(general, prefix + (elite ? "EliteDamage" : "Damage")) == null) continue;
					var weapon = "legacy-custom-republic-" + prefix.ToLowerInvariant() + (elite ? "-elite" : "-normal");
					Set(TraitName(death), Field("Weapon", weapon), Field("EmptyWeapon", weapon));
				}
			}

			if (Enabled(Value(source, "UnitRepair")))
				foreach (var repair in donor.TraitInfos<RepairsUnitsInfo>())
				{
					var general = rules.GetSection("General", true);
					if (Value(general, "RepairStep") != null) Set(TraitName(repair), Field("HpPerStep", Number(general, "RepairStep", 1, 100000)));
					if (Value(general, "URepairRate") is string raw)
					{
						if (!decimal.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var minutes) || minutes <= 0 || minutes > 60)
							throw new System.IO.InvalidDataException("Republic URepairRate must be greater than zero and at most 60 minutes.");
						Set(TraitName(repair), Field("Interval", Math.Max(1, (int)decimal.Round(minutes * 1500, 0, MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture)));
					}
					if (Value(general, "RepairPercent") is string percent)
						Set(TraitName(repair), Field("ValuePercentage", LegacyMapRuleCompatibility.ParseNumber("General", "RepairPercent", percent.TrimEnd('%'), 0, 10000).ToString(CultureInfo.InvariantCulture)));
				}
			if (Enabled(Value(source, "Sensors")) && Value(source, "SensorsSight") != null)
				foreach (var sensor in donor.TraitInfos<DetectCloakedInfo>())
					Set(TraitName(sensor), Field("Range", Number(source, "SensorsSight", 0, 128) + "c0"));

			foreach (var weather in donor.TraitInfos<OpenRA.Mods.RA2.Traits.SupportPowers.WeatherControlSupportPowerInfo>())
			{
				var general = rules.GetSection("General", true);
				foreach (var pair in new[] { (source: "LightningDeferment", target: "Deferment"), (source: "LightningStormDuration", target: "Duration"), (source: "LightningHitDelay", target: "HitDelay"), (source: "LightningScatterDelay", target: "ScatterDelay") })
					if (Value(general, pair.source) is string frames)
						Set(TraitName(weather), Field(pair.target, Math.Max(1, (int)Math.Round(LegacyMapRuleCompatibility.ParseNumber("General", pair.source, frames, 0, 100000) * 25m / 15m, MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture)));
				if (Value(general, "LightningDamage") != null) Set(TraitName(weather), Field("Weapon", "legacy-custom-republic-lightning"));
				if (Value(general, "LightningCellSpread") is string spread)
				{
					var radius = 1024 * LegacyMapRuleCompatibility.ParseNumber("General", "LightningCellSpread", spread, 1, 64) / 2;
					Set(TraitName(weather), Field("OffsetsX", "-" + radius + ", " + radius), Field("OffsetsY", "-" + radius + ", " + radius));
				}
				var special = rules.GetSection(Value(source, "SuperWeapon") ?? "", true);
				if (Value(special, "RechargeTime") is string recharge)
				{
					if (!decimal.TryParse(recharge, NumberStyles.Float, CultureInfo.InvariantCulture, out var minutes) || minutes < 0 || minutes > 1000)
						throw new System.IO.InvalidDataException("Republic weather RechargeTime must be between zero and 1000 minutes.");
					Set(TraitName(weather), Field("ChargeInterval", decimal.Round(minutes * 1500, 0, MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture)));
				}
			}

			foreach (var prism in donor.TraitInfos<AttackPrismSupportedInfo>())
			{
				var general = rules.GetSection("General", true);
				var count = Value(general, "PrismSupportMax") == null ? prism.MaxSupporters
					: LegacyMapRuleCompatibility.ParseNumber("General", "PrismSupportMax", Value(general, "PrismSupportMax"), 0, 16);
				var modifier = Value(general, "PrismSupportModifier") == null ? 100
					: LegacyMapRuleCompatibility.ParseNumber("General", "PrismSupportModifier", Value(general, "PrismSupportModifier").TrimEnd('%'), 0, 10000);
				Set(TraitName(prism), Field("MaxSupporters", count.ToString(CultureInfo.InvariantCulture)));
				var primary = rules.GetSection(Value(source, "Primary") ?? "", true);
				if (Value(primary, "ROF") != null)
				{
					var frames = LegacyMapRuleCompatibility.ParseNumber(primary.Name, "ROF", Value(primary, "ROF"), 0, 100000);
					Set(TraitName(prism), Field("ReloadDelay", Math.Max(1, (int)Math.Round(frames * 25m / 15m, MidpointRounding.AwayFromZero)).ToString(CultureInfo.InvariantCulture)));
				}
				if (Value(general, "PrismSupportHeight") != null)
					Set(TraitName(prism), Field("ReceiverOffset", "0,0," + (4 * LegacyMapRuleCompatibility.ParseNumber("General", "PrismSupportHeight", Value(general, "PrismSupportHeight"), 0, 10000)).ToString(CultureInfo.InvariantCulture)));
				foreach (var buff in donor.TraitInfos<FirepowerMultiplierInfo>().Where(t => t.RequiresCondition?.Expression?.Contains(prism.BuffCondition, StringComparison.Ordinal) == true))
					Remove(TraitName(buff));
				for (var i = 1; i <= count; i++)
					Set("FirepowerMultiplier@RepublicPrism" + i,
						Field("Modifier", (100 + modifier * i).ToString(CultureInfo.InvariantCulture)),
						Field("RequiresCondition", prism.BuffCondition + (i == count ? " >= " : " == ") + i));
			}

			// A donor with a single barrel must not use the source elite weapon at every rank.
			if (donor.HasTraitInfo<GainsExperienceInfo>())
				foreach (var slot in new[] { "primary", "secondary" })
				{
					var normal = Value(source, slot);
					var elite = Value(source, "Elite" + slot);
					if (normal == null || elite == null || normal.Equals(elite, StringComparison.OrdinalIgnoreCase)
						|| !rules.GetSection(normal, true).Any() || !rules.GetSection(elite, true).Any()) continue;
					var normalBarrels = LegacyMapRuleCompatibility.WeaponArmaments(donor, slot).ToArray();
					if (normalBarrels.Length == 0 || donor.TraitInfos<ArmamentInfo>().Any(a =>
						LegacyMapRuleCompatibility.WeaponArmaments(donor, "elite" + slot).Contains(a) && !normalBarrels.Contains(a))) continue;
					foreach (var barrel in normalBarrels)
					{
						var condition = barrel.RequiresCondition?.Expression;
						string Ranked(string rank) => string.IsNullOrWhiteSpace(condition) ? rank : "(" + condition + ") && " + rank;
						Set(TraitName(barrel), Field("Weapon", "legacy-custom-" + normal.ToLowerInvariant()), Field("RequiresCondition", Ranked("!rank-elite")));
						var fields = LegacyMapRuleCompatibility.SerializeFields(barrel).Nodes
							.Where(n => n.Key != "Weapon" && n.Key != "RequiresCondition")
							.Concat(new[] { Field("Weapon", "legacy-custom-" + elite.ToLowerInvariant()), Field("RequiresCondition", Ranked("rank-elite")) }).ToArray();
						Set("Armament@RepublicElite-" + (barrel.InstanceName ?? slot), fields);
					}
				}

			// Every source prone multiplier needs a matching receiver on prone-capable infantry.
			foreach (var cover in donor.TraitInfos<TakeCoverInfo>())
			{
				var modifiers = rules.Sections.Where(section => Value(section, "ProneDamage") != null)
					.Select(section => LegacyMapRuleCompatibility.ParseNumber(section.Name, "ProneDamage", Value(section, "ProneDamage").TrimEnd('%'), 0, 10000))
					.Distinct().Select(percent => Field("LegacyProneDamage" + percent, percent.ToString(CultureInfo.InvariantCulture)));
				Set(TraitName(cover), new MiniYamlNode("DamageModifiers", new MiniYaml(null, modifiers)));
			}

			if (Enabled(Value(source, "ImmuneToPsionics")))
				foreach (var targetable in donor.TraitInfos<TargetableInfo>())
				{
					var targets = targetable.TargetTypes.ToArray();
					var remaining = targets.Where(t => t is not "MindControl" and not "MindControlBuilding").ToArray();
					if (remaining.Length == targets.Length) continue;
					if (remaining.Length == 0) Remove(TraitName(targetable));
					else Set(TraitName(targetable), Field("TargetTypes", string.Join(", ", remaining)));
				}
			if (Value(source, "ImmuneToRadiation") is string radiation)
			{
				if (Enabled(radiation)) Set("Targetable@RadiationImmunity", Field("TargetTypes", "ImmuneToRadiation"));
				else
					foreach (var targetable in donor.TraitInfos<TargetableInfo>().Where(t => t.TargetTypes.ToArray().Contains("ImmuneToRadiation")))
					{
						var targets = targetable.TargetTypes.ToArray().Where(t => t != "ImmuneToRadiation").ToArray();
						if (targets.Length == 0) Remove(TraitName(targetable));
						else Set(TraitName(targetable), Field("TargetTypes", string.Join(", ", targets)));
					}
			}

			if (Enabled(Value(source, "Gunner")) && donor.HasTraitInfo<CargoInfo>())
			{
				ApplyGunner(source, rules, donor, donors, Set, Remove);
			}
			if (Enabled(Value(source, "Armory"))) Set("RepublicArmory", Field("Charges", Value(source, "Ammo") == null ? "6" : Number(source, "Ammo", 0, 64)));
			if (rules.GetSection("InfantryTypes", true).Any(p => p.Value.Equals(source.Name, StringComparison.OrdinalIgnoreCase))
				&& donor.HasTraitInfo<GainsExperienceInfo>() && !string.Equals(Value(source, "Trainable"), "no", StringComparison.OrdinalIgnoreCase)) Set("RepublicArmoryTraining");

			if (donor.HasTraitInfo<GainsExperienceInfo>())
			{
				var general = rules.GetSection("General", true);
				var bonuses = new[]
				{
					(ability: "FIREPOWER", trait: "FirepowerMultiplier", key: "VeteranCombat", fallback: 1.1m),
					(ability: "STRONGER", trait: "DamageMultiplier", key: "VeteranArmor", fallback: 1.5m),
					(ability: "FASTER", trait: "SpeedMultiplier", key: "VeteranSpeed", fallback: 1.2m),
					(ability: "ROF", trait: "ReloadDelayMultiplier", key: "VeteranROF", fallback: 0.6m),
					(ability: "SIGHT", trait: "RevealsShroudMultiplier", key: "VeteranSight", fallback: 1.2m)
				};
				foreach (var rank in new[] { "VETERAN", "ELITE" })
				{
					var abilities = (Value(source, rank == "VETERAN" ? "VeteranAbilities" : "EliteAbilities") ?? "")
						.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
					foreach (var bonus in bonuses)
					{
						var name = bonus.trait + "@" + rank;
						if (!abilities.Contains(bonus.ability, StringComparer.OrdinalIgnoreCase))
						{
							if (donor.TraitInfos<TraitInfo>().Any(t => TraitName(t) == name)) Remove(name);
							continue;
						}
						var raw = Value(general, bonus.key);
						var multiplier = bonus.fallback;
						if (raw != null && (!decimal.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out multiplier) || multiplier <= 0 || multiplier > 100))
							throw new System.IO.InvalidDataException("Republic " + bonus.key + " must be greater than zero and at most 100.");
						// Armor is a strength divisor, while the engine expects damage received.
						var percent = bonus.ability == "STRONGER" ? 100 / multiplier : 100 * multiplier;
						Set(name, Field("Modifier", decimal.Round(percent, 0, MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture)),
							Field("RequiresCondition", rank == "VETERAN" ? "rank-veteran && !rank-elite" : "rank-elite"));
					}
				}
			}

			var selfHealing = Enabled(Value(source, "SelfHealing"));
			var veteranHealing = (Value(source, "VeteranAbilities") ?? "").Split(',', StringSplitOptions.TrimEntries).Contains("SELF_HEAL", StringComparer.OrdinalIgnoreCase);
			var eliteHealing = (Value(source, "EliteAbilities") ?? "").Split(',', StringSplitOptions.TrimEntries).Contains("SELF_HEAL", StringComparer.OrdinalIgnoreCase);
			// Source self-healing restores one HP per RepairRate minutes and has no damage cooldown.
			foreach (var healing in donor.TraitInfos<TraitInfo>().Where(t => t.GetType().Name == "ChangesHealthInfo" && t.InstanceName == "ELITE")) Remove(TraitName(healing));
			if (selfHealing || veteranHealing || eliteHealing)
			{
				var rawRate = Value(rules.GetSection("General", true), "RepairRate") ?? "0.016";
				if (!decimal.TryParse(rawRate, NumberStyles.Float, CultureInfo.InvariantCulture, out var rate) || rate <= 0 || rate > 60)
					throw new System.IO.InvalidDataException("Republic RepairRate must be greater than zero and at most 60 minutes.");
				var delay = Math.Max(1, checked((int)decimal.Round(rate * 60 * 25, 0, MidpointRounding.AwayFromZero)));
				Set("ChangesHealth@RepublicSource", Field("Step", "1"), Field("Delay", delay.ToString(CultureInfo.InvariantCulture)),
					Field("StartIfBelow", "100"), Field("DamageCooldown", "0"),
					Field("RequiresCondition", selfHealing ? "true" : veteranHealing ? eliteHealing ? "rank-veteran || rank-elite" : "rank-veteran && !rank-elite" : "rank-elite"));
			}

			if (Value(source, "Cost") != null && !donor.HasTraitInfo<ValuedInfo>()) Set("Valued", Field("Cost", Number(source, "Cost", 0, 100000000)));
			if (donor.HasTraitInfo<MobileInfo>() && (Value(source, "MovementZone") ?? "").StartsWith("Amphibious", StringComparison.OrdinalIgnoreCase)) Set("Mobile", Field("Locomotor", "amphibious"));
			var chronoMiner = Enabled(Value(source, "Teleporter")) || Enabled(Value(source, "ChronoMiner"));
			if (donor.HasTraitInfo<ChronoResourceDeliveryInfo>() && !chronoMiner) Remove("ChronoResourceDelivery");
			if (Value(source, "Ammo") != null)
				foreach (var pool in donor.TraitInfos<AmmoPoolInfo>()) Set(TraitName(pool), Field("Ammo", Number(source, "Ammo", 1, 64)));
			if (Value(source, "Storage") != null && donor.HasTraitInfo<StoresResourcesInfo>()) Set("StoresResources", Field("Capacity", Number(source, "Storage", 1, 100000)));
			if (Value(source, "Dock") is string docks && donor.HasTraitInfo<RearmableInfo>())
				Set("Rearmable", Field("RearmActors", string.Join(", ", References(docks, donors, true))));
			// GHra2 marks PLA as Teleporter despite its infantry locomotor; keep this rifleman walking.
			if (!source.Name.Equals("PLA", StringComparison.OrdinalIgnoreCase) && Enabled(Value(source, "Teleporter")) && donor.HasTraitInfo<MobileInfo>() && !donor.HasTraitInfo<HarvesterInfo>() && !donor.TraitInfos<TraitInfo>().Any(t => t.GetType().Name == "PortableChronoInfo"))
			{
				var chrono = map.Rules.Actors.TryGetValue("cleg", out var legionnaire) ? legionnaire.TraitInfos<TraitInfo>().FirstOrDefault(t => t.GetType().Name == "PortableChronoInfo") : null;
				if (chrono != null)
				{
					nodes["PortableChrono"] = new MiniYamlNode("PortableChrono", LegacyMapRuleCompatibility.SerializeFields(chrono));
					var general = rules.GetSection("General", true);
					Set("PortableChrono", Field("UseForNormalMove", "true"), Field("HasDistanceLimit", "false"), Field("ChargeCondition", "chrono-recharge"),
						Field("DistanceBasedCharge", Enabled(Value(general, "ChronoTrigger")) ? "true" : "false"),
						Field("ChronoDistanceFactor", Value(general, "ChronoDistanceFactor") == null ? "48" : Number(general, "ChronoDistanceFactor", 1, 100000)),
						Field("ChronoMinimumDelay", Value(general, "ChronoMinimumDelay") == null ? "16" : Number(general, "ChronoMinimumDelay", 0, 100000)));
					var pause = donor.TraitInfo<MobileInfo>().PauseOnCondition?.Expression;
					Set("Mobile", Field("PauseOnCondition", string.IsNullOrWhiteSpace(pause) ? "chrono-recharge" : "(" + pause + ") || chrono-recharge"));
				}
			}
			if (Value(source, "Trainable") is string trainable && !Enabled(trainable) && donor.HasTraitInfo<GainsExperienceInfo>()) Remove("GainsExperience");
			if (Value(source, "Spawns") is string spawned && Value(source, "SpawnsNumber") != null)
			{
				var count = LegacyMapRuleCompatibility.ParseNumber(source.Name, "SpawnsNumber", Value(source, "SpawnsNumber"), 1, 16);
				var actor = donors.ContainsKey(spawned) ? ActorName(spawned) : spawned.ToLowerInvariant();
				foreach (var parent in donor.TraitInfos<TraitInfo>().Where(t => t is BaseSpawnerParentInfo || t is BaseSpawnerMasterInfo))
				{
					Set(TraitName(parent), Field("Actors", string.Join(", ", Enumerable.Repeat(actor, count))));
					if (parent is CarrierParentInfo && Value(source, "SpawnReloadRate") != null)
					{
						var ticks = checked(LegacyMapRuleCompatibility.ParseNumber(source.Name, "SpawnReloadRate", Value(source, "SpawnReloadRate"), 1, 100000) * 25 / 15);
						Set(TraitName(parent), Field("RearmTicks", ticks.ToString(CultureInfo.InvariantCulture)));
					}
					if (Value(source, "SpawnRegenRate") != null)
					{
						var ticks = checked(LegacyMapRuleCompatibility.ParseNumber(source.Name, "SpawnRegenRate", Value(source, "SpawnRegenRate"), 1, 100000) * 25 / 15);
						Set(TraitName(parent), Field("RespawnTicks", ticks.ToString(CultureInfo.InvariantCulture)));
					}
				}
			}
		}
		static void ApplyAi(Map map, IniFile source, Dictionary<string, string> donors, List<MiniYamlNode> player)
		{
			if (!map.Rules.Actors.TryGetValue("player", out var info)) return;
			foreach (var trait in info.TraitInfos<TraitInfo>().Where(t => t.GetType().Name.EndsWith("BotModuleInfo", StringComparison.Ordinal)))
			{
				string[] Names(string name) => donors.Where(d => d.Key == name || d.Value == name).Select(d => ActorName(d.Key)).Distinct().ToArray();
				MiniYamlNode Rewrite(MiniYamlNode field)
				{
					if (field.Value.Nodes.Length != 0)
					{
						var entries = field.Value.Nodes.SelectMany(n => map.Rules.Actors.ContainsKey(n.Key) ? Names(n.Key).Select(key => new MiniYamlNode(key, n.Value)) : new[] { n }).GroupBy(n => n.Key).Select(g => g.First()).ToList();
						if (field.Key == "UnitsToBuild")
							foreach (var unit in donors.Where(d => map.Rules.Actors[d.Value].HasTraitInfo<BuildableInfo>() && !map.Rules.Actors[d.Value].HasTraitInfo<BuildingInfo>() && Value(source.GetSection(d.Key), "TechLevel") != "-1"))
								if (!entries.Any(n => n.Key == ActorName(unit.Key))) entries.Add(Field(ActorName(unit.Key), "10"));
						return field.WithValue(new MiniYaml(field.Value.Value, entries));
					}
					var values = field.Value.Value?.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
					if (values != null && values.Any(map.Rules.Actors.ContainsKey))
						return field.WithValue(new MiniYaml(string.Join(", ", values.SelectMany(v => map.Rules.Actors.ContainsKey(v) ? Names(v) : new[] { v }).Distinct())));
					return field;
				}
				player.Add(new MiniYamlNode(TraitName(trait), new MiniYaml(null, LegacyMapRuleCompatibility.SerializeFields(trait).Nodes.Select(Rewrite))));
			}
		}
	}
}
