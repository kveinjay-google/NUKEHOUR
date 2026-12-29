#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version.
 */
#endregion

using System;
using System.Linq;
using OpenRA.Mods.Common.FileFormats;

namespace OpenRA.Mods.RA2.Missions
{
	public static class Ra2MissionHouseReference
	{
		static readonly string[] OriginalCountries =
		{
			"Americans", "Alliance", "French", "Germans", "British", "Africans", "Arabs",
			"Confederation", "Russians", "GDI", "Nod", "Neutral", "Special"
		};

		static readonly string[] ExpansionCountries =
		{
			"Americans", "Alliance", "French", "Germans", "British", "Africans", "Arabs",
			"Confederation", "Russians", "YuriCountry", "GDI", "Nod", "Neutral", "Special"
		};

		public static string Resolve(IniFile mission, string reference, bool retailExpansion = false)
		{
			if (mission == null || string.IsNullOrWhiteSpace(reference) ||
				reference.Equals("<none>", StringComparison.OrdinalIgnoreCase))
				return null;

			var houses = mission.GetSection("Houses", true);
			if (int.TryParse(reference, out var index))
			{
				// Numeric trigger references address country types, not the map's house list.
				// YR inserts YuriCountry before GDI/Nod/Neutral/Special; its custom countries
				// therefore begin at 14, even on maps containing only custom houses.
				var builtinCountries = retailExpansion ? ExpansionCountries : OriginalCountries;
				if (index < 0)
					return null;
				if (index < builtinCountries.Length)
					return ResolveCountryHouse(mission, houses.Select(entry => entry.Value), builtinCountries[index]);

				var countryIndex = index - builtinCountries.Length;
				var country = mission.GetSection("Countries", true).FirstOrDefault(entry =>
					int.TryParse(entry.Key, out var candidate) && candidate == countryIndex).Value;
				return ResolveCountryHouse(mission, houses.Select(entry => entry.Value), country);
			}

			var direct = houses.Select(entry => entry.Value).FirstOrDefault(house =>
				house.Equals(reference, StringComparison.OrdinalIgnoreCase));
			if (!string.IsNullOrWhiteSpace(direct))
				return direct;

			return ResolveCountryHouse(mission, houses.Select(entry => entry.Value), reference);
		}

		static string ResolveCountryHouse(IniFile mission, System.Collections.Generic.IEnumerable<string> houses,
			string country)
		{
			if (string.IsNullOrWhiteSpace(country))
				return null;

			return houses.FirstOrDefault(house => mission.GetSection(house, true).GetValue("Country", house)
				.Equals(country, StringComparison.OrdinalIgnoreCase));
		}
	}
}
