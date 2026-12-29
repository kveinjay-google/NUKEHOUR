using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Missions;
using OpenRA.Mods.RA2.Traits;

namespace OpenRA.Mods.RA2.Content
{
	public static class LegacyMapScenarioCompatibility
	{
		public static readonly string[] Sections = { "triggers", "events", "actions", "tags", "celltags", "animations", "teamtypes", "taskforces", "scripttypes", "aitriggertypes", "aitriggertypesenable", "variableNames" };
		public const int MaximumSourceBytes = 1048576;
		static readonly HashSet<int> Actions = new() { 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19, 20, 21, 22, 23, 24, 25, 26, 27, 28, 29, 30, 31, 32, 33, 34, 35, 36, 37, 38, 39, 40, 41, 42, 43, 44, 45, 46, 47, 48, 49, 50, 51, 52, 53, 54, 55, 56, 57, 58, 59, 60, 61, 62, 63, 64, 65, 66, 67, 68, 69, 70, 71, 72, 73, 74, 75, 76, 77, 78, 79, 80, 81, 82, 83, 84, 85, 86, 87, 88, 89, 90, 91, 92, 93, 94, 95, 96, 97, 98, 99, 100, 101, 102, 103, 104, 105, 106, 107, 108, 109, 110, 111, 112, 113, 114, 115, 116, 117, 118, 119, 120, 121, 122, 123, 124, 125, 126, 127, 128, 129, 130, 131, 132, 133, 134, 135, 136, 137, 138, 139, 140, 141, 142, 143, 144, 145 };
		static string[] Fields(string raw) => raw.Split(',').Select(s => s.Trim()).ToArray();
		static InvalidDataException Error(string message) => new("地图脚本兼容校验：" + message);

		public static string ResolveHouseReference(IniFile file, string reference)
		{
			if (int.TryParse(reference, out var number) && number is >= 0 and <= 13)
			{
				var explicitHouse = file.GetSection("Houses", true).FirstOrDefault(p => p.Key == number.ToString(CultureInfo.InvariantCulture)).Value;
				if (!string.IsNullOrWhiteSpace(explicitHouse)) return explicitHouse;
				return new[] { "Americans", "Alliance", "French", "Germans", "British", "Africans", "Arabs", "Confederation", "Russians", "YuriCountry", "GDI", "Nod", "Neutral", "Special" }[number];
			}
			return Ra2MissionHouseReference.Resolve(file, reference);
		}

		public static void AddScenarioHousePlayers(Map map, IniFile file, Ra2MissionSource source = null)
		{
			var owners = new[] { "Structures", "Units", "Infantry", "Aircraft", "Triggers" }
				.SelectMany(section => file.GetSection(section, true).Select(row => row.Value.Split(',')[0].Trim()))
				.Concat(file.GetSection("TeamTypes", true).Select(row => file.GetSection(row.Value, true).GetValue("House", "")))
				.Select(owner => ResolveHouseReference(file, owner) ?? owner).ToHashSet(StringComparer.OrdinalIgnoreCase);
			var enemies = string.Join(", ", new MapPlayers(map.PlayerDefinitions).Players.Values.Where(p => p.Playable).Select(p => p.Name));
			source ??= Validate(file);
			var explicitlyCreatedTeams = source.Actions.Values.SelectMany(a => a.Operations)
				.Where(a => a.Opcode is 7 or 80 or 107).Select(a => a.Parameters[1]).ToHashSet(StringComparer.OrdinalIgnoreCase);
			var scriptedNeutralAttacks = source.TeamTypes.Values.Any(t => explicitlyCreatedTeams.Contains(t.Key) &&
				string.Equals(ResolveHouseReference(file, t.House) ?? t.House, "Neutral", StringComparison.OrdinalIgnoreCase) &&
				source.ScriptTypes.TryGetValue(t.Script, out var script) && script.Steps.Any(s => s.Opcode is 0 or 48 || s.Opcode == 11 && s.Argument == 15));
			if (scriptedNeutralAttacks)
				map.PlayerDefinitions = map.PlayerDefinitions.Select(p => p.Key != "PlayerReference@Neutral" ? p :
					new MiniYamlNode(p.Key, new MiniYaml(p.Value.Value, p.Value.Nodes.Where(n => n.Key != "Enemies")
						.Append(new MiniYamlNode("Enemies", enemies))))).ToArray();
			foreach (var name in new[] { "GDI", "Nod", "Special" })
				if (owners.Contains(name) && !map.PlayerDefinitions.Any(p => p.Key == "PlayerReference@" + name))
					map.PlayerDefinitions = map.PlayerDefinitions.Append(new MiniYamlNode("PlayerReference@" + name, new MiniYaml(null, new[] {
						new MiniYamlNode("Name", name), new MiniYamlNode("NonCombatant", "True"),
						new MiniYamlNode("Faction", "Random"), new MiniYamlNode("Enemies", enemies) }))).ToArray();
		}

