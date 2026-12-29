#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using OpenRA.FileSystem;
using OpenRA.Primitives;

namespace OpenRA.Graphics
{
	[Flags]
	public enum PanelSides
	{
		Left = 1,
		Top = 2,
		Right = 4,
		Bottom = 8,
		Center = 16,

		Edges = Left | Top | Right | Bottom,
		All = Edges | Center,
	}

	public static class PanelSidesExts
	{
		public static bool HasSide(this PanelSides self, PanelSides m)
		{
			// PERF: Enum.HasFlag is slower and requires allocations.
			return (self & m) == m;
		}
	}

	public static class ChromeProvider
	{
		public class Collection
		{
			public readonly string Image = null;
			public readonly string Image2x = null;
			public readonly string Image3x = null;

			public readonly int[] PanelRegion = null;
			public readonly PanelSides PanelSides = PanelSides.All;
			public readonly Dictionary<string, Rectangle> Regions = new();

			public Sheet LoadSheet(string image, Stream stream) =>
				new Sheet(SheetType.BGRA, stream, image == "soviet-console.png"
					? ClearConsoleMatte : EastAsiaSidebarAlpha.ForImage(image, Regions));

			// Collections share a sheet, independent of which control is loaded first.
			// Only the original padded BGRA atlas has these eight measured silhouettes.
			static void ClearConsoleMatte(byte[] pixels, Size size)
			{
				if (size.Width != 2048 || size.Height != 2048 ||
					Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(pixels)) !=
						"CB8825AB40BF76F07B77502BD93FEE41C70F750D8E0DB497D11DF40AD65D5773")
					return;

				void Corner(int x, int y, int dx, int dy, int cut)
				{
					for (var row = 0; row < cut; row++)
					{
						var offset = 4 * (size.Width * (y + row * dy) + x);
						for (var col = 0; col < cut - row; col++, offset += 4 * dx)
						{
							// Keep the antialiased boundary premultiplied for linear filtering.
							if (col + row == cut - 1)
								for (var i = 0; i < 4; i++)
									pixels[offset + i] >>= 1;
							else
								Array.Clear(pixels, offset, 4);
						}
					}
				}

				void Panel(int x, int y, int width, int height, int tl, int tr, int bl, int br)
				{
					Corner(x, y, 1, 1, tl);
					Corner(x + width - 1, y, -1, 1, tr);
					Corner(x, y + height - 1, 1, -1, bl);
					Corner(x + width - 1, y + height - 1, -1, -1, br);
				}

				Panel(17, 119, 597, 206, 33, 32, 33, 33);
				Panel(640, 117, 597, 208, 34, 34, 32, 34);
				Panel(17, 391, 597, 207, 34, 33, 32, 32);
				Panel(640, 390, 598, 208, 34, 34, 32, 33);
				Panel(17, 667, 596, 194, 28, 28, 28, 28);
				Panel(640, 667, 598, 194, 28, 29, 28, 29);
				Panel(17, 933, 597, 206, 32, 30, 32, 32);
				Panel(641, 933, 595, 206, 30, 30, 31, 31);
			}
		}

		public static IReadOnlyDictionary<string, Collection> Collections => collections;
		public static bool IsReady { get; private set; }
		public static string PendingImage { get; private set; }
		static Dictionary<string, Collection> collections;
		static Dictionary<string, (Sheet Sheet, int Density)> cachedSheets;
		static Dictionary<string, Dictionary<string, Sprite>> cachedSprites;
		static Dictionary<string, Sprite[]> cachedPanelSprites;
		static Dictionary<Collection, (Sheet Sheet, int)> cachedCollectionSheets;

		static IReadOnlyFileSystem fileSystem;
		static float dpiScale = 1;
		static Sheet missingArtSheet;
		static Sprite missingArtSprite;
		static readonly HashSet<string> missingArtReports = new();

		// UI decoration may degrade without changing simulation or save state.
		public static Sprite MissingArtSprite
		{
			get
			{
				if (missingArtSprite == null)
				{
					missingArtSheet = new Sheet(SheetType.BGRA, new Size(1, 1));
					missingArtSheet.GetData()[3] = 255;
					missingArtSprite = new Sprite(missingArtSheet, new Rectangle(0, 0, 1, 1), TextureChannel.RGBA);
				}

				return missingArtSprite;
			}
		}

		public static void ReportMissingArt(string identity)
		{
			// Bound both retained identities and log volume during repeated draws.
			if (missingArtReports.Count < 256 && missingArtReports.Add(identity))
				Log.Write("debug", $"UI artwork unavailable, using black fallback: {identity}");
		}

