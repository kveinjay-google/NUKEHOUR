using System;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	// Presentation only: calculated from existing counters when the results page opens.
	// Never feeds simulation, veterancy, matchmaking or synchronized player experience.
	public static class MatchRating
	{
		// Reserve the scrollbar and both content borders before positioning right-aligned values.
		public static int ContentWidth(int width, int scrollbar, int border) =>
			Math.Max(1, width - Math.Max(0, scrollbar) - 2 * Math.Max(0, border) - 16);

		public static int Calculate(bool won, int destroyed, int lost, int earned, int spent)
		{
			var kills = (long)Math.Max(0, destroyed);
			var losses = (long)Math.Max(0, lost);
			var income = (long)Math.Max(0, earned);
			var expenditure = (long)Math.Max(0, spent);
			var combat = kills + losses == 0 ? 0 : 400 * kills / (kills + losses);
			var economy = income == 0 ? 0 : 200 * Math.Min(income, expenditure) / income;
			return (won ? 400 : 0) + (int)combat + (int)economy;
		}

		public static int ChartWidth(int value, int maximum, int width) =>
			maximum <= 0 || width <= 0 ? 0 : (int)((long)Math.Clamp(value, 0, maximum) * width / maximum);

		public static bool CanShowPlayer(bool gameOver, bool isLocal) => gameOver || isLocal;
	}
}