		public static bool NeedsRuntime(IniFile file)
		{
			var basic = file.GetSection("Basic", true);
			if (RetailCampaignRuntime.IsIniTrue(basic.GetValue("TrainCrate", "no")) ||
				RetailCampaignRuntime.IsIniTrue(basic.GetValue("TruckCrate", "no"))) return true;
			if (file.GetSection("Structures", true).Any(row => TryGetActiveSpotlightMode(row.Value, out _))) return true;
			if (file.GetSection("TeamTypes", true).Any() || file.GetSection("AITriggerTypes", true).Any()) return true;
			foreach (var trigger in file.GetSection("Triggers", true))
			{
				var fields = Fields(trigger.Value);
				if (fields.Length != 8 || fields[1] != "<none>" || !new[] { "Neutral", "Civilian", "Special" }.Contains(fields[0], StringComparer.OrdinalIgnoreCase)) return true;
				if (fields[3] == "1") continue;
				var events = Fields(file.GetSection("Events", true).GetValue(trigger.Key, ""));
				if (events.Length != 4 || events[0] != "1" || events[1] != "13" || events[2] != "0") return true;
				var actions = Fields(file.GetSection("Actions", true).GetValue(trigger.Key, ""));
				if (!int.TryParse(actions[0], out var count) || count < 1 || count > 32 || actions.Length != 1 + count * 8) return true;
				for (var i = 0; i < count; i++) if (actions[1 + i * 8] != "125") return true;
			}
			return false;
		}

		internal static bool TryGetActiveSpotlightMode(string structure, out int mode)
		{
			var fields = structure.Split(',');
			mode = 0;
			return fields.Length > 11 && int.TryParse(fields[11], NumberStyles.Integer, CultureInfo.InvariantCulture, out mode) &&
				mode is >= 1 and <= 3;
		}

		public static Ra2MissionSource Validate(IniFile file) => Validate(file, deferExternalAiReferences: false);

