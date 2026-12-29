using System;
using System.Linq;
namespace OpenRA.Mods.Common.Widgets.Logic
{
	public static class ReplayRecordPresentation
	{
		public static string Matchup(GameInformation info, Func<GameInformation.Player, string> name) =>
			string.Join("  vs  ", info.Players.Select((p, i) => (Player: p, Group: p.Team > 0 ? p.Team : -i - 1))
				.GroupBy(p => p.Group).Select(g => string.Join("、", g.Select(p => name(p.Player)))));
		public static bool Matches(string query, GameInformation info, string filename, Func<GameInformation.Player, string> name, string displayMapTitle = null)
		{
			if (string.IsNullOrWhiteSpace(query)) return true;
			var text = $"{info.MapTitle} {displayMapTitle} {filename} " + string.Join(" ", info.Players.Select(p => $"{name(p)} {p.FactionName}"));
			return query.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(term => text.Contains(term, StringComparison.OrdinalIgnoreCase));
		}
	}
}
