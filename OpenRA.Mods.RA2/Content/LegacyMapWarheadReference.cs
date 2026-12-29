using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Mods.Common.FileFormats;

namespace OpenRA.Mods.RA2.Content
{
	public static class LegacyMapWarheadReference
	{
		public static string Resolve(IniFile retailRules, IniFile map, int index)
		{
			if (index < 0)
				return null;

			// Read the declared warhead registration order, with scenario additions last.
			// This is not a weapon index. Action 42 uses a WeaponType selector in FinalAlert.
			return Names(retailRules).Concat(Names(map))
				.Distinct(StringComparer.OrdinalIgnoreCase).ElementAtOrDefault(index);
		}

		static IEnumerable<string> Names(IniFile source) =>
			source?.GetSection("Warheads", true).Select(row => row.Value.Trim())
				.Where(name => name.Length != 0 && !name.Equals("<none>", StringComparison.OrdinalIgnoreCase))
			?? Enumerable.Empty<string>();
	}
}