		static Sprite[] MissingPanel(string identity)
		{
			ReportMissingArt(identity);
			return new[] { null, null, null, null, MissingArtSprite, null, null, null, null };
		}

		// Count the owned image cache once, without double-counting collection aliases.
		// This color-pixel estimate excludes driver overhead and is not total GPU RSS.
		public static (int Sheets, int Sprites, int PanelSprites, int CollectionAliases, long ColorPixelEstimateBytes) GetCacheSnapshot()
		{
			long colorPixelEstimateBytes = 0;
			if (cachedSheets != null)
				foreach (var cached in cachedSheets.Values)
					colorPixelEstimateBytes += 4L * (cached.Sheet?.Size.Width ?? 0) * (cached.Sheet?.Size.Height ?? 0);

			var sprites = 0;
			if (cachedSprites != null)
				foreach (var collection in cachedSprites.Values)
					sprites += collection.Count;

			var panelSprites = 0;
			if (cachedPanelSprites != null)
				foreach (var panel in cachedPanelSprites.Values)
					panelSprites += panel.Length;

			return (cachedSheets?.Count ?? 0, sprites, panelSprites, cachedCollectionSheets?.Count ?? 0, colorPixelEstimateBytes);
		}

		public static void Initialize(ModData modData)
		{
			PendingImage = null;
			Deinitialize();

			// Load higher resolution images if available on HiDPI displays
			if (Game.Renderer != null)
				dpiScale = IosMemoryPolicy.Current.TextureScale(Game.Renderer.WindowScale);

			fileSystem = modData.DefaultFileSystem;
			collections = new Dictionary<string, Collection>();
			cachedSheets = new Dictionary<string, (Sheet, int)>();
			cachedSprites = new Dictionary<string, Dictionary<string, Sprite>>();
			cachedPanelSprites = new Dictionary<string, Sprite[]>();
			cachedCollectionSheets = new Dictionary<Collection, (Sheet, int)>();

			var stringPool = new HashSet<string>(); // Reuse common strings in YAML
			var chrome = MiniYaml.Merge(modData.Manifest.Chrome
				.Select(s => MiniYaml.FromStream(fileSystem.Open(s), s, stringPool: stringPool)));

			foreach (var c in chrome)
				if (!c.Key.StartsWith('^'))
					LoadCollection(c.Key, c.Value);

			IsReady = true;
		}

		public static void Deinitialize()
		{
			IsReady = false;
			missingArtSheet?.Dispose();
			missingArtSheet = null;
			missingArtSprite = null;
			missingArtReports.Clear();
			if (cachedSheets != null)
				foreach (var sheet in cachedSheets.Values)
					sheet.Sheet?.Dispose();

			collections = null;
			cachedSheets = null;
			cachedSprites = null;
			cachedPanelSprites = null;
			cachedCollectionSheets = null;
		}

		static void LoadCollection(string name, MiniYaml yaml)
		{
			Game.ModData.LoadScreen?.Display();
			collections.Add(name, FieldLoader.Load<Collection>(yaml));
		}

		static (Sheet Sheet, int Density) SheetForCollection(Collection c)
		{
			// Outer cache avoids recalculating image names
			if (!cachedCollectionSheets.TryGetValue(c, out (Sheet, int) sheetDensity))
			{
				var image = c.Image;
				var density = 1;
				if (dpiScale > 2 && !string.IsNullOrEmpty(c.Image3x))
				{
					image = c.Image3x;
					density = 3;
				}
				else if (dpiScale > 1 && !string.IsNullOrEmpty(c.Image2x))
				{
					image = c.Image2x;
					density = 2;
				}

				if (string.IsNullOrEmpty(image))
				{
					ReportMissingArt("collection without an image");
					cachedCollectionSheets.Add(c, (null, 1));
					return (null, 1);
				}

				// Inner cache makes sure we share sheets between collections
				if (!cachedSheets.TryGetValue(image, out sheetDensity))
				{
					PendingImage = image;
					Sheet sheet = null;
					try
					{
						using var stream = fileSystem.Open(image);
						sheet = c.LoadSheet(image, stream);
					}
					catch (Exception error) when (error is IOException || error is InvalidDataException || error is UnauthorizedAccessException)
					{
						ReportMissingArt($"{image} ({error.GetType().Name})");
					}

					if (sheet != null)
						sheet.GetTexture().ScaleFilter = TextureScaleFilter.Linear;

					sheetDensity = (sheet, density);
					cachedSheets.Add(image, sheetDensity);
					PendingImage = null;
				}

				cachedCollectionSheets.Add(c, sheetDensity);
			}

			return sheetDensity;
		}

