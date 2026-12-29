using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using OpenRA.Graphics;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public static class LobbyFactionCatalog
	{
		public static Dictionary<string, LobbyFaction> Create(ActorInfo defaultWorld, ActorInfo mapWorld, string mode)
		{
			var world = mapWorld ?? defaultWorld;
			var catalog = world.TraitInfos<FactionInfo>().ToDictionary(f => f.InternalName,
				f => new LobbyFaction { Selectable = f.Selectable, Name = mode == "republic" && f.Name == "中国 / China" ? "faction-china-name" : f.Name, Side = f.Side, Description = f.Description, Icon = f.Icon });

			// Keep both IDs resolvable for existing rooms and saves. Only hide the
			// duplicate choice while a selectable Republic replacement is active.
			if (mode == "republic" && catalog.TryGetValue("cuba", out var replacement) &&
				replacement.Selectable && FlagImage("cuba", mode, replacement.Icon) == "china" &&
				catalog.TryGetValue("china", out var nativeChina))
				nativeChina.Selectable = false;

			return catalog;
		}

		public static string FlagImage(string faction, string mode, string icon = null) => icon ?? ( mode == "republic" && faction == "cuba" ? "china" : faction);

		public static string FlagCollection(string faction, string mode, bool hd, string icon = null) =>
			ResolveFlag(faction, mode, hd, icon).Collection;

		internal static (string Collection, string Image) ResolveFlag(string faction, string mode, bool hd,
			string icon = null, string modId = "ra2")
		{
			var image = FlagImage(faction, mode, icon);
			// Match the selected icon, including explicit overrides from imported profiles.
			// Cuba's Republic replacement retains its own Chinese emblem.
			if (modId == "ra2" && image is "russia" or "yuri")
			{
				var collection = image == "russia" ? "flags-russia-hd" : "flags-yuri-hd";
				// Old profiles have no dedicated Yuri flag and may still expose
				// the square, matted Soviet sheet. Use their legacy art in that case.
				var atlases = ChromeProvider.Collections;
				if (atlases == null || (EastAsiaChrome.Has(collection, image) &&
					atlases[collection].Regions[image].Width > atlases[collection].Regions[image].Height))
					return (collection, image);

				// The classic Yuri slot aliases the random-Soviet question mark.
				return (image == "yuri" || hd ? "flags-hd" : "flags", image);
			}

			var frontier = EastAsiaChrome.IsFrontier(image);
			if (modId == "ra2" && (frontier || image == "japan" || (image == "china" && faction == "china")))
			{
				var normal = frontier ? "flags-frontiers" : "flags-eastasia";
				var high = frontier ? "flags-frontiers-hd" : "flags-eastasia-hd";
				var preferred = hd ? high : normal;
				if (EastAsiaChrome.Has(preferred, image))
					return (preferred, image);

				var fallback = hd ? normal : high;
				if (EastAsiaChrome.Has(fallback, image))
					return (fallback, image);

				// Older manifests lack the new icons. Keep a profile's own legacy region if supplied.
				if (image == "japan" || (frontier && !EastAsiaChrome.Has(hd ? "flags-hd" : "flags", image)))
					image = "Random";
			}

			return (modId == "ra2" && image == "china" ? "flags-china-hd" : hd ? "flags-hd" : "flags", image);
		}
	}

	// ChromeProvider creates new collection objects on every mod reload. Cache
	// the mount check per atlas to keep filesystem access out of draw loops.
	static class EastAsiaChrome
	{
		public static readonly IReadOnlyList<string> Frontiers =
			System.Array.AsReadOnly(new[] { "vietnam", "india", "mongolia", "turkey" });

		public static bool IsFrontier(string country) => Frontiers.Contains(country);

		sealed class Source
		{
			public readonly bool Mounted;
			public Source(ChromeProvider.Collection atlas)
			{
				var files = Game.ModData?.DefaultFileSystem;
				bool Available(string path) => string.IsNullOrEmpty(path) || files == null || files.Exists(path);
				Mounted = !string.IsNullOrEmpty(atlas.Image) && Available(atlas.Image) &&
					Available(atlas.Image2x) && Available(atlas.Image3x);
			}
		}

		static readonly ConditionalWeakTable<ChromeProvider.Collection, Source> Sources = new();

		public static bool Has(string collection, string image) =>
			ChromeProvider.Collections?.TryGetValue(collection, out var atlas) == true &&
			atlas.Regions.ContainsKey(image) && Sources.GetValue(atlas, static a => new Source(a)).Mounted;

		public static bool HasProductionGrid(string collection) =>
			Has(collection, "one-column") && Has(collection, "two-column") && Has(collection, "three-column");
	}
}
