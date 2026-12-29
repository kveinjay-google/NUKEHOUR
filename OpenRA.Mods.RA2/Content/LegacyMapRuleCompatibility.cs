using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Content
{
	// Source keys never become trait/field names. Only this adapter's allowlist
	// produces map-local rules; source INI cannot inject YAML or execute code.
	public static partial class LegacyMapRuleCompatibility
	{
		sealed class Overrides
		{
			readonly Dictionary<string, Dictionary<string, MiniYamlNode>> nodes = new(StringComparer.Ordinal);
			public void Set(string trait, string field, string value) => Set(trait, new MiniYamlNode(field, value));
			public void Set(string trait, MiniYamlNode field)
			{
				if (!nodes.TryGetValue(trait, out var fields)) nodes.Add(trait, fields = new(StringComparer.Ordinal));
				fields[field.Key] = field;
			}
			public void Add(string trait, MiniYaml value)
			{
				foreach (var field in value.Nodes) Set(trait, field);
				if (!nodes.ContainsKey(trait)) nodes.Add(trait, new(StringComparer.Ordinal));
			}
			public IReadOnlyList<MiniYamlNode> Nodes() => nodes.Select(n => new MiniYamlNode(n.Key, new MiniYaml(null, n.Value.Values))).ToArray();
		}

		static void AddRule(List<MiniYamlNode> output, MiniYamlNode node)
		{
			if (output.Count >= 8192) throw new InvalidDataException("兼容规则超过8192个局部覆盖块，停止转换以控制内存和加载成本。");
			output.Add(node);
		}

		static string Clean(string raw) => raw.Split(';')[0].Trim();
		static string Get(IniSection section, string field) => section.FirstOrDefault(p => p.Key.Equals(field, StringComparison.OrdinalIgnoreCase)).Value;
		static string TraitKey(TraitInfo trait) => trait.GetType().Name[..^4] + (trait.InstanceName == null ? "" : "@" + trait.InstanceName);
		static TraitInfo[] Traits(ActorInfo actor, string trait) => actor.TraitInfos<TraitInfo>().Where(t => t.GetType().Name == trait + "Info").ToArray();
		static void Note(List<string> report, IniSection section, string field, string value, string adaptation) => report?.Add($"[{section.Name}] {field}={value} → {adaptation}");
		static bool Boolean(string section, string field, string raw)
		{
			return Clean(raw).ToLowerInvariant() switch { "yes" or "true" or "1" => true, "no" or "false" or "0" => false,
				_ => throw new InvalidDataException($"[{section}] {field}={raw}：需要 yes/no 布尔值。") };
		}
		public static int ParseNumber(string section, string field, string raw, int minimum, int maximum)
		{
			if (!int.TryParse(Clean(raw), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) || number < minimum || number > maximum)
				throw new InvalidDataException($"[{section}] {field}={raw}：允许范围 {minimum}..{maximum}。");
			return number;
		}
		static int Scaled(string section, string field, string raw, decimal minimum, decimal maximum, decimal scale)
		{
			if (!decimal.TryParse(Clean(raw), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || value < minimum || value > maximum)
				throw new InvalidDataException($"[{section}] {field}={raw}：允许范围 {minimum}..{maximum}。");
			return checked((int)decimal.Round(value * scale, 0, MidpointRounding.AwayFromZero));
		}
		public static IReadOnlyList<MiniYamlNode> ConvertActor(ActorInfo actor, IniSection section) => ConvertActor(actor, section, null, null, null);
		internal static IReadOnlyList<MiniYamlNode> ConvertCampaignActor(ActorInfo actor, IniSection section, Ruleset rules, IniFile mission)
			=> ConvertActor(actor, section, rules, null, null, mission);
		public static IReadOnlyList<MiniYamlNode> ConvertActorFromSource(ActorInfo donor, IniSection section, Ruleset rules, IniFile file, List<string> report, IReadOnlyDictionary<string, ActorInfo> sourceActors = null) =>
			ConvertActor(donor, section, rules, ResolveWeapons(rules, file, sourceActors), report, file);
		public static IReadOnlyList<MiniYamlNode> ConvertWeaponsFromSource(Ruleset rules, IniFile file, List<string> report, IReadOnlyDictionary<string, ActorInfo> sourceActors = null) =>
			ResolveWeapons(rules, file, sourceActors).Select(binding => ConvertWeapon(rules, file, file.GetSection(binding.Key), binding.Value, report)).ToArray();
		public static bool IsCandidateSection(string name) => name.Length <= 64 && name.All(c => (c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9') || c == '_') &&
			!new[] { "Triggers", "Events", "Actions", "Tags", "TeamTypes", "TaskForces", "ScriptTypes", "AITriggerTypes" }.Contains(name, StringComparer.OrdinalIgnoreCase);

		public static IReadOnlyList<string> ValidateSpecialFlags(IniSection section)
		{
			var known = new HashSet<string>(new[] { "TiberiumGrows", "TiberiumSpreads", "TiberiumExplosive", "DestroyableBridges", "MCVDeploy", "InitialVeteran", "FixedAlliance", "HarvesterImmune", "FogOfWar", "Inert", "IonStorms", "Meteorites", "Visceroids" }, StringComparer.OrdinalIgnoreCase);
			var report = new List<string>();
			foreach (var pair in section)
			{
				if (!known.Contains(pair.Key)) throw new InvalidDataException($"[SpecialFlags] {pair.Key}：未知场景标志不能直接执行。");
				var enabled = Boolean(section.Name, pair.Key, pair.Value);
				Note(report, section, pair.Key, pair.Value, enabled
					? "兼容改写：使用当前引擎的资源/桥梁/联盟/迷雾机制；此旧场景开关不创建额外生物、天气或无敌机制"
					: "兼容回退：保留当前引擎的场景和大厅设置，旧场景关闭标志不覆盖大厅选项");
			}
			return report;
		}

		internal static void ValidateDefaultAreaGuard(IniSection section)
		{
			foreach (var pair in section)
			{
				var value = Clean(pair.Value);
				var matchesDefault = pair.Key.ToLowerInvariant() switch
				{
					"recruitable" => Boolean(section.Name, pair.Key, value),
					"rate" => decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var rate) && rate == 0.040m,
					"aarate" => decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var aaRate) && aaRate == 0.032m,
					_ => false
				};
				if (!matchesDefault)
					throw new InvalidDataException($"[Area Guard] {pair.Key}={value}：目前只支持原版默认值。");
			}
		}

		public static IReadOnlyList<string> Apply(Map map, IniFile file, IReadOnlyCollection<string> layoutSections)
		{
			ValidateDefaultAreaGuard(file.GetSection("Area Guard", true));
			var report = new List<string>();
			var rules = new List<MiniYamlNode>();
			var weapons = new List<MiniYamlNode>();
			var customEntryCount = 0;
			foreach (var section in file.Sections)
			{
				if (layoutSections.Contains(section.Name, StringComparer.OrdinalIgnoreCase)) continue;
				foreach (var pair in section)
					if (++customEntryCount > 32768 || pair.Value.Length > 8192)
						throw new InvalidDataException("自定义规则超过兼容转换上限（32768项，每项8192字符）。");
			}
			ConvertSourceOnlyProduction(map, file, rules, report);
			var bindings = ResolveWeapons(map.Rules, file);
			var warheadSections = new HashSet<string>(bindings.Keys.Select(k => Get(file.GetSection(k, true), "Warhead")).Where(v => v != null).Select(Clean), StringComparer.OrdinalIgnoreCase);
			// Original weapon-section overrides affect all users of that exact weapon.
			// New variant identifiers are attached only through proven source references.
			foreach (var actor in map.Rules.Actors.Values)
			{
				var rebound = new Overrides();
				foreach (var armament in actor.TraitInfos<OpenRA.Mods.Common.Traits.ArmamentInfo>())
					if (bindings.ContainsKey(armament.Weapon)) rebound.Set(TraitKey(armament), "Weapon", LegacyWeaponName(armament.Weapon));
				foreach (var death in actor.TraitInfos<OpenRA.Mods.Common.Traits.FireWarheadsOnDeathInfo>())
				{
					if (bindings.ContainsKey(death.Weapon)) rebound.Set(TraitKey(death), "Weapon", LegacyWeaponName(death.Weapon));
					if (death.EmptyWeapon != null && bindings.ContainsKey(death.EmptyWeapon)) rebound.Set(TraitKey(death), "EmptyWeapon", LegacyWeaponName(death.EmptyWeapon));
				}
				if (rebound.Nodes().Count != 0) AddRule(rules, new MiniYamlNode(actor.Name, new MiniYaml(null, rebound.Nodes())));
			}
			var crateRules = file.GetSection("CrateRules", true);
			var radiusSection = Get(crateRules, "CrateRadius") != null ? crateRules : file.GetSection("General", true);
			if (!layoutSections.Contains(radiusSection.Name, StringComparer.OrdinalIgnoreCase))
				ConvertCrateRadius(map.Rules, radiusSection, rules, report);

			foreach (var section in file.Sections)
			{
				if (!section.Any()) continue;
				if (section.Name.Equals("Area Guard", StringComparison.OrdinalIgnoreCase)) continue;
				if (layoutSections.Contains(section.Name, StringComparer.OrdinalIgnoreCase))
				{
					if (section.Name.Equals("Lighting", StringComparison.OrdinalIgnoreCase))
						foreach (var pair in section.Where(p => p.Key.StartsWith("Ion", StringComparison.OrdinalIgnoreCase) || p.Key.StartsWith("Dominator", StringComparison.OrdinalIgnoreCase)))
							Note(report, section, pair.Key, pair.Value, "兼容回退：保留已转换的静态地图光照；离子风暴/心灵控制器动态光照使用当前引擎效果");
					continue;
				}
				if (new[] { "Triggers", "Events", "Actions", "Tags", "TeamTypes", "TaskForces", "ScriptTypes", "AITriggerTypes" }.Contains(section.Name, StringComparer.OrdinalIgnoreCase))
					throw new InvalidDataException($"[{section.Name}]：脚本需要执行适配，不能仅保留默认值。");
				if (section.Name.Equals("SpecialFlags", StringComparison.OrdinalIgnoreCase)) report.AddRange(ValidateSpecialFlags(section));
				else if (map.Rules.Actors.TryGetValue(section.Name.ToLowerInvariant(), out var actor))
				{
					var converted = ConvertActor(actor, section, map.Rules, bindings, report, file, rules);
					ConvertFactoryBonuses(map.Rules, actor, section, rules, report);
					if (converted.Count != 0) AddRule(rules, new MiniYamlNode(actor.Name, new MiniYaml(null, converted)));
				}
				else if (section.Name.Equals("General", StringComparison.OrdinalIgnoreCase)) ConvertGeneral(map.Rules, section, rules, report);
				else if (section.Name.Equals("CrateRules", StringComparison.OrdinalIgnoreCase))
					ConvertCratePopulation(map.Rules, section, rules, report);
				else if (section.Name.Equals("Powerups", StringComparison.OrdinalIgnoreCase)) ConvertPowerups(map.Rules, section, rules, report);
				else if (bindings.TryGetValue(section.Name, out var sourceWeapon)) weapons.Add(ConvertWeapon(map.Rules, file, section, sourceWeapon, report));
				else if (warheadSections.Contains(section.Name))
					foreach (var pair in section) Note(report, section, pair.Key, pair.Value,
						new[] { "Verses", "CellSpread", "PercentAtMax" }.Contains(pair.Key, StringComparer.OrdinalIgnoreCase)
							? "已用于引用此弹头的地图局部武器；采用当前装甲/范围伤害机制"
							: "兼容回退：弹头特效或辅助行为使用对应现有武器模板");
				else
					foreach (var pair in section) Note(report, section, pair.Key, pair.Value, "兼容回退：当前引擎没有此独立对象；保留现有对象/效果，不创建未知单位、武器或代码");
			}
			// Atomic publication: all source values have been checked before changing the map.
			var existingRules = map.RuleDefinitions ?? new MiniYaml(null);
			// Generated lighting and other map rules can use the manifest's original casing.
			var existingKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
			foreach (var node in existingRules.Nodes)
				existingKeys.TryAdd(node.Key, node.Key);
			map.RuleDefinitions = existingRules.WithNodesAppended(rules.Select(node =>
				existingKeys.TryGetValue(node.Key, out var key) && key != node.Key
					? new MiniYamlNode(key, node.Value)
					: node));
			map.WeaponDefinitions = (map.WeaponDefinitions ?? new MiniYaml(null)).WithNodesAppended(weapons);
			return report;
		}
	}
}
