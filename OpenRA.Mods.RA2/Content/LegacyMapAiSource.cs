using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using OpenRA.FileSystem;
using OpenRA.Mods.Common.FileFormats;

namespace OpenRA.Mods.RA2.Content
{
	public static class LegacyMapAiSource
	{
		internal const string ScriptTargetSection = "nukehour-retail-script-targets";
		internal const string TeamTargetSection = "nukehour-retail-team-targets";

		internal static string SwitchTarget(IniFile file, int opcode, int ordinal)
			=> file.GetSection(opcode == 17 ? ScriptTargetSection : TeamTargetSection, true)
				.GetValue(ordinal.ToString(CultureInfo.InvariantCulture), "");

		internal static IEnumerable<(int Opcode, int Argument)> Switches(IniSection script)
		{
			foreach (var row in script)
			{
				if (!int.TryParse(row.Key, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
					continue;
				var fields = row.Value.Split(',');
				if (fields.Length >= 2 && int.TryParse(fields[0], out var opcode) && opcode is 17 or 18 &&
					int.TryParse(fields[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var argument))
					yield return (opcode, argument);
			}
		}

		internal static bool HasSwitches(IniFile file)
			=> file.GetSection("ScriptTypes", true).Any(row => Switches(file.GetSection(row.Value, true)).Any());

		internal static bool NeedsRetailDefinitions(IniFile file)
		{
			if (file.GetSection("AITriggerTypes", true).Any() || HasSwitches(file))
				return true;

			bool IsMapDefinition(string field, string table, IniSection team)
			{
				var id = team.GetValue(field, "<none>");
				return string.IsNullOrWhiteSpace(id) || id.Equals("<none>", StringComparison.OrdinalIgnoreCase) ||
					file.GetSection(table, true).Any(row => row.Value.Equals(id, StringComparison.OrdinalIgnoreCase));
			}

			return file.GetSection("TeamTypes", true).Select(row => file.GetSection(row.Value, true))
				.Any(team => !IsMapDefinition("TaskForce", "TaskForces", team) || !IsMapDefinition("Script", "ScriptTypes", team));
		}

		internal static IniFile IncludeReferencedTeams(IniFile map, IReadOnlyFileSystem fileSystem, bool expansion)
		{
			using var retailStream = fileSystem.Open(expansion ? "aimd.ini" : "ai.ini");
			return IncludeReferencedTeams(map, new IniFile(retailStream));
		}

		// Include only referenced retail team definitions. Never embed the whole AI file.
		public static IniFile IncludeReferencedTeams(IniFile map, IniFile retail)
		{
			var needed = new HashSet<string>(map.GetSection("TeamTypes", true).Select(x => x.Value), StringComparer.OrdinalIgnoreCase);
			foreach (var row in map.GetSection("AITriggerTypes", true))
			{
				var f = row.Value.Split(',');
				if (f.Length != 18) throw new InvalidDataException("Invalid AI trigger field count.");
				needed.Add(f[1].Trim()); needed.Add(f[14].Trim());
			}
			needed.Remove("<none>");
			if (needed.Count > 256) throw new InvalidDataException("More than 256 referenced teams.");
			var added = new StringBuilder();
			var sections = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			var indexes = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
			void Index(string table, string key)
			{
				var original = map.GetSection(table, true);
				if (!indexes.TryGetValue(table, out var ids))
					indexes.Add(table, ids = new HashSet<string>(original.Select(row => row.Value), StringComparer.OrdinalIgnoreCase));
				if (!ids.Add(key))
					return;

				var indexKey = key;
				while (original.Contains(indexKey))
					indexKey = "_" + indexKey;
				added.Append('[').Append(table).AppendLine("]").Append(indexKey).Append('=').AppendLine(key);
			}
			IniSection Section(string key)
			{
				var own = map.GetSection(key, true);
				var fallback = retail.GetSection(key, true);
				if (!own.Any() && !fallback.Any()) throw new InvalidDataException("地图及原版AI配置缺少队伍定义：" + key);
				return own.Any() ? own : fallback;
			}
			void Include(string key, IniSection section)
			{
				if (!sections.Add(key) || map.GetSection(key, true).Any()) return;
				added.Append('[').Append(key).AppendLine("]");
				foreach (var row in section) added.Append(row.Key).Append('=').AppendLine(row.Value);
				if (added.Length > LegacyMapScenarioCompatibility.MaximumSourceBytes) throw new InvalidDataException("Referenced AI metadata exceeds 1MiB.");
			}
			var scriptRegistry = Registry("ScriptTypes");
			var teamRegistry = Registry("TeamTypes");
			string[] Registry(string table) => retail.GetSection(table, true).Concat(map.GetSection(table, true))
				.Select(row => row.Value).Where(id => !string.IsNullOrWhiteSpace(id) &&
					!id.Equals("none", StringComparison.OrdinalIgnoreCase) && !id.Equals("<none>", StringComparison.OrdinalIgnoreCase))
				.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

			var teams = new Queue<string>(needed.OrderBy(x => x, StringComparer.Ordinal));
			var scripts = new Queue<string>(map.GetSection("ScriptTypes", true).Select(row => row.Value));
			var visitedScripts = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			var scriptTargets = new SortedDictionary<int, string>();
			var teamTargets = new SortedDictionary<int, string>();
			while (teams.Count != 0 || scripts.Count != 0)
			{
				while (teams.TryDequeue(out var id))
				{
					var team = Section(id);
					Index("TeamTypes", id);
					Include(id, team);
					var task = team.GetValue("TaskForce", "<none>");
					var script = team.GetValue("Script", "<none>");
					if (task == "<none>" || script == "<none>")
						throw new InvalidDataException("AI队伍缺少任务编组或脚本：" + id);
					Index("TaskForces", task);
					Include(task, Section(task));
					scripts.Enqueue(script);
				}

				while (scripts.TryDequeue(out var id))
				{
					if (!visitedScripts.Add(id))
						continue;
					if (visitedScripts.Count > 512)
						throw new InvalidDataException("More than 512 referenced team scripts.");
					var script = Section(id);
					Index("ScriptTypes", id);
					Include(id, script);
					foreach (var (opcode, ordinal) in Switches(script))
					{
						var registry = opcode == 17 ? scriptRegistry : teamRegistry;
						if (ordinal < 0 || ordinal >= registry.Length)
							throw new InvalidDataException($"队伍脚本 {id} 的动作 {opcode} 引用了无效编号 {ordinal}。");
						var target = registry[ordinal];
						if (opcode == 17)
						{
							scriptTargets[ordinal] = target;
							scripts.Enqueue(target);
						}
						else
						{
							teamTargets[ordinal] = target;
							if (needed.Add(target))
							{
								if (needed.Count > 256)
									throw new InvalidDataException("More than 256 referenced teams.");
								teams.Enqueue(target);
							}
						}
					}
				}
			}

			void WriteTargets(string name, SortedDictionary<int, string> targets)
			{
				added.Append('[').Append(name).AppendLine("]");
				foreach (var target in targets)
					added.Append(target.Key.ToString(CultureInfo.InvariantCulture)).Append('=').AppendLine(target.Value);
			}

			WriteTargets(ScriptTargetSection, scriptTargets);
			WriteTargets(TeamTargetSection, teamTargets);
			using var first = new MemoryStream(Encoding.UTF8.GetBytes(LegacyMapScenarioCompatibility.Serialize(map, includeSwitchTargets: false)));
			using var second = new MemoryStream(Encoding.UTF8.GetBytes(added.ToString()));
			return new IniFile(first, second);
		}
	}
}
