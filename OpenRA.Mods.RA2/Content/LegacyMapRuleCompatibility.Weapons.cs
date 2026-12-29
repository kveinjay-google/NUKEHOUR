using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenRA.GameRules;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Warheads;

namespace OpenRA.Mods.RA2.Content
{
	public static partial class LegacyMapRuleCompatibility
	{
		static string LegacyWeaponName(string name) => "legacy-custom-" + name.ToLowerInvariant();
		internal static IEnumerable<ArmamentInfo> WeaponArmaments(ActorInfo actor, string field)
		{
			var secondary = field.Contains("secondary", StringComparison.Ordinal);
			var elite = field.StartsWith("elite", StringComparison.Ordinal);
			// Name defaults to primary even on anti-air and passenger-specific barrels.
			// Use the authored instance slot before falling back to an unnamed barrel.
			var armaments = actor.TraitInfos<ArmamentInfo>().Where(a =>
			{
				var slot = a.InstanceName?.ToLowerInvariant();
				if (secondary)
					return a.Name == "secondary" || a.Name == "support" ||
						a.Name.StartsWith("deployed", StringComparison.Ordinal) ||
						slot is "secondary" or "secondary-elite" or "second" or "second-elite" or "antiair" or "aa" or "aa-elite" or "support" or "asw" or "deployed" or "elite-deployed";
				return (a.Name == "primary" || a.Name.StartsWith("artillery", StringComparison.Ordinal)) &&
					(string.IsNullOrEmpty(slot) || slot is "primary" or "elite" or "primary-elite" or "temporal" or "temporalelite" or "torpedo" or "torpedo-elite" or "artillery" or "artilleryelite");
			}).ToArray();
			var ranked = armaments.Where(a => (a.InstanceName?.Contains("elite", StringComparison.OrdinalIgnoreCase) == true) == elite).ToArray();
			return elite && ranked.Length == 0 ? armaments : ranked;
		}
		static Dictionary<string, string> ResolveWeapons(Ruleset rules, IniFile file, IReadOnlyDictionary<string, ActorInfo> sourceActors = null)
		{
			var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			foreach (var section in file.Sections)
				if (rules.Weapons.ContainsKey(section.Name.ToLowerInvariant())) result[section.Name] = section.Name.ToLowerInvariant();
				else if (Get(section, "Damage") != null && Get(section, "Warhead") != null)
				{
					var derivative = rules.Weapons.Keys.Where(w => section.Name.StartsWith(w, StringComparison.OrdinalIgnoreCase) &&
						section.Name.Length > w.Length && section.Name[w.Length..].All(c => c is 'D' or 'd' or 'E' or 'e' or >= '0' and <= '9')).OrderByDescending(w => w.Length).FirstOrDefault();
					if (derivative != null) result[section.Name] = derivative;
				}
			foreach (var section in file.Sections)
			{
				ActorInfo actor;
				if (!(sourceActors?.TryGetValue(section.Name, out actor) ?? rules.Actors.TryGetValue(section.Name, out actor))) continue;
				foreach (var field in new[] { "Primary", "Secondary", "ElitePrimary", "EliteSecondary" })
				{
					var value = Get(section, field);
					if (value == null) continue;
					value = Clean(value);
					if (!IsCandidateSection(value) || !file.GetSection(value, true).Any()) continue;
					var baseWeapon = WeaponArmaments(actor, field.ToLowerInvariant()).FirstOrDefault()?.Weapon;
					// Exact engine identifiers take precedence; otherwise the referencing unit's
					// matching normal/elite barrel is the proven compatible template.
					if (rules.Weapons.ContainsKey(value.ToLowerInvariant())) result[value] = value.ToLowerInvariant();
					else if (baseWeapon != null && rules.Weapons.ContainsKey(baseWeapon.ToLowerInvariant()) && !result.ContainsKey(value)) result[value] = baseWeapon.ToLowerInvariant();
				}
			}
			// Republic passenger weapons absent from the base game's named weapon set.
			foreach (var binding in new[] { (source: "CRMindControl", template: "psiwave"), (source: "CowShot", template: "prismshot") })
				if (file.GetSection(binding.source, true).Any() && rules.Weapons.ContainsKey(binding.template))
					result[binding.source] = binding.template;
			if (result.Count > 2048) throw new System.IO.InvalidDataException("地图局部武器超过2048个，停止转换以控制内存和加载成本。");
			return result;
		}
		internal static IEnumerable<MiniYamlNode> RepublicMissilePayloads(Ruleset rules, IniFile file, List<string> report)
		{
			var general = file.GetSection("General", true);
			foreach (var pair in new[] { (prefix: "V3Rocket", template: "v3weapon", warhead: "V3WH"), (prefix: "DMisl", template: "dredweapon", warhead: "DMISLWH") })
				foreach (var elite in new[] { false, true })
				{
					var damage = Get(general, pair.prefix + (elite ? "EliteDamage" : "Damage"));
					if (damage == null) continue;
					var source = new IniSection("republic-" + pair.prefix.ToLowerInvariant() + (elite ? "-elite" : "-normal"));
					source.Add("Damage", damage);
					source.Add("Warhead", Get(general, pair.prefix + (elite ? "EliteWarhead" : "Warhead")) ?? pair.warhead);
					yield return ConvertWeapon(rules, file, source, pair.template + (elite ? "e" : ""), report);
				}
		}

