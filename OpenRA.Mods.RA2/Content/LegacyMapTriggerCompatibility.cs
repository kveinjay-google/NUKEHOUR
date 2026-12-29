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
	public sealed class LegacyTimedBuilding
	{
		public string Trigger;
		public string Actor;
		public int DelayTicks;
		public int Waypoint;
		public bool Repeat;
	}

	// A deliberately finite translation of RA2 events/actions, not a script interpreter.
	public static class LegacyMapTriggerCompatibility
	{
		public static readonly string[] Sections = { "triggers", "events", "actions", "tags" };
		static string[] Fields(string value) => value.Split(',').Select(p => p.Trim()).ToArray();
		static InvalidDataException Unsupported(string detail) => new("地图触发器无法等效转换：" + detail);

		public static IReadOnlyList<LegacyTimedBuilding> Analyze(IniFile file, bool deferExternalAiReferences = false)
		{
			if (LegacyMapScenarioCompatibility.NeedsRuntime(file))
			{
				LegacyMapScenarioCompatibility.Validate(file, deferExternalAiReferences);
				return Array.Empty<LegacyTimedBuilding>();
			}
			var result = new List<LegacyTimedBuilding>();
			var triggers = file.GetSection("Triggers", true).ToDictionary(p => p.Key, p => Fields(p.Value));
			var events = file.GetSection("Events", true).ToDictionary(p => p.Key, p => Fields(p.Value));
			var actions = file.GetSection("Actions", true).ToDictionary(p => p.Key, p => Fields(p.Value));
			var tags = file.GetSection("Tags", true).Select(p => Fields(p.Value)).ToArray();
			if (triggers.Count > 128 || tags.Length > 512) throw Unsupported("触发器或标签数量过多");
			foreach (var id in events.Keys.Concat(actions.Keys).Distinct())
				if (!triggers.ContainsKey(id)) throw Unsupported("事件/动作没有对应触发器 " + id);
			foreach (var tag in tags)
				if (tag.Length != 3 || !triggers.ContainsKey(tag[2]) || tag[0] is not ("0" or "1" or "2")) throw Unsupported("无效标签或触发器引用");
			foreach (var pair in triggers)
			{
				var trigger = pair.Value;
				if (trigger.Length != 8 || trigger[1] != "<none>" || trigger[3] is not ("0" or "1")) throw Unsupported(pair.Key + "：关联触发器或格式尚不支持");
				if (trigger[3] == "1") continue;
				if (!new[] { "Neutral", "Civilian", "Special" }.Contains(trigger[0], StringComparer.OrdinalIgnoreCase)) throw Unsupported(pair.Key + "：当前仅支持中立建筑定时生成");
				if (!events.TryGetValue(pair.Key, out var ev) || ev.Length != 4 || ev[0] != "1" || ev[1] != "13" || ev[2] != "0") throw Unsupported(pair.Key + "：当前仅支持事件13（经过指定时间）");
				var seconds = LegacyMapRuleCompatibility.ParseNumber("Events", pair.Key, ev[3], 0, 86400);
				if (!actions.TryGetValue(pair.Key, out var act) || !int.TryParse(act[0], out var count) || count < 1 || count > 32 || act.Length != 1 + 8 * count) throw Unsupported(pair.Key + "：无效动作列表");
				for (var i = 0; i < count; i++)
				{
					var at = 1 + 8 * i;
					if (act[at] != "125" || act[at + 1] != "10" || act.Skip(at + 3).Take(4).Any(p => p != "0")) throw Unsupported(pair.Key + "：动作" + act[at] + "尚无等效实现");
					var waypoint = Ra2MissionSource.ParseWaypoint(act[at + 7]);
					if (waypoint < 0 || !file.GetSection("Waypoints", true).Contains(waypoint.ToString(CultureInfo.InvariantCulture))) throw Unsupported(pair.Key + "：动作的路径点不存在");
					result.Add(new LegacyTimedBuilding { Trigger = pair.Key, Actor = act[at + 2].ToLowerInvariant(), Waypoint = waypoint, DelayTicks = Math.Max(1, checked(seconds * 25)), Repeat = tags.Any(t => t[2] == pair.Key && t[0] != "0") });
					if (result.Count > 128) throw Unsupported("定时生成动作数量过多");
				}
			}
			return result;
		}

		public static IReadOnlyList<string> Apply(Map map, IniFile file, int2 fullSize, ModData modData, bool expansion = false)
		{
			if (LegacyMapScenarioCompatibility.NeedsRuntime(file)) return LegacyMapScenarioCompatibility.Apply(map, file, modData, expansion);
			var report = new List<string>();
			var nodes = new List<MiniYamlNode>();
			foreach (var task in Analyze(file))
			{
				if (!map.Rules.Actors.TryGetValue(task.Actor, out var actor) || !actor.HasTraitInfo<BuildingInfo>()) throw Unsupported(task.Actor + "：未知建筑类型");
				var packed = file.GetSection("Waypoints").GetValue(task.Waypoint.ToString(CultureInfo.InvariantCulture), "");
				if (!int.TryParse(packed, out var pos) || pos < 0) throw Unsupported("无效路径点坐标");
				var raw = Ra2MissionMapCoordinates.DecodePacked(pos);
				var cell = Ra2MissionMapCoordinates.ToMapPosition(raw.X, raw.Y, fullSize).ToCPos(map);
				if (actor.TraitInfo<BuildingInfo>().Tiles(cell).Any(t => !map.Contains(t))) throw Unsupported("定时生成建筑超出可玩边界");
				nodes.Add(new MiniYamlNode("LegacyMapTimedBuilding@" + nodes.Count, new MiniYaml(null, new[] {
					new MiniYamlNode("Actor", task.Actor), new MiniYamlNode("Location", FieldSaver.FormatValue(cell)),
					new MiniYamlNode("DelayTicks", task.DelayTicks.ToString(CultureInfo.InvariantCulture)), new MiniYamlNode("Repeat", task.Repeat ? "True" : "False") })));
				report.Add($"[Triggers] {task.Trigger}：{task.DelayTicks / 25}秒后在路径点{task.Waypoint}生成{task.Actor}；重复={task.Repeat}，位置被占用时不重叠生成。");
			}
			if (nodes.Count != 0) map.RuleDefinitions = map.RuleDefinitions.WithNodesAppended(new[] { new MiniYamlNode("World", new MiniYaml(null, nodes)) });
			return report;
		}
	}
}
