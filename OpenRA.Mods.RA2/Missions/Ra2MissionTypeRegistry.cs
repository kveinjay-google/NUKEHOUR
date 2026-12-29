using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using OpenRA.Mods.Common.FileFormats;

namespace OpenRA.Mods.RA2.Missions
{
	public static class Ra2MissionTypeRegistry
	{
		// The base game registers these categories into one shared array, but looks up
		// existing types in the category-specific arrays before appending.
		static readonly string[] BaseGameCategories = { "BuildingTypes", "VehicleTypes", "AircraftTypes", "InfantryTypes" };

		public static string[] BuildBaseGameShared(params IniFile[] layers)
		{
			var result = new List<string>();
			var registered = BaseGameCategories.ToDictionary(category => category,
				_ => new HashSet<string>(StringComparer.OrdinalIgnoreCase));

			void Register(string category, string name)
			{
				name = name.Trim();
				if (name.Length > 0 && !name.Equals("none", StringComparison.OrdinalIgnoreCase) &&
					!name.Equals("<none>", StringComparison.OrdinalIgnoreCase) && registered[category].Add(name))
					result.Add(name);
			}

			foreach (var layer in layers)
			{
				if (layer == null)
					continue;

				var general = layer.GetSection("General", true);
				Register("VehicleTypes", general.GetValue("LargeVisceroid", ""));
				Register("VehicleTypes", general.GetValue("SmallVisceroid", ""));
				foreach (var category in BaseGameCategories)
					foreach (var type in layer.GetSection(category, true))
						Register(category, type.Value);
			}

			return result.ToArray();
		}

		internal static string ResolveSharedType(string value, bool expansion, Func<string[]> baseGameTypes)
		{
			if (!expansion && int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var index))
			{
				if (index < 0)
					return null;

				var types = baseGameTypes();
				return index < types.Length ? types[index] : null;
			}

			return value;
		}

		internal static string[] LoadBaseGameShared(OpenRA.FileSystem.IReadOnlyFileSystem files, IniFile map)
		{
			if (!files.TryOpen("rules.ini", out var rules))
				return Array.Empty<string>();

			using (rules)
			{
				IniFile languageRules = null;
				if (files.TryOpen("langrule.ini", out var language))
					using (language)
						languageRules = new IniFile(language);

				return BuildBaseGameShared(new IniFile(rules), languageRules, map);
			}
		}

		// Retail registries assign indices to unique IDs in registration order.
		// Map IDs append; numeric INI keys are labels, not runtime indices.
		// Deduplicate retail IDs before OpenRA alias normalization.
		public static string[] Build(IEnumerable<string> rules, IEnumerable<string> map)
		{
			var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			return rules.Concat(map).Select(s => s.Trim())
				.Where(s => s.Length > 0 && seen.Add(s)).Select(Ra2ActorTypeCatalog.Normalize).ToArray();
		}
	}
}
