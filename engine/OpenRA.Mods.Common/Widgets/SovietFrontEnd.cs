// Copyright (c) NUKE HOUR contributors. Licensed under GPL-3.0-or-later.
using System;
using OpenRA.Graphics;
using OpenRA.Primitives;

namespace OpenRA.Mods.Common.Widgets
{
	// Menus use the same material roles whether they come from YAML, the lobby's
	// dynamic widgets or a popup. Never intercept gameplay art or custom emblems.
	public static class SovietFrontEnd
	{
		// 2108 x 376 region of nh-front-logo.png. Split inside the 66 px
		// gutter between E and H. Both words retain the exact same scale.
		internal const int WordBreak = 1008;
		internal const int WordSpace = 112;
		const int BrandWidth = 2108;
		const int BrandHeight = 376;

		sealed class WordPair
		{
			public readonly Sprite Nuke, Hour;
			public WordPair(Sprite source)
			{
				var b = source.Bounds;
				Sprite Slice(int left, int right) => new Sprite(source.Sheet,
					Rectangle.FromLTRB(left, b.Top, right, b.Bottom), source.ZRamp,
					source.Offset, source.Channel, source.BlendMode);
				Nuke = Slice(b.Left, b.Left + WordBreak);
				Hour = Slice(b.Left + WordBreak, b.Right);
			}
		}

		static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Sprite, WordPair> Words = new();

		internal static (float X, float Y, float Scale) BrandFit(Rectangle box, bool centered)
		{
			var scale = Math.Min(box.Width / (float)(BrandWidth + WordSpace), box.Height / (float)BrandHeight);
			var x = box.X + (centered ? (box.Width - (BrandWidth + WordSpace) * scale) / 2 : 0);
			return (x, box.Y + (box.Height - BrandHeight * scale) / 2, scale);
		}

		public static void DrawBrand(Sprite art, Rectangle box, bool centered)
		{
			if (box.Width <= 0 || box.Height <= 0 || art == null || ReferenceEquals(art, ChromeProvider.MissingArtSprite))
				return;
			if (art.Bounds.Width != BrandWidth || art.Bounds.Height != BrandHeight)
			{
				// A replacement texture need not share this word boundary.
				var fit = Math.Min(box.Width / art.Size.X, box.Height / art.Size.Y);
				var size = new float2(art.Size.X * fit, art.Size.Y * fit);
				WidgetUtils.DrawSprite(art, new float2(box.X + (centered ? (box.Width - size.X) / 2 : 0),
					box.Y + (box.Height - size.Y) / 2), size);
				return;
			}

			var words = Words.GetValue(art, static source => new WordPair(source));
			var (x, y, scale) = BrandFit(box, centered);
			WidgetUtils.DrawSprite(words.Nuke, new float2(x, y), new float2(WordBreak * scale, BrandHeight * scale));
			WidgetUtils.DrawSprite(words.Hour, new float2(x + (WordBreak + WordSpace) * scale, y),
				new float2((BrandWidth - WordBreak) * scale, BrandHeight * scale));
		}


		internal enum Material { Original, Scene, Panel, Row, Header, Primary, Fill, Track, Tab, Rule }
		internal static readonly Color Ivory = Rgb(249, 242, 222);
		static readonly Color Ember = Rgb(236, 85, 45);
		static readonly Color Edge = Rgb(61, 62, 59);
		static Color Rgb(int r, int g, int b) => Color.FromArgb(255, r, g, b);

		internal static Material Resolve(string key)
		{
			if (string.IsNullOrEmpty(key))
				return Material.Original;
			var name = key.AsSpan();
			// Selector variants are appended first and may coexist with pointer state.
			if (name.EndsWith("-disabled", StringComparison.Ordinal)) name = name[..^9];
			else if (name.EndsWith("-hover", StringComparison.Ordinal)) name = name[..^6];
			else if (name.EndsWith("-pressed", StringComparison.Ordinal)) name = name[..^8];
			else if (name.EndsWith("-focused", StringComparison.Ordinal)) name = name[..^8];
			if (name.EndsWith("-highlighted", StringComparison.Ordinal)) name = name[..^12];
			return (name.Length == key.Length ? key : name.ToString()) switch
			{
				"nh-front-inner" or "thanks-honor-surface" or "cc-about-panel" or "lobby-machined-outer-frame" or "soviet-console-chassis" or "soviet-console-matte"
					or "map-browser-background" or "settings-command-soviet" or "settings-v3-background" or "settings-v2-background"
					or "cc-mp-lobby-background" or "cc-mp-map-background" or "cc-mp-form-background" or "cc-mp-background" => Material.Scene,
				"nh-tab" or "settings-tab" => Material.Tab,
				"soviet-console-section" => Material.Rule,
				"soviet-console-header" or "soviet-console-matte-title" or "settings-section-header" or "match-options-title" => Material.Header,
				"cc-modal-info" or "cc-modal-warning" or "settings-panel" or "settings-content-well" or "settings-v2-panel" or "settings-v2-scrollpanel" or "lobby-metal-frame"
					or "lobby-metal-panel" or "soviet-console-inset" or "soviet-console-matte-inset" or "soviet-console-panel"
					or "cc-mp-surface" or "cc-mp-scrollpanel" or "map-browser-panel" or "cc-replay-panel" or "match-options-panel" => Material.Panel,
				"soviet-console-primary" or "map-browser-primary" or "match-options-red" or "lobby-metal-primary" => Material.Primary,
				"soviet-console-fill" or "settings-approved-slider-fill" or "cc-gamesave-control-gallery-fill" => Material.Fill,
				"settings-v2-slider-track" or "cc-mp-slider-track" or "cc-gamesave-control-track" => Material.Track,
				"soviet-console-control" or "soviet-console-card" or "soviet-console-active" or "soviet-console-selected"
					or "cc-save-ui-neutral" or "cc-save-ui-card" or "cc-modal-control" or "cc-mp-field" or "cc-mp-control" or "cc-mp-slider-thumb" or "cc-replay-control" or "cc-gamesave-control"
					or "cc-gamesave-control-slot" or "cc-gamesave-control-gallery-card" or "cc-gamesave-control-gallery-action"
					or "lobby-metal-control" or "lobby-metal-setting" or "settings-v2-control" or "settings-v2-checkbox"
					or "settings-form-field" or "settings-v3-navigation" or "match-options-control" or "map-browser-card" or "map-browser-control" => Material.Row,
				_ => Material.Original
			};
		}

