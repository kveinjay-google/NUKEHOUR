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
		static IReadOnlyList<MiniYamlNode> ConvertActor(ActorInfo actor, IniSection section, Ruleset rules, Dictionary<string, string> weapons, List<string> report, IniFile file = null,
			List<MiniYamlNode> mapRules = null)
		{
			var result = new Overrides();
			foreach (var pair in section)
			{
				var key = pair.Key.ToLowerInvariant();
				var raw = pair.Value;
				var value = Clean(raw);
				if (key == "buildlimit" && value.Length == 0)
					continue;
				if (SourceEnablesProduction(actor, section) && key is "techlevel" or "owner" or "prerequisite" or "buildlimit")
				{
					Note(report, section, pair.Key, raw, "已用于本地图的隐藏单位生产权限和队列配置");
					continue;
				}
				bool Set(string trait, string field, string adapted)
				{
					var traits = Traits(actor, trait);
					if (traits.Length == 0)
					{
						if (trait != "Power" || !actor.HasTraitInfo<BuildingInfo>()) return false;
						result.Set("Power", field, adapted);
						Note(report, section, pair.Key, raw, $"地图局部添加建筑供电机制 {trait}.{field}={adapted}");
						return true;
					}
					foreach (var t in traits) result.Set(TraitKey(t), field, adapted);
					Note(report, section, pair.Key, raw, $"地图局部 {trait}.{field}={adapted}");
					return true;
				}
				bool Num(string trait, string field, int min, int max, decimal scale = 1) => value.Length == 0 || Set(trait, field,
					Scaled(section.Name, pair.Key, raw, min, max, scale).ToString(CultureInfo.InvariantCulture));
				var mapped = key switch
				{
					"strength" => Num("Health", "HP", 1, 100000),
					"cost" => Num("Valued", "Cost", 0, 100000000),
					"speed" => Num(Traits(actor, "Mobile").Length != 0 ? "Mobile" : "Aircraft", "Speed", 0, 100, 12),
					"power" => Num("Power", "Amount", -100000, 100000),
					"sight" => Set("RevealsShroud", "Range", Scaled(section.Name, pair.Key, raw, 0, 128, 1024).ToString(CultureInfo.InvariantCulture)),
					"armor" when new[] { "none", "flak", "plate", "light", "medium", "heavy", "wood", "steel", "concrete", "special_1", "special_2" }.Contains(value.ToLowerInvariant()) =>
						Set("Armor", "Type", value.ToLowerInvariant() switch { "none" => "None", "special_1" => "Drone", "special_2" => "Rocket", _ => char.ToUpperInvariant(value[0]) + value[1..].ToLowerInvariant() }),
					"buildlimit" => Set("Buildable", "BuildLimit", ParseBuildLimit(section.Name, raw).ToString(CultureInfo.InvariantCulture)),
					"producecashamount" => Num("CashTrickler", "Amount", 0, 1000000),
					"producecashdelay" => Num("CashTrickler", "Interval", 1, 100000, 25m / 15m),
					"producecashstartup" => Num("GivesCashOnCapture", "Amount", 0, 1000000),
					"spawnregenrate" => Num("MissileSpawnerMaster", "RespawnTicks", 1, 100000, 25m / 15m),
					"maxnumberoccupants" => Num("Garrisonable", "MaxWeight", 0, 64),
					"passengers" => Num("Cargo", "MaxWeight", 0, 64),
					"size" => Num("Passenger", "Weight", 1, 10000),
					"deathweapondamagemodifier" => Num("FireWarheadsOnDeath", "DamageModifier", 0, 100, 100),
					"points" => Num("GivesExperience", "Experience", 0, 100000),
					"rot" => Num(Traits(actor, "Mobile").Length != 0 ? "Mobile" : "Turreted", "TurnSpeed", 0, 100, 4),
					_ => false
				};
				if (mapped) continue;
				if (key == "carriescrate" || key == "istrain" &&
					(actor.HasTraitInfo<Traits.RetailCargoCrateInfo>() || section.Contains("CarriesCrate")))
				{
					var enabled = Boolean(section.Name, pair.Key, raw);
					result.Set("RetailCargoCrate", key == "carriescrate" ? "Enabled" : "IsTrain", enabled ? "true" : "false");
					Note(report, section, pair.Key, raw, "地图局部设置载具货物箱掉落");
					continue;
				}
				if (rules != null && actor.HasTraitInfo<BuildingInfo>() && new[] { "unitscostbonus", "aircraftcostbonus", "defensescostbonus", "infantrycostbonus", "buildingscostbonus" }.Contains(key))
					continue; // Reported by the conditional factory-price adapter.
				if (key == "factoryplant" && Boolean(section.Name, pair.Key, raw))
				{
					Note(report, section, pair.Key, raw, "工厂减价机制由对应 CostBonus 字段创建，保留当前生产队列");
					continue;
				}
				if (key == "prerequisite" && Traits(actor, "Buildable").Length != 0)
				{
					if (TryProductionPrerequisites(rules, value, out var requested, mapRules))
					{
						// Preserve mode/faction guards, but replace the old technological prerequisites.
						var guards = actor.TraitInfos<BuildableInfo>().First().Prerequisites.Where(p => p.StartsWith('~'));
						Set("Buildable", "Prerequisites", string.Join(", ", requested.Concat(guards).Distinct()));
						continue;
					}
				}
				if (key == "spysat" && Boolean(section.Name, pair.Key, raw))
				{
					result.Add("RevealsMap@LegacySatellite", new MiniYaml(null, new[] { new MiniYamlNode("RevealGeneratedShroud", "false") }));
					Note(report, section, pair.Key, raw, "地图局部添加卫星全图侦察，保留战争迷雾机制");
					continue;
				}
				if ((key == "primary" || key == "secondary" || key == "eliteprimary" || key == "elitesecondary") && weapons != null && weapons.ContainsKey(value))
				{
					var target = WeaponArmaments(actor, key).ToArray();
					if (target.Length > 0)
					{
						foreach (var armament in target) result.Set(TraitKey(armament), "Weapon", LegacyWeaponName(value));
						Note(report, section, pair.Key, raw, $"现有对应炮口使用地图局部武器 {LegacyWeaponName(value)}" + (key.StartsWith("elite", StringComparison.Ordinal) && !target.Any(a => a.InstanceName?.Contains("elite", StringComparison.OrdinalIgnoreCase) == true) ? "；兼容改写：当前单位没有独立精英炮口，此武器用于所有等级" : ""));
						continue;
					}
				}
				if (key == "deathweapon" && weapons != null && weapons.ContainsKey(value) && (Get(section, "Explodes") == null || Boolean(section.Name, "Explodes", Get(section, "Explodes"))))
				{
					var weaponName = LegacyWeaponName(value);
					if (!Set("FireWarheadsOnDeath", "Weapon", weaponName))
						result.Add("FireWarheadsOnDeath@LegacyExplosion", new MiniYaml(null, new[] { new MiniYamlNode("Weapon", weaponName), new MiniYamlNode("EmptyWeapon", weaponName) }));
					else Set("FireWarheadsOnDeath", "EmptyWeapon", weaponName);
					Note(report, section, pair.Key, raw, "单位死亡时执行地图局部爆炸武器 " + weaponName);
					continue;
				}
				if (key == "explodes" && Get(section, "DeathWeapon") is string death && weapons?.ContainsKey(Clean(death)) == true)
				{
					var enabled = Boolean(section.Name, pair.Key, raw);
					if (!enabled)
					{
						foreach (var trait in Traits(actor, "FireWarheadsOnDeath")) result.Add("-" + TraitKey(trait), new MiniYaml(null));
						result.Add("-FireWarheadsOnDeath@LegacyExplosion", new MiniYaml(null));
					}
					Note(report, section, pair.Key, raw, enabled ? "启用对应死亡爆炸武器" : "关闭死亡爆炸机制");
					continue;
				}
				if (key == "spawnsnumber" && rules != null && Get(section, "Spawns") is string spawn)
				{
					spawn = Clean(spawn).ToLowerInvariant();
					var count = ParseNumber(section.Name, pair.Key, raw, 0, 16);
					if (count == 0)
					{
						Note(report, section, pair.Key, raw, "兼容回退：当前导弹发射器要求至少一种编组单位，保留现有发射器容量");
						continue;
					}
					if (rules.Actors.ContainsKey(spawn) && Set("MissileSpawnerMaster", "Actors", string.Join(", ", Enumerable.Repeat(spawn, count)))) continue;
				}
				if (key == "spawns" && Get(section, "SpawnsNumber") != null && rules?.Actors.ContainsKey(value.ToLowerInvariant()) == true && Traits(actor, "MissileSpawnerMaster").Length != 0)
				{
					Note(report, section, pair.Key, raw, "与 SpawnsNumber 一起映射到当前导弹发射器编组");
					continue;
				}

				if (key == "superweapon" && rules != null && ConvertSuperweapon(rules, actor, value, result, file?.GetSection("General", true)))
				{
					Note(report, section, pair.Key, raw, "复制当前引擎对应支援能力到此建筑，使用当前充能和施放机制");
					continue;
				}
				if (key == "capturable" && actor.HasTraitInfo<BuildingInfo>())
				{
					var capturable = Boolean(section.Name, pair.Key, raw);
					if (!capturable)
						foreach (var trait in Traits(actor, "Capturable")) result.Add("-" + TraitKey(trait), new MiniYaml(null));
					else if (!actor.HasTraitInfo<CapturableInfo>())
						result.Set("Capturable", "Types", "building");
					Note(report, section, pair.Key, raw, capturable ? "允许工程师占领" : "地图局部移除工程师占领能力");
					continue;
				}
				if (key == "cratebeneath" && Boolean(section.Name, pair.Key, raw) && rules?.Actors.ContainsKey("crate") == true)
				{
					result.Add("SpawnActorOnDeath@LegacyCrate", new MiniYaml(null, new[] { new MiniYamlNode("Actor", "crate"), new MiniYamlNode("OwnerType", "InternalName"), new MiniYamlNode("InternalOwner", "Neutral") }));
					Note(report, section, pair.Key, raw, "摧毁后生成中立奖励箱");
					continue;
				}
				Note(report, section, pair.Key, raw, "兼容回退：此字段没有可安全替换的对应机制，保留该单位现有能力/显示/资源配置");
			}
			return result.Nodes();
		}

		static bool ConvertSuperweapon(Ruleset rules, ActorInfo actor, string source, Overrides result, IniSection general)
		{
			var trait = source.ToLowerInvariant() switch { "ironcurtainspecial" => "GrantExternalConditionPower", "chronospherespecial" => "ChronoshiftPower", "paradropspecial" => "ParatroopersPower", "nukespecial" => "NukePower", "lightningstormspecial" => "WeatherControlSupportPower", _ => null };
			var donorName = source.ToLowerInvariant() switch { "ironcurtainspecial" => "nairon", "chronospherespecial" => "gacsph", "paradropspecial" => "amradr", "nukespecial" => "namisl", "lightningstormspecial" => "gaweat", _ => null };
			if (trait == null || !rules.Actors.TryGetValue(donorName, out var donor)) return false;
			var power = Traits(donor, trait).FirstOrDefault();
			if (power == null) return false;
			var copied = SerializeFields(power);
			// A transferred power keeps its gameplay/effect settings, but the donor's
			// building-only activation animation does not exist on civilian recipients.
			if (trait == "GrantExternalConditionPower" && actor.Name != donorName)
				copied = new MiniYaml(null, copied.Nodes.Where(n => n.Key != "Sequence")
					.Append(new MiniYamlNode("Sequence", "idle")));
			if (trait == "ParatroopersPower")
			{
				var prefix = actor.Name.StartsWith("na", StringComparison.Ordinal) ? "Sov" : "Ally";
				var types = general == null ? null : Get(general, prefix + "ParaDropInf");
				var numbers = general == null ? null : Get(general, prefix + "ParaDropNum");
				var fields = copied.Nodes.ToDictionary(n => n.Key, StringComparer.Ordinal);
				fields["OrderName"] = new MiniYamlNode("OrderName", prefix == "Sov" ? "SovietParatroopers" : "AlliedParatroopers");
				if (types != null && numbers != null)
				{
					var units = Clean(types).Split(',', StringSplitOptions.TrimEntries).Select(t => t.ToLowerInvariant()).ToArray();
					var counts = Clean(numbers).Split(',').Select(c => ParseNumber("General", prefix + "ParaDropNum", c, 0, 64)).ToArray();
					if (units.Length == counts.Length && counts.Sum() <= 64 && units.All(u => rules.Actors.ContainsKey(u)))
						fields["DropItems"] = new MiniYamlNode("DropItems", string.Join(", ", units.SelectMany((u, i) => Enumerable.Repeat(u, counts[i]))));
				}
				copied = new MiniYaml(null, fields.Values);
			}
			// Reuse the donor's established trait instance so derived engine variants
			// can specialize it without acquiring a second duplicate power.
			result.Add(TraitKey(power), copied);
			return true;
		}
	}
}
