using System;
using System.Collections.Generic;
using System.Linq;
namespace OpenRA.Mods.Common
{
	// Presentation-only aliases: never rewrite map UIDs, imported maps or replay metadata.
	public sealed class ReplayMapTitleCatalog : IGlobalModData
	{
		readonly Dictionary<string, string> titles = new(StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<string, string> skirmishTitles = new(StringComparer.OrdinalIgnoreCase);
		readonly Dictionary<string, string> skirmishVariants = new(StringComparer.OrdinalIgnoreCase);
		public IEnumerable<string> FluentKeys => titles.Values.Concat(skirmishTitles.Values).Concat(skirmishVariants.Values).Distinct();
		public ReplayMapTitleCatalog() { }
		public ReplayMapTitleCatalog(MiniYaml yaml)
		{
			var entries = yaml.Nodes.FirstOrDefault(n => n.Key == "Titles")?.Value.Nodes;
			if (entries != null)
				foreach (var entry in entries) titles.Add(entry.Key, entry.Value.Value);
			var skirmish = yaml.Nodes.FirstOrDefault(n => n.Key == "SkirmishTitles")?.Value.Nodes;
			if (skirmish != null)
				foreach (var entry in skirmish) skirmishTitles.Add(entry.Key, entry.Value.Value);
			var variants = yaml.Nodes.FirstOrDefault(n => n.Key == "SkirmishVariants")?.Value.Nodes;
			if (variants != null)
				foreach (var entry in variants) skirmishVariants.Add(entry.Key, entry.Value.Value);
		}
		public string ResolveKey(string title, bool campaign)
		{
			if (string.IsNullOrWhiteSpace(title)) return null;
			var stem = TitleStem(title);
			return (campaign ? titles : skirmishTitles).TryGetValue(stem, out var key) ? key : null;
		}


		static string TitleStem(string title) => new[] { ".map", ".mpr", ".yrm" }
			.Any(extension => title.EndsWith(extension, StringComparison.OrdinalIgnoreCase)) ? title[..^4] : title;

		public string ResolveVariantKey(string title, bool campaign, string author)
		{
			if (campaign || string.IsNullOrWhiteSpace(title) ||
				!string.Equals(author, "Westwood Studios", StringComparison.OrdinalIgnoreCase)) return null;
			return skirmishVariants.TryGetValue(TitleStem(title), out var key) ? key : null;
		}

		// Only importer-owned retail aliases can share a presentation identity.
		// Keep all packages/UIDs available for saves and joining existing rooms.
		public string ListIdentity(string uid, string title, string author, string packageName,
			int players, string terrain, string geometry)
		{
			var name = System.IO.Path.GetFileName(packageName ?? string.Empty);
			var importedRetail = name.StartsWith("retail-multi-", StringComparison.OrdinalIgnoreCase) ||
				name.StartsWith("retail-multimd-", StringComparison.OrdinalIgnoreCase);
			var alias = ResolveKey(title, false);
			if (!importedRetail || alias == null ||
				!string.Equals(author, "Westwood Studios", StringComparison.OrdinalIgnoreCase))
				return "uid:" + uid;
			// A localized title is not a content identity: standard, Megawealth and Duel
			// maps can share title, dimensions and spawns but have different economies.
			// Collapse only the corresponding RA2/YR identifier, never a whole title group.
			var stem = TitleStem(title).ToLowerInvariant();
			if (stem.StartsWith("x", StringComparison.Ordinal) &&
				skirmishTitles.TryGetValue(stem[1..], out var originalAlias) && originalAlias == alias)
				stem = stem[1..];
			return $"retail:{alias}|{stem}|{players}|{terrain}|{geometry}";
		}

		public string ResolveDisplayKey(string title, bool campaign, string author, string language)
		{
			// Only known retail titles are aliases. Preserve custom titles and the English UI.
			if (!campaign && (!string.Equals(author, "Westwood Studios", StringComparison.OrdinalIgnoreCase) ||
				!string.Equals(language, "zh-CN", StringComparison.OrdinalIgnoreCase)))
				return null;
			return ResolveKey(title, campaign);
		}

		public string DisplayTitle(MapPreview map)
		{
			if (map == null) return string.Empty;
			var campaign = map.Categories.Any(c => string.Equals(c, "Campaign", StringComparison.OrdinalIgnoreCase));
			return DisplayTitle(map.Title, campaign, map.Author);
		}

		public string DisplayTitle(string title, bool campaign, string author)
		{
			var key = ResolveDisplayKey(title, campaign, author, FluentProvider.CurrentLanguage);
			var display = key != null && FluentProvider.TryGetMessage(key, out var translated) ? translated : title ?? string.Empty;
			var variant = ResolveVariantKey(title, campaign, author);
			return variant != null && FluentProvider.TryGetMessage(variant, out var suffix) ? $"{display} ({suffix})" : display;
		}

	}
}