		static void Box(Rectangle r, Color border, Color left, Color right)
		{
			WidgetUtils.FillRectWithColor(r, border);
			if (r.Width > 2 && r.Height > 2)
				WidgetUtils.FillRectWithColor(new Rectangle(r.Left + 1, r.Top + 1, r.Width - 2, r.Height - 2), left, right, right, left);
		}

		static void Scene(Rectangle r)
		{
			var art = ChromeProvider.GetImage("nh-front-steel", "background");
			var scale = Math.Max(r.Width / art.Size.X, r.Height / art.Size.Y);
			var size = new float2(art.Size.X * scale, art.Size.Y * scale);
			Game.Renderer.EnableScissor(r);
			try
			{
				WidgetUtils.DrawSprite(art, new float2(r.X + (r.Width - size.X) / 2, r.Y + (r.Height - size.Y) / 2), size);
			}
			finally { Game.Renderer.DisableScissor(); }
			var dark = Color.FromArgb(229, 4, 5, 6);
			var black = Color.FromArgb(251, 4, 5, 6);
			WidgetUtils.FillRectWithColor(r, dark, dark, black, black);
		}

		internal static bool Draw(string key, Rectangle r)
		{
			if (!LobbyPosterArt.SovietConsole) return false;
			var role = Resolve(key);
			if (role == Material.Original) return false;
			if (r.Width <= 0 || r.Height <= 0) return true;
			var disabled = key.EndsWith("-disabled", StringComparison.Ordinal);
			var pressed = key.EndsWith("-pressed", StringComparison.Ordinal);
			var focus = key.EndsWith("-focused", StringComparison.Ordinal);
			var hover = key.EndsWith("-hover", StringComparison.Ordinal);
			var selected = key.Contains("-highlighted", StringComparison.Ordinal) || key.StartsWith("soviet-console-selected", StringComparison.Ordinal)
				|| key.StartsWith("soviet-console-active", StringComparison.Ordinal);
			switch (role)
			{
				case Material.Scene:
					Scene(r);
					break;
				case Material.Header:
				case Material.Tab:
					var top = Rgb(10, 11, 12);
					var bottom = disabled ? top : pressed ? Rgb(99, 37, 20) : selected ? Rgb(59, 30, 19) : hover ? Rgb(39, 34, 30) : top;
					WidgetUtils.FillRectWithColor(r, top, top, bottom, bottom);
					var h = Math.Min(r.Height, selected && !disabled ? Math.Clamp(r.Height / 14, 2, 4) : 1);
					WidgetUtils.FillRectWithColor(new Rectangle(r.X, r.Bottom - h, r.Width, h), selected && !disabled ? Ember : Edge);
					break;
				case Material.Rule:
					WidgetUtils.FillRectWithColor(new Rectangle(r.X, r.Bottom - 1, r.Width, 1), Edge);
					break;
				case Material.Fill:
				case Material.Track:
					WidgetUtils.FillRectWithColor(r, role == Material.Fill ? Ember : Edge);
					break;
				case Material.Panel:
					Box(r, Edge, Rgb(29, 32, 32), Rgb(20, 23, 23));
					break;
				default:
					if (disabled)
						Box(r, Rgb(47, 48, 46), Rgb(24, 25, 25), Rgb(20, 21, 21));
					else if (role == Material.Primary)
						Box(r, hover ? Ivory : Rgb(206, 83, 52), pressed ? Rgb(136, 36, 20) : Rgb(191, 53, 27), Rgb(122, 26, 14));
					else if (selected || pressed)
					{
						Box(r, Rgb(133, 67, 45), pressed ? Rgb(191, 56, 30) : Rgb(156, 43, 22), Rgb(45, 25, 21));
						WidgetUtils.FillRectWithColor(new Rectangle(r.X, r.Y, Math.Min(3, r.Width), r.Height), Rgb(248, 160, 76));
					}
					else
						Box(r, focus ? Ember : hover ? Rgb(177, 143, 106) : Edge, hover ? Rgb(49, 46, 41) : Rgb(23, 26, 26), Rgb(15, 18, 18));
					break;
			}

			return true;
		}

		internal static void DrawGrip(Rectangle bounds, bool disabled, bool pressed, bool hover, bool active = true, bool round = false)
		{
			var color = disabled ? Rgb(113, 114, 109) : pressed ? Rgb(253, 186, 106) :
				hover ? Color.White : active ? Ivory : Rgb(185, 187, 179);
			if (round && bounds.Width > 2 && bounds.Height > 2)
			{
				// Reuse the cached, antialiased contour from the player color controls.
				var radius = Math.Min(bounds.Width, bounds.Height) * .5f;
				var grip = new LobbySelectionLight(new float2(bounds.X + radius, bounds.Y + radius));
				grip.Band(0, radius - 1, color, color);
				grip.Band(radius - 1, radius, color, Color.Transparent);
			}
			else
				WidgetUtils.FillRectWithColor(bounds, color);
		}
	}
}