		internal static Ra2MissionSource Validate(IniFile file, bool deferExternalAiReferences)
		{
			if (file.Sections.Sum(s => s.Count()) > 32768) throw Error("脚本/规则条目超过32768项。");
			foreach (var table in new[] { ("Events", 3, 16), ("Actions", 8, 64) })
				foreach (var row in file.GetSection(table.Item1, true))
				{
					var fields = Fields(row.Value);
					if (!int.TryParse(fields[0], out var count) || count < 0 || count > table.Item3 || fields.Length < 1 + count * table.Item2)
						throw Error($"{table.Item1}/{row.Key}：无效或过大的动作数量。");
				}
			foreach (var item in file.GetSection("TaskForces", true))
			{
				var total = 0;
				foreach (var row in file.GetSection(item.Value, true).Where(p => int.TryParse(p.Key, out _)))
				{
					var fields = Fields(row.Value);
					if (fields.Length < 2 || !int.TryParse(fields[0], out var count) || count < 0 || count > 128) throw Error("队伍成员数量超过安全上限。");
					total += count;
					if (total > 128) throw Error("单个队伍超过128个单位。");
				}
			}
			foreach (var item in file.GetSection("ScriptTypes", true))
				if (file.GetSection(item.Value, true).Count() > 512) throw Error("队伍脚本步骤超过512项。");
			foreach (var trigger in file.GetSection("Triggers", true))
			{
				var fields = Fields(trigger.Value);
				if (fields.Length != 8 || !new[] { "0", "1" }.Contains(fields[3])) throw Error("无效触发器格式：" + trigger.Key);
				if (!file.GetSection("Events", true).Contains(trigger.Key) || !file.GetSection("Actions", true).Contains(trigger.Key))
					throw Error("触发器缺少事件或动作：" + trigger.Key);
			}
			var serialized = Serialize(file);
			using var stream = new MemoryStream(Encoding.UTF8.GetBytes(serialized));
			var source = Ra2MissionSource.Parse(new IniFile(stream), deferExternalAiReferences);
			if (source.Triggers.Count > 512 || source.TeamTypes.Count > 256 || source.AITriggerTypes.Count > 512) throw Error("触发器或队伍数量过多。");
			foreach (var events in source.Events.Values)
				foreach (var operation in events.Operations)
				{
					if (!Ra2MissionEventSemantics.SupportedOpcodes.Contains(operation.Opcode)) throw Error($"事件{operation.Opcode}没有兼容实现。");
					if (operation.Opcode == 34 && !file.GetSection("Waypoints", true)
						.Contains(Ra2MissionSource.ParseWaypoint(operation.Parameters[1]).ToString(CultureInfo.InvariantCulture)))
						throw Error("接近路径点事件缺少有效路径点。");
				}
			foreach (var actions in ExecutableActionLists(source))
			{
				foreach (var operation in actions.Operations)
					{
						if (!Actions.Contains(operation.Opcode)) throw Error($"动作{operation.Opcode}没有兼容实现。");
						if (operation.Opcode == 43 &&
							(!int.TryParse(operation.Parameters[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var voxelOrdinal) ||
								voxelOrdinal is < 0 or > 4096 || !file.GetSection("Waypoints", true)
									.Contains(Ra2MissionSource.ParseWaypoint(operation.Parameters[6]).ToString(CultureInfo.InvariantCulture))))
							throw Error("体素陨石需要有效的注册序号和路径点。");
						if (operation.Opcode == 58 &&
							(!int.TryParse(operation.Parameters[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var meteorSize) ||
								meteorSize is < 0 or > 3 || !file.GetSection("Waypoints", true)
									.Contains(Ra2MissionSource.ParseWaypoint(operation.Parameters[6]).ToString(CultureInfo.InvariantCulture))))
							throw Error("流星雨需要 0 到 3 的规模及有效路径点。");
						if (operation.Opcode == 8 && !file.GetSection("Waypoints", true)
							.Contains(Ra2MissionSource.ParseWaypoint(operation.Parameters[6]).ToString(CultureInfo.InvariantCulture)))
							throw Error("空投信号弹缺少路径点：" + operation.Parameters[6]);
						if (operation.Opcode is 33 or 34 && (!int.TryParse(operation.Parameters[1], out var grantedType) || RetailCampaignRuntime.ScenarioSuperweaponLauncher(grantedType) == null))
							throw Error("该类型的独立超级武器授予尚未实现。");
						if (operation.Opcode == 52 && (!int.TryParse(operation.Parameters[1], out var spotlightMode) || spotlightMode is < 0 or > 3))
							throw Error("探照灯模式必须是 0 到 3 的整数。");
						if (operation.Opcode == 76 && !int.TryParse(operation.Parameters[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
							throw Error("AI 触发器建队比例必须是整数。");
						if (operation.Opcode == 85 &&
							!int.TryParse(operation.Parameters[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
							throw Error("矿脉生长开关必须是整数。");
						if (operation.Opcode == 88 && !RetailCampaignRuntime.SupportsWaypointParticleSystem(operation.Parameters[1]))
							throw Error("尚未实现该路径点粒子系统：" + operation.Parameters[1]);
						if (operation.Opcode is 88 or 89 && !file.GetSection("Waypoints", true)
							.Contains(Ra2MissionSource.ParseWaypoint(operation.Parameters[6]).ToString(CultureInfo.InvariantCulture)))
							throw Error("粒子系统缺少有效路径点。");
						if (operation.Opcode == 94 &&
							(!int.TryParse(operation.Parameters[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var ionTarget) ||
								ionTarget < 0 || !file.GetSection("Waypoints", true).Contains(ionTarget.ToString(CultureInfo.InvariantCulture))))
							throw Error("离子炮缺少有效的数字路径点：" + operation.Parameters[1]);
						if (operation.Opcode == 96 &&
							(!int.TryParse(operation.Parameters[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var chemicalTarget) ||
								chemicalTarget < 0 || Ra2MissionMapCoordinates.ChemicalMissileLaunchCell(file, chemicalTarget) == null))
							throw Error("化学导弹缺少有效的数字路径点或地图范围：" + operation.Parameters[1]);
						if (operation.Opcode == 106 &&
							!int.TryParse(operation.Parameters[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
							throw Error("科技等级必须是有符号整数。");
						if (operation.Opcode == 129 && !Ra2MissionRuntimeSemantics.SuperweaponChargePercentage(operation.Parameters[6]).HasValue)
							throw Error("超级武器充能必须是 0 到 100 的整数百分比。");
						if (operation.Opcode == 132 && !Ra2MissionRuntimeSemantics.SuperweaponRechargeTicks(operation.Parameters[6]).HasValue)
							throw Error("超级武器再充能时间超出支持范围。");
						if (operation.Opcode is 135 or 137 or 140)
						{
							var target = Ra2MissionSource.ParseWaypoint(operation.Parameters[6]);
							if (target < 0 || !file.GetSection("Waypoints", true).Contains(target.ToString(CultureInfo.InvariantCulture)))
								throw Error($"动作{operation.Opcode}缺少有效路径点：{operation.Parameters[6]}");
						}
						if (operation.Opcode is 142 or 143 or 144 &&
							(!int.TryParse(operation.Parameters[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var tint) || tint < 0 || tint > 400))
							throw Error("染色强度必须是 0 到 400 的整数百分比。");
						if (operation.Opcode is 71 or 72)
						{
							if (!int.TryParse(operation.Parameters[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var bits))
								throw Error("灯光参数不是有效整数。");
							try { MapScenarioLighting.DecodeFloat(bits); }
							catch (ArgumentOutOfRangeException) { throw Error("灯光参数不是有效的有限浮点数。"); }
						}
					}
			}
			foreach (var script in source.ScriptTypes.Values)
				foreach (var operation in script.Steps)
					{
					if (!Ra2MissionRuntimeSemantics.CampaignScriptOpcodes.Contains(operation.Opcode)) throw Error($"队伍脚本动作{operation.Opcode}没有兼容实现。");
					if (!deferExternalAiReferences && operation.Opcode is 17 or 18)
					{
						var target = LegacyMapAiSource.SwitchTarget(file, operation.Opcode, operation.Argument);
						if (operation.Opcode == 17 ? !source.ScriptTypes.ContainsKey(target) : !source.TeamTypes.ContainsKey(target))
							throw Error($"队伍脚本 {script.Key} 的动作 {operation.Opcode} 缺少编号 {operation.Argument} 的目标。");
					}
				}
			foreach (var trigger in source.AITriggerTypes)
			{
				var fields = Fields(trigger.Value);
				if (fields.Length < 18) throw Error("AI触发器格式损坏。");
				LegacyMapAiSemantics.Parse(trigger.Key, trigger.Value, true);
			}
			return source;
		}

		public static string Serialize(IniFile file) => Serialize(file, includeSwitchTargets: true);

		internal static string Serialize(IniFile file, bool includeSwitchTargets)
		{
			var data = new StringBuilder();
			foreach (var section in file.Sections)
			{
				if (!includeSwitchTargets && section.Name is LegacyMapAiSource.ScriptTargetSection or LegacyMapAiSource.TeamTargetSection) continue;
				if (new[] { "isomappack5", "overlaypack", "overlaydatapack", "previewpack", "preview", "digest" }.Contains(section.Name, StringComparer.OrdinalIgnoreCase)) continue;
				data.Append('[').Append(section.Name).AppendLine("]");
				foreach (var row in section)
				{
					if (row.Key.Length > 128 || row.Value.Length > 8192) throw Error("脚本字段过长。");
					data.Append(row.Key).Append('=').AppendLine(row.Value);
				}
			}
			var result = data.ToString();
			if (Encoding.UTF8.GetByteCount(result) > MaximumSourceBytes) throw Error("地图脚本元数据超过1MiB。");
			return result;
		}

		static IEnumerable<Ra2MissionOperationList> ExecutableActionLists(Ra2MissionSource source)
		{
			var forcedTriggers = source.Actions.Values.SelectMany(actions => actions.Operations)
				.Where(operation => operation.Opcode == 22)
				.Select(operation => operation.Parameters[1]).ToHashSet(StringComparer.OrdinalIgnoreCase);
			foreach (var actions in source.Actions.Values)
			{
				// A trigger with no events cannot fire during scenario evaluation.
				// Force Trigger bypasses that evaluation, so its targets still need validation.
				if (source.Triggers.ContainsKey(actions.Key) && !forcedTriggers.Contains(actions.Key) &&
					source.Events.TryGetValue(actions.Key, out var events) && events.Operations.Count == 0)
					continue;

				yield return actions;
			}
		}

		internal static void AddScriptedProduction(Map map, IniFile file, ModData modData, bool expansion, Ra2MissionSource source, bool strict = true)
		{
			string[] baseTypes = null;
			var addBeacon = false;
			var actionLists = strict ? ExecutableActionLists(source) : source.Actions.Values;
			void Unsupported(string detail)
			{
				if (strict)
					throw Error(detail);

				Log.Write("debug", detail);
			}

			foreach (var action in actionLists.SelectMany(list => list.Operations).Where(action => action.Opcode == 106))
			{
				if (action.Parameters.Count < 7)
				{
					Unsupported("科技等级动作缺少参数。");
					continue;
				}

				var target = action.Parameters[1];
				if (!expansion && !int.TryParse(target, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
				{
					Unsupported($"原版科技等级动作需要单位类型编号：{target}");
					continue;
				}

				var type = Ra2MissionTypeRegistry.ResolveSharedType(target, expansion,
					() => baseTypes ??= Ra2MissionTypeRegistry.LoadBaseGameShared(modData.DefaultFileSystem, file));
				if (string.IsNullOrWhiteSpace(type) ||
					(!map.Rules.Actors.TryGetValue(type.Trim().ToLowerInvariant(), out var actor) &&
					!map.Rules.Actors.TryGetValue(Ra2ActorTypeCatalog.Normalize(type), out actor)))
				{
					Unsupported($"科技等级动作引用了未知单位：{target}");
					continue;
				}

				if (actor.HasTraitInfo<BuildableInfo>())
					continue;

				if (actor.Name == "napsyb")
					addBeacon = true;
				else
					Unsupported($"科技等级动作的目标缺少生产规则：{target}");
			}

			if (!addBeacon)
				return;

			const string prerequisite = "retail-psychic-beacon-owner";
			var beacon = new MiniYamlNode("napsyb", new MiniYaml(null, new MiniYamlNode[]
			{
				new("Buildable", new MiniYaml(null, new MiniYamlNode[]
				{
					new("Queue", "Support"),
					new("BuildPaletteOrder", "61"),
					new("Prerequisites", $"natech, ~{prerequisite}"),
				})),
				new("Valued", new MiniYaml(null, new[] { new MiniYamlNode("Cost", "1000") })),
				new("Power", new MiniYaml(null, new[] { new MiniYamlNode("Amount", "-100") })),
				new("RequiresBuildableArea", new MiniYaml(null, new MiniYamlNode[]
				{
					new("AreaTypes", "building"),
					new("Adjacent", "3"),
				})),
				new("Tooltip", new MiniYaml(null, new[] { new MiniYamlNode("Name", "actor-napsyb-name") })),
			}));
			var owners = new MiniYamlNode("Player", new MiniYaml(null, new[]
			{
				new MiniYamlNode("ProvidesPrerequisite@" + prerequisite, new MiniYaml(null, new MiniYamlNode[]
				{
					new("Prerequisite", prerequisite),
					new("Factions", expansion ? "russia, cuba, libya, iraq, yuri" : "russia, cuba, libya, iraq"),
				})),
			}));
			map.RuleDefinitions = (map.RuleDefinitions ?? new MiniYaml(null)).WithNodesAppended(new[] { beacon, owners });
			map.SequenceDefinitions = (map.SequenceDefinitions ?? new MiniYaml(null)).WithNodesAppended(new[]
			{
				new MiniYamlNode("napsyb", new MiniYaml(null, new[]
				{
					new MiniYamlNode("icon", new MiniYaml(null, new[]
					{
						new MiniYamlNode("Filename", "uibits/classic-remaster/soviets/napsis.png"),
					})),
				})),
			});
		}

		public static IReadOnlyList<string> Apply(Map map, IniFile file, ModData modData, bool expansion = false)
		{
			if (LegacyMapAiSource.NeedsRetailDefinitions(file))
				file = LegacyMapAiSource.IncludeReferencedTeams(file, modData.DefaultFileSystem, expansion);
			var source = Validate(file);
			AddScriptedProduction(map, file, modData, expansion, source);
			foreach (var action in ExecutableActionLists(source).SelectMany(list => list.Operations).Where(action => action.Opcode == 96))
			{
				var waypoint = int.Parse(action.Parameters[1], CultureInfo.InvariantCulture);
				var definition = map.ActorDefinitions.FirstOrDefault(node => node.Key == $"Waypoint@{waypoint}");
				var location = definition == null ? null :
					new ActorReference(definition.Value.Value, definition.Value.ToDictionary()).GetOrDefault<LocationInit>();
				if (location == null || !map.Contains(location.Value))
					throw Error($"化学导弹目标路径点 {waypoint} 超出可玩地图范围。");
			}
			AddScenarioHousePlayers(map, file, source);
			foreach (var task in source.TaskForces.Values)
				foreach (var member in task.Entries)
					if (!map.Rules.Actors.ContainsKey(Ra2ActorTypeCatalog.Normalize(member.ActorType))) throw Error("队伍缺少单位：" + member.ActorType);
			foreach (var row in source.AITriggerTypes)
			{
				var ai = LegacyMapAiSemantics.Parse(row.Key, row.Value, true);
				if (ai.Condition is 0 or 1 or 7 && !map.Rules.Actors.ContainsKey(Ra2ActorTypeCatalog.Normalize(ai.Actor)))
					throw Error("AI条件缺少对象：" + ai.Actor);
			}
			foreach (var actions in source.Actions.Values)
				foreach (var operation in actions.Operations.Where(a => a.Opcode == 125))
				{
					var type = Ra2ActorTypeCatalog.Normalize(operation.Parameters[1]);
					if (!map.Rules.Actors.TryGetValue(type, out var building) || !building.HasTraitInfo<BuildingInfo>())
						throw Error("生成建筑缺少有效对象：" + type);
				}
			var waypointAnimations = source.Actions.Values.SelectMany(list => list.Operations)
				.Where(action => action.Opcode is 8 or 41).ToArray();
			var teamAnimations = source.ScriptTypes.Values.SelectMany(script => script.Steps)
				.Where(step => step.Opcode == 51).Select(step => step.Argument).Distinct().ToArray();
			var hasMeteorShower = ExecutableActionLists(source).Any(list => list.Operations.Any(action => action.Opcode == 58));
			var voxelMeteors = ExecutableActionLists(source).SelectMany(list => list.Operations)
				.Where(action => action.Opcode == 43).Select(action => action.Parameters[1]).Distinct().ToArray();
			if (waypointAnimations.Length != 0 || teamAnimations.Length != 0 || hasMeteorShower || voxelMeteors.Length != 0)
			{
				var retailExpansion = expansion && !(modData.RuntimeMapOverlay is LegacyModRuntimeOverlay overlay && overlay.IsRepublicMode);
				using var rulesInput = modData.DefaultFileSystem.Open(retailExpansion ? "rulesmd.ini" : "rules.ini");
				var rules = new IniFile(rulesInput);
				IniFile art = null;
				if (modData.DefaultFileSystem.TryOpen(retailExpansion ? "artmd.ini" : "art.ini", out var artInput) ||
					modData.DefaultFileSystem.TryOpen(retailExpansion ? "art.ini" : "artmd.ini", out artInput))
					using (artInput)
						art = new IniFile(artInput);

				var registeredImages = file.GetSection("Animations", true)
					.Concat(rules.GetSection("Animations", true))
					.Select(row => row.Value.Trim().ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
				var addedImages = new HashSet<string>(StringComparer.Ordinal);

				bool HasAnimation(string name, bool allowMountedResource = false)
				{
					if (LegacyMapPresentation.AnimationSequence(map.Sequences, name) != null || addedImages.Contains(name))
						return true;

					if (name == null || (!allowMountedResource && !registeredImages.Contains(name)))
						return false;

					var image = LegacyMapPresentation.AnimationArtValue(file, art, name, "Image", null);
					if (LegacyMapPresentation.RegisteredAnimationSequence(name, map.Sequences.SpriteCache.LoadFramesUncached, image) is not { } definition)
						return false;

					map.SequenceDefinitions = (map.SequenceDefinitions ?? new MiniYaml(null)).WithNodesAppended(new[] { definition });
					addedImages.Add(name);
					return true;
				}

				var validatedVoxels = new HashSet<string>(StringComparer.Ordinal);
				void AddMeteorVoxel(string name)
				{
					string Rule(string key, string fallback) =>
						LegacyMapPresentation.AnimationArtValue(file, rules, name, key, fallback).Trim();

					var image = Rule("Image", name).ToLowerInvariant();
					if (image.Length is < 1 or > 32 || !image.All(c => c is >= 'a' and <= 'z' or >= '0' and <= '9' or '_'))
						throw Error($"体素陨石 {name} 的图像名称无效。");
					if (validatedVoxels.Add(image))
					{
						var hasModel = map.Rules.ModelSequences.TryGetValue(image, out var model);
						IEnumerable<MiniYamlNode> sequences = hasModel ? model.Value.Nodes : new[] { new MiniYamlNode("idle", image) };
						if (!sequences.Any(sequence => sequence.Key == "idle"))
							throw Error($"体素陨石 {name} 的模型 {image} 缺少 idle 序列。");

						foreach (var sequence in sequences)
						{
							var (vxl, hva) = ThirdPartyMapAdmission.ResolveVoxelFiles(image, sequence.Value.Value);
							if (!map.Exists(vxl + ".vxl") || !map.Exists(hva + ".hva"))
								throw Error($"体素陨石 {name} 缺少 {vxl}.vxl 或 {hva}.hva。");
							ThirdPartyMapAdmission.ValidateVoxel(map, vxl, hva);
						}

						if (!hasModel)
							map.ModelSequenceDefinitions = (map.ModelSequenceDefinitions ?? new MiniYaml(null))
								.WithNodesAppended(new[] { new MiniYamlNode(image, new MiniYaml(null, sequences)) });
					}

					var expiry = Rule("ExpireAnim", "").ToLowerInvariant();
					if (expiry.Length != 0 && expiry is not ("none" or "<none>") && !HasAnimation(expiry, allowMountedResource: true))
						throw Error($"体素陨石 {name} 缺少落地动画 {expiry}。");
				}

				foreach (var ordinal in voxelMeteors)
				{
					var meteor = LegacyMapPresentation.VoxelAnimationName(rules, ordinal, file);
					if (meteor == null || !RetailCampaignRuntime.IsIniTrue(
						LegacyMapPresentation.AnimationArtValue(file, rules, meteor, "IsMeteor", "no").Trim()))
						throw Error($"体素陨石注册序号 {ordinal} 未指向陨石类型。");

					AddMeteorVoxel(meteor);
					var debris = LegacyMapPresentation.AnimationArtValue(file, rules, meteor, "Spawns", "").Trim().ToLowerInvariant();
					if (debris.Length != 0 && debris is not ("none" or "<none>"))
						AddMeteorVoxel(debris);
				}

				if (hasMeteorShower)
				{
					bool HasMeteorAnimation(string name) => HasAnimation(name, allowMountedResource: true);

					var retailImages = rules.GetSection("Animations", true)
						.Select(row => row.Value.Trim()).ToHashSet(StringComparer.OrdinalIgnoreCase);
					foreach (var name in new[] { "metsmall", "metlarge" })
					{
						if (!registeredImages.Contains(name) && !retailImages.Contains(name))
							throw Error($"流星雨缺少 [Animations] 注册：{name.ToUpperInvariant()}。");
						if (!HasMeteorAnimation(name))
							throw Error($"流星雨动画 {name.ToUpperInvariant()} 缺少可读取的图像资源。");

						var effects = LegacyMapPresentation.MeteorShowerEffects(file, art, name);
						HasMeteorAnimation(effects.Expiry);
						HasMeteorAnimation(effects.Trail);
						var debris = LegacyMapPresentation.MeteorDebrisName(file, art, name);
						if (HasMeteorAnimation(debris))
							HasMeteorAnimation(LegacyMapPresentation.AnimationArtValue(file, art, debris, "ExpireAnim", "TWLT070")
								.Trim().ToLowerInvariant());
					}
				}

				foreach (var action in waypointAnimations)
				{
					var animation = action.Opcode == 8 ? LegacyMapPresentation.DropZoneSettings(file, rules).Animation
						: LegacyMapPresentation.AnimationName(rules, action.Parameters[1], file);
					var available = action.Opcode == 8 && animation == "beacon"
						? LegacyMapPresentation.DropZoneSequence(map.Sequences, animation) != null : HasAnimation(animation);
					if (!available) throw Error("动画缺少兼容序列：" + animation);
					var waypoint = Ra2MissionSource.ParseWaypoint(action.Parameters[6]);
					if (!file.GetSection("Waypoints", true).Contains(waypoint.ToString(CultureInfo.InvariantCulture))) throw Error("动画缺少路径点：" + action.Parameters[6]);
				}

				foreach (var ordinal in teamAnimations)
				{
					var animation = LegacyMapPresentation.AnimationName(rules, ordinal.ToString(CultureInfo.InvariantCulture), file);
					if (!HasAnimation(animation))
						throw Error("队伍动画缺少兼容序列：" + (animation ?? ordinal.ToString(CultureInfo.InvariantCulture)));
				}
			}
			foreach (var action in source.Actions.Values.SelectMany(a => a.Operations).Where(a => a.Opcode == 20))
			{
				var expansionMusic = expansion && !(modData.RuntimeMapOverlay is LegacyModRuntimeOverlay overlay && overlay.IsRepublicMode);
				if (!modData.DefaultFileSystem.TryOpen(expansionMusic ? "thememd.ini" : "theme.ini", out var themesInput)) throw Error("地图音乐配置缺失。");
				using (themesInput)
					if (!LegacyMapPresentation.ThemeAvailable(new IniFile(themesInput), action.Parameters[1], modData.DefaultFileSystem.Exists))
						throw Error("地图音乐文件缺失：" + action.Parameters[1]);
			}
			var encoded = Convert.ToBase64String(Encoding.UTF8.GetBytes(Serialize(file)));
			map.RuleDefinitions = map.RuleDefinitions.WithNodesAppended(new[] {
				new MiniYamlNode("World", new MiniYaml(null, new[] {
					new MiniYamlNode("RetailCampaignRuntime", new MiniYaml(null, new[] {
						new MiniYamlNode("MapScenario", "True"), new MiniYamlNode("RetailExpansion", expansion ? "True" : "False"), new MiniYamlNode("Player", "Multi0"),
						new MiniYamlNode("Mission", "custom-map"), new MiniYamlNode("SourceBase64", encoded) })),
					new MiniYamlNode("MapScenarioLighting", "") })),
				new MiniYamlNode("Player", new MiniYaml(null, new[] { new MiniYamlNode("RetailCampaignDamageEvents", "") })) });
			return new[] { $"地图局部脚本：{source.Triggers.Count}个触发器、{source.TeamTypes.Count}组队伍；保留事件、动作、标签及队伍脚本。" };
		}
	}
}