		public static Sprite GetImage(string collectionName, string imageName)
		{
			var image = TryGetImage(collectionName, imageName);
			if (image == null)
			{
				ReportMissingArt($"{collectionName}/{imageName}");
				return MissingArtSprite;
			}

			return image;
		}

		public static string ResolveMenuCollection(string name, MenuThemeMode theme)
		{
			if (theme != MenuThemeMode.TacticalRounded || string.IsNullOrEmpty(name) || name.StartsWith("tactical-theme-", StringComparison.Ordinal))
				return name;
			// Only explicitly registered counterparts are used by MenuCollection.
			// This permits global menu coverage without touching production or unit art.
			if (name.StartsWith("lobby-metal-", StringComparison.Ordinal) || name.StartsWith("cc-", StringComparison.Ordinal) ||
				name.StartsWith("settings-", StringComparison.Ordinal) || name.StartsWith("thanks-", StringComparison.Ordinal) ||
				name.StartsWith("dialog", StringComparison.Ordinal) || name == "menu-panel" || name.StartsWith("menu-button", StringComparison.Ordinal) ||
				name == "button" || name.StartsWith("button-", StringComparison.Ordinal) ||
				name.StartsWith("textfield", StringComparison.Ordinal) || name.StartsWith("scrollpanel", StringComparison.Ordinal) ||
				name.StartsWith("checkbox", StringComparison.Ordinal))
				return "tactical-theme-" + name;
			return name;
		}

		static string MenuCollection(string name)
		{
			var themed = ResolveMenuCollection(name, Game.Settings?.Game.MenuTheme ?? MenuThemeMode.SovietMetal);
			return themed != name && collections.ContainsKey(themed) ? themed : name;
		}

		public static Sprite TryGetImage(string collectionName, string imageName)
		{
			if (string.IsNullOrEmpty(collectionName) || collections == null)
				return null;

			if (string.IsNullOrEmpty(imageName))
				return null;

			var themedCollection = MenuCollection(collectionName);
			// Panel-only counterparts must not hide glyphs held in the same original collection.
			if (themedCollection != collectionName && collections[themedCollection].Regions.ContainsKey(imageName))
				collectionName = themedCollection;

			// Cached sprite
			if (cachedSprites.TryGetValue(collectionName, out var cachedCollection) && cachedCollection.TryGetValue(imageName, out var sprite))
				return sprite;

			if (!collections.TryGetValue(collectionName, out var collection))
				return null;

			if (!collection.Regions.TryGetValue(imageName, out var mi))
				return null;

			// Cache the sprite
			var sheetDensity = SheetForCollection(collection);
			if (cachedCollection == null)
			{
				cachedCollection = new Dictionary<string, Sprite>();
				cachedSprites.Add(collectionName, cachedCollection);
			}

			var image = sheetDensity.Sheet == null ? MissingArtSprite :
				new Sprite(sheetDensity.Sheet, sheetDensity.Density * mi, TextureChannel.RGBA, 1f / sheetDensity.Density);
			cachedCollection.Add(imageName, image);

			return image;
		}

		public static bool IsTransparentPanel(string name)
		{
			if (string.IsNullOrEmpty(name)) return true;
			return name == "none" || name == "\"\"" ||
				name.StartsWith("none-", StringComparison.Ordinal) || name.StartsWith("\"\"-", StringComparison.Ordinal);
		}

		public static Sprite[] GetPanelImages(string collectionName)
		{
			var panel = TryGetPanelImages(collectionName);
			if (panel == null)
				return MissingPanel(collectionName);

			return panel;
		}

