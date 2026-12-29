using System;
namespace OpenRA.Mods.Common.Widgets.Logic
{
	public static class ReplayCoverPolicy
	{
		public static string Select(string tileset, string title)
		{
			var terrain = (tileset ?? "").ToUpperInvariant();
			if (terrain == "SNOW") return "snow";
			if (terrain == "DESERT") return "desert";
			if (terrain == "URBAN" || terrain == "NEWURBAN") return "city";
			if (terrain == "TEMPERATE")
			{
				if ((title ?? "").Contains("海岛", StringComparison.Ordinal) ||
					(title ?? "").Contains("island", StringComparison.OrdinalIgnoreCase)) return "island";
				return "grass";
			}
			return "generic";
		}
	}
}