		internal static IEnumerable<MiniYamlNode> RepublicWeatherPayload(Ruleset rules, IniFile file, List<string> report)
		{
			var general = file.GetSection("General", true);
			if (Get(general, "LightningDamage") == null) yield break;
			var source = new IniSection("republic-lightning");
			source.Add("Damage", Get(general, "LightningDamage"));
			source.Add("Warhead", Get(general, "LightningWarhead") ?? "IonWH");
			yield return ConvertWeapon(rules, file, source, "lightningstorm", report);
		}

		// FieldSaver handles engine scalar syntax. Dictionaries need nested YAML rather
		// than multiline scalar values; arbitrary source fields never enter this path.
		internal static MiniYaml SerializeFields(object instance)
		{
			var saved = FieldSaver.Save(instance);
			// Null fields must remain absent: empty expressions and arrays are not defaults.
			var nodes = saved.Nodes.Where(n =>
			{
				var value = instance.GetType().GetField(n.Key)?.GetValue(instance);
				return value != null && (value is string || n.Value.Value != string.Empty);
			}).Select(n =>
			{
				var field = instance.GetType().GetField(n.Key);
				var value = field?.GetValue(instance);
				if (value is OpenRA.Support.VariableExpression expression) return new MiniYamlNode(n.Key, expression.Expression);
				if (value is not IDictionary dictionary) return n;
				return new MiniYamlNode(n.Key, new MiniYaml(null, dictionary.Keys.Cast<object>().Select(key => new MiniYamlNode(FieldSaver.FormatValue(key), FieldSaver.FormatValue(dictionary[key])))));
			});
			return new MiniYaml(saved.Value, nodes);
		}
		static MiniYamlNode ConvertWeapon(Ruleset rules, IniFile file, IniSection section, string baseName, List<string> report)
		{
			var weapon = rules.Weapons[baseName];
			Note(report, section, "兼容武器模板", baseName, "从现有同名武器、单位对应炮口或已知武器的D/E数字变体复制；保留可执行投射物及命中机制");
			var fields = SerializeFields(weapon).Nodes.Where(n => n.Key != "Projectile" && n.Key != "Warheads").ToDictionary(n => n.Key, StringComparer.Ordinal);
			if (weapon.Projectile != null)
				fields["Projectile"] = new MiniYamlNode("Projectile", new MiniYaml(weapon.Projectile.GetType().Name[..^4], SerializeFields(weapon.Projectile).Nodes));
			var damage = Get(section, "Damage");
			var sourceWarhead = Get(section, "Warhead");
			var warheadSection = file.GetSection(sourceWarhead == null ? "" : Clean(sourceWarhead), true);
			for (var i = 0; i < weapon.Warheads.Count; i++)
			{
				var warhead = weapon.Warheads[i];
				var nodes = SerializeFields(warhead).Nodes.ToDictionary(n => n.Key, StringComparer.Ordinal);
				if (warhead is DamageWarhead)
				{
					if (damage != null) nodes["Damage"] = new MiniYamlNode("Damage", ParseNumber(section.Name, "Damage", damage, -100000, 100000).ToString(CultureInfo.InvariantCulture));
					if (Get(warheadSection, "ProneDamage") is string prone)
					{
						var percent = ParseNumber(warheadSection.Name, "ProneDamage", prone.Trim().TrimEnd('%'), 0, 10000);
						var types = ((DamageWarhead)warhead).DamageTypes.ToArray()
							.Where(t => !t.StartsWith("Prone", StringComparison.Ordinal) && !t.StartsWith("LegacyProneDamage", StringComparison.Ordinal))
							.Append("LegacyProneDamage" + percent);
						nodes["DamageTypes"] = new MiniYamlNode("DamageTypes", string.Join(", ", types));
					}
					var verses = Get(warheadSection, "Verses");
					if (verses != null)
					{
						var entries = verses.Split(',');
						var armor = new[] { "None", "Flak", "Plate", "Light", "Medium", "Heavy", "Wood", "Steel", "Concrete", "Drone", "Rocket" };
						if (entries.Length != armor.Length) throw new System.IO.InvalidDataException($"[{warheadSection.Name}] Verses：必须包含11种原版装甲倍率。");
						nodes["Versus"] = new MiniYamlNode("Versus", new MiniYaml(null, entries.Select((e, a) => new MiniYamlNode(armor[a], Scaled(warheadSection.Name, "Verses", e.Trim().TrimEnd('%'), 0, 10000, 1).ToString(CultureInfo.InvariantCulture)))));
						Note(report, warheadSection, "Verses", verses, $"武器 {section.Name} 的伤害弹头使用11种装甲倍率");
					}
					if (warhead is SpreadDamageWarhead && Get(warheadSection, "CellSpread") is string spread)
					{
						var radius = Scaled(warheadSection.Name, "CellSpread", spread, 0, 64, 1024);
						var percent = Get(warheadSection, "PercentAtMax");
						var edge = percent == null ? 0 : Scaled(warheadSection.Name, "PercentAtMax", percent, 0, 1, 100);
						nodes["Range"] = new MiniYamlNode("Range", $"0, {radius}, {radius + 1}");
						nodes["Falloff"] = new MiniYamlNode("Falloff", $"100, {edge}, 0");
						Note(report, warheadSection, "CellSpread", spread, $"范围伤害半径 {radius} 世界单位，边缘伤害 {edge}%，使用当前线性衰减");
					}
				}
				fields["Warhead@legacy" + i] = new MiniYamlNode("Warhead@legacy" + i, new MiniYaml(warhead.GetType().Name[..^7], nodes.Values));
			}
			foreach (var pair in section)
			{
				var key = pair.Key.ToLowerInvariant();
				string target = null, value = null;
				if (key == "rof") { target = "ReloadDelay"; value = Math.Max(1, Scaled(section.Name, pair.Key, pair.Value, 0, 100000, 25m / 15m)).ToString(CultureInfo.InvariantCulture); }
				else if (key == "range")
				{
					// Original weapons (notably ASWLauncher) use negative automatic/
					// special-targeting sentinels. Never scale or unsigned-convert them.
					if (decimal.TryParse(Clean(pair.Value), NumberStyles.Float, CultureInfo.InvariantCulture, out var sentinel) && sentinel is -1 or -2)
					{
						Note(report, section, pair.Key, pair.Value, $"兼容回退：旧武器特殊射程标志使用已验证模板 {baseName} 的射程 {weapon.Range.Length}，保留特殊目标机制");
						continue;
					}
					target = "Range"; value = Scaled(section.Name, pair.Key, pair.Value, 0, 128, 1024).ToString(CultureInfo.InvariantCulture);
				}
				else if (key == "minimumrange") { target = "MinRange"; value = Scaled(section.Name, pair.Key, pair.Value, 0, 128, 1024).ToString(CultureInfo.InvariantCulture); }
				else if (key == "burst") { target = "Burst"; value = ParseNumber(section.Name, pair.Key, pair.Value, 1, 64).ToString(CultureInfo.InvariantCulture); fields["BurstDelays"] = new MiniYamlNode("BurstDelays", "5"); }
				if (target != null) { fields[target] = new MiniYamlNode(target, value); Note(report, section, pair.Key, pair.Value, $"地图局部武器 {target}={value}"); }
				else if (key == "damage" && weapon.Warheads.Any(w => w is DamageWarhead)) Note(report, section, pair.Key, pair.Value, "原版伤害值直接写入当前对应伤害弹头");
				else if (key == "warhead" && warheadSection.Any()) Note(report, section, pair.Key, pair.Value, "使用对应弹头的装甲倍率/扩散范围；保留当前命中效果及目标限制");
				else Note(report, section, pair.Key, pair.Value, $"兼容回退：保留已验证武器模板 {baseName} 的投射物、目标限制或特效");
			}
			if (section.Name.Equals("CRMindControl", StringComparison.OrdinalIgnoreCase)
				&& string.Equals(Clean(Get(section, "Warhead") ?? ""), "PsiPulse", StringComparison.OrdinalIgnoreCase)
				|| string.Equals(Clean(Get(section, "Suicide") ?? ""), "yes", StringComparison.OrdinalIgnoreCase))
				fields["Projectile"] = new MiniYamlNode("Projectile", new MiniYaml("InstantHit"));
			if (string.Equals(Clean(Get(section, "AreaFire") ?? ""), "yes", StringComparison.OrdinalIgnoreCase))
				fields["Projectile"] = new MiniYamlNode("Projectile", new MiniYaml("RepublicAreaFire"));
			ConvertFireParticles(file, section, fields, report);
			return new MiniYamlNode(LegacyWeaponName(section.Name), new MiniYaml(null, fields.Values));
		}
	}
}