		public static Sprite[] TryGetPanelImages(string collectionName)
		{
			if (IsTransparentPanel(collectionName))
				return Array.Empty<Sprite>();

			if (string.IsNullOrEmpty(collectionName) || collections == null)
				return null;

			collectionName = MenuCollection(collectionName);

			// Cached sprite
			if (cachedPanelSprites.TryGetValue(collectionName, out var cachedSprites))
				return cachedSprites;

			if (!collections.TryGetValue(collectionName, out var collection))
				return null;

			Sprite[] sprites;
			if (collection.PanelRegion != null)
			{
				if (collection.PanelRegion.Length != 8)
				{
					Log.Write("debug", $"Collection '{collectionName}' does not define a valid PanelRegion");
					return null;
				}

				// Cache the sprites
				var sheetDensity = SheetForCollection(collection);
				if (sheetDensity.Sheet == null)
				{
					sprites = MissingPanel(collectionName);
					cachedPanelSprites.Add(collectionName, sprites);
					return sprites;
				}

				var pr = collection.PanelRegion;
				var ps = collection.PanelSides;

				var sides = new (PanelSides PanelSides, Rectangle Bounds)[]
				{
					(PanelSides.Top | PanelSides.Left, new Rectangle(pr[0], pr[1], pr[2], pr[3])),
					(PanelSides.Top, new Rectangle(pr[0] + pr[2], pr[1], pr[4], pr[3])),
					(PanelSides.Top | PanelSides.Right, new Rectangle(pr[0] + pr[2] + pr[4], pr[1], pr[6], pr[3])),
					(PanelSides.Left, new Rectangle(pr[0], pr[1] + pr[3], pr[2], pr[5])),
					(PanelSides.Center, new Rectangle(pr[0] + pr[2], pr[1] + pr[3], pr[4], pr[5])),
					(PanelSides.Right, new Rectangle(pr[0] + pr[2] + pr[4], pr[1] + pr[3], pr[6], pr[5])),
					(PanelSides.Bottom | PanelSides.Left, new Rectangle(pr[0], pr[1] + pr[3] + pr[5], pr[2], pr[7])),
					(PanelSides.Bottom, new Rectangle(pr[0] + pr[2], pr[1] + pr[3] + pr[5], pr[4], pr[7])),
					(PanelSides.Bottom | PanelSides.Right, new Rectangle(pr[0] + pr[2] + pr[4], pr[1] + pr[3] + pr[5], pr[6], pr[7]))
				};

				sprites = sides
					.Select(x =>
						ps.HasSide(x.PanelSides)
							? new Sprite(sheetDensity.Sheet, sheetDensity.Density * x.Bounds, TextureChannel.RGBA, 1f / sheetDensity.Density)
							: null)
					.ToArray();
			}
			else
			{
				// PERF: We don't need to search for images if there are no definitions.
				// PERF: It's more efficient to send an empty array rather than an array of 9 nulls.
				if (collection.Regions.Count == 0)
					return Array.Empty<Sprite>();

				// Support manual definitions for unusual dialog layouts
				sprites = new[]
				{
					TryGetImage(collectionName, "corner-tl"),
					TryGetImage(collectionName, "border-t"),
					TryGetImage(collectionName, "corner-tr"),
					TryGetImage(collectionName, "border-l"),
					TryGetImage(collectionName, "background"),
					TryGetImage(collectionName, "border-r"),
					TryGetImage(collectionName, "corner-bl"),
					TryGetImage(collectionName, "border-b"),
					TryGetImage(collectionName, "corner-br")
				};
			}

			if (sprites.Length > 0 && sprites.All(sprite => sprite == null))
				sprites = MissingPanel(collectionName);

			cachedPanelSprites.Add(collectionName, sprites);
			return sprites;
		}

		public static Size GetMinimumPanelSize(string collectionName)
		{
			if (string.IsNullOrEmpty(collectionName))
				return new Size(0, 0);

			if (!collections.TryGetValue(collectionName, out var collection))
			{
				Log.Write("debug", $"Could not find collection '{collectionName}'");
				return new Size(0, 0);
			}

			if (collection.PanelRegion == null || collection.PanelRegion.Length != 8)
			{
				Log.Write("debug", $"Collection '{collectionName}' does not define a valid PanelRegion");
				return new Size(0, 0);
			}

			var pr = collection.PanelRegion;
			return new Size(pr[2] + pr[6], pr[3] + pr[7]);
		}

		public static void SetDPIScale(float scale)
		{
			scale = IosMemoryPolicy.Current.TextureScale(scale);
			if (dpiScale == scale)
				return;

			dpiScale = scale;

			// Clear the sprite caches so the new artwork can be loaded
			// Sheets are not cleared: we assume that the extra memory overhead
			// of having the same sheet in memory in multiple DPIs is better than
			// the overhead of having to dispose and reload everything.
			// Changing the DPI scale is rare, but if it does happen then there
			// is a reasonable chance that it may happen again this session.
			cachedSprites.Clear();
			cachedPanelSprites.Clear();
			cachedCollectionSheets.Clear();
		}
	}
}
