#region Copyright & License Information
/*
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Widgets
{
	// Full-bleed background that stretches a single chrome sprite to the
	// widget bounds. BackgroundWidget's 9-slice panel path tiles/crops and
	// cannot fill ultrawide menus without seams or empty pad regions.
	public class StretchBackgroundWidget : Widget
	{
		public string Background = "";
		public string WideBackground = "";
		public string TabletBackground = "";
		public string TabletWideBackground = "";
		public string PhoneBackground = "";
		public bool TabletFillViewport = true;
		public bool TabletPreserveAspectRatio = true;
		public float WideAspectThreshold = 1.75f;
		public bool ClickThrough = true;
		public bool PreserveAspectRatio = true;
		public bool CompactPhoneSurface;
		public bool OpaquePhoneSurface;
		public bool OpaqueSurface;
		public bool SettingsSurface;
		public bool PosterSurface;
		public bool DialogSurface;
		public int PosterBorder = 2;
		public bool PhoneFullScreenFrame;
		public int PhoneFrameHeaderHeight = 60;
		public int PhoneFrameFooterHeight = 100;
		public bool PhoneFrameReserveBottomInset = true;
		Sprite cachedSource;
		Sprite cachedCrop;
		Size cachedTargetSize;

		public StretchBackgroundWidget() { }

		public override void Draw()
		{
			// The first child paints the entire viewport on these screens.
			if (LobbyPosterArt.SovietConsole && Children.Count > 0 && Children[0].Id == "CONSOLE_BASE" &&
				Children[0].IsVisible() && Children[0].Bounds.Equals(new WidgetBounds(0, 0, Bounds.Width, Bounds.Height)))
				return;

			if (Game.Settings.Game.MenuTheme == MenuThemeMode.SovietMetal && (Id == "ARCHIVE_THEME" || Background == "cc-replay-panel"))
			{
				LobbyPosterArt.DrawPanel(Id == "ARCHIVE_THEME" ? "nh-front-inner" : "soviet-console-panel", RenderBounds);
				return;
			}
			if ((Id == "MAPCHOOSER_PANEL" || Id == "ABOUT_PANEL" || Id == "GAME_RECOMMENDATIONS_PANEL") && LobbyPosterArt.SovietConsole)
			{
				WidgetUtils.DrawPanel("nh-front-inner", RenderBounds);
				return;
			}
			if (Id == "MAPCHOOSER_PANEL" && Game.Settings.Game.MenuTheme == MenuThemeMode.ClassicSoviet)
			{
				WidgetUtils.FillRectWithColor(RenderBounds, Color.FromArgb(255, 15, 18, 22));
				return;
			}
			if (DialogSurface)
			{
				LobbyPosterArt.DrawPanel("lobby-metal-panel", RenderBounds);
				return;
			}
			if (LobbyPosterArt.UsesSovietRooms(Game.Settings.Game.MenuTheme) && (PosterSurface || Background.StartsWith("cc-mp-", StringComparison.Ordinal)))
			{
				LobbyPosterArt.DrawSovietBackdrop(RenderBounds);
				return;
			}
			if (PosterSurface)
			{
				var r = RenderBounds;
				WidgetUtils.FillRectWithColor(r, Color.FromArgb(255, 8, 15, 20));
				var edge = Math.Clamp(PosterBorder, 2, Math.Max(2, Math.Min(r.Width, r.Height) / 4));
				LobbyPosterArt.DrawPanel(Game.Settings.Game.MenuTheme == MenuThemeMode.TacticalRounded ? "tactical-harbor-background" : "lobby-metal-panel", r, 0);
				LobbyPosterArt.DrawPanel("lobby-metal-frame", r, edge);
				WidgetUtils.FillRectWithColor(new Rectangle(r.X + edge, r.Y + edge,
					Math.Max(1, r.Width - 2 * edge), Math.Max(1, r.Height - 2 * edge)), Color.FromArgb(145, 3, 9, 13));
				return;
			}
			if (SettingsSurface)
			{
				// Bypass both the compact split wallpaper and the tablet artwork.
				if (Game.Settings.Game.MenuTheme == MenuThemeMode.SovietMetal)
				{
					WidgetUtils.DrawPanel("nh-front-inner", RenderBounds);
					return;
				}

				var viewport = Game.Renderer.Resolution;
				var layout = Platform.IsIOS
					? IosSettingsLayout.ForSnapshot(true, IosScreenMetrics.SnapshotFor(viewport),
						Game.Settings.Game.MenuTheme, compactSidebar: System.OperatingSystem.IsAndroid())
					: IosSettingsLayout.ForPreview(Environment.GetEnvironmentVariable("NUKEHOUR_SETTINGS_PREVIEW"),
						viewport, Game.Settings.Game.MenuTheme);
				if (layout.CompactSidebar)
				{
					var frame = new SettingsFrameLayout(layout.Window, Game.Settings.Game.MenuTheme, layout.Scale(82));
					var panels = ChromeProvider.TryGetPanelImages("settings-v3-background");
					if (panels != null && panels.Length > 4 && panels[4] != null)
					{
						var art = panels[4];
						var split = art.Bounds.Top + art.Bounds.Height * 810 / 941;
						var sourceRows = new[] { art.Bounds.Top, split, art.Bounds.Bottom };
						var targetRows = new[] { 0, frame.BackgroundBodyHeight, viewport.Height };
						for (var row = 0; row < 2; row++)
						{
							var source = Rectangle.FromLTRB(art.Bounds.Left, sourceRows[row], art.Bounds.Right, sourceRows[row + 1]);
							var part = new Sprite(art.Sheet, source, art.ZRamp, art.Offset,
								art.Channel, art.BlendMode, art.Size.X / art.Bounds.Width);
							WidgetUtils.DrawSprite(part, new float2(0, targetRows[row]),
								new Size(viewport.Width, targetRows[row + 1] - targetRows[row]));
						}
					}
					return;
				}
			}
			if (OpaqueSurface)
				WidgetUtils.FillRectWithColor(RenderBounds, Color.FromArgb(255, 12, 12, 12));
			if (CompactPhoneSurface && Platform.IsIOS && Game.Settings.Game.MenuTheme != MenuThemeMode.TacticalRounded)
			{
				var screen = IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution);
				var phonePolicy = IosMenuLayoutPolicy.Create(true, screen);
				if (phonePolicy.IsPhone)
				{
					if (OpaquePhoneSurface)
					{
						WidgetUtils.FillRectWithColor(new Rectangle(0, 0, screen.EffectiveSize.Width, screen.EffectiveSize.Height), Color.FromArgb(255, 12, 12, 12));
						// Decorative steel reaches the screen edges; interactive page content
						// still keeps its two-point border inside the native safe area.
						var shell = ChromeProvider.TryGetPanelImages("cc-ingame-command-shell");
						if (shell != null && shell.Length > 4 && shell[4] != null)
						{
							var steel = shell[4];
							var crop = CalculateAspectFillCrop(steel.Bounds, screen.EffectiveSize);
							var edge = new Sprite(steel.Sheet, crop, steel.ZRamp, steel.Offset,
								steel.Channel, steel.BlendMode, steel.Size.X / steel.Bounds.Width);
							WidgetUtils.DrawSprite(edge, float2.Zero, screen.EffectiveSize);
						}
						return;
					}
					// Reuse the approved logo-free metal frame. Paint only this shell,
					// not the page-specific wallpaper beneath it.
					var frame = ChromeProvider.TryGetPanelImages("cc-ingame-command-shell");
					if (frame != null && frame.Length > 4 && frame[4] != null)
						WidgetUtils.DrawSprite(frame[4], float2.Zero, screen.EffectiveSize);
					return;
				}
			}
			var bounds = RenderBounds;
			var preserveAspect = PreserveAspectRatio;
			var fullPhoneFrame = false;
			var bottomInset = 0;
			var background = !string.IsNullOrEmpty(WideBackground) && RenderBounds.Height > 0 &&
				(float)RenderBounds.Width / RenderBounds.Height >= WideAspectThreshold ? WideBackground : Background;
			if (!string.IsNullOrEmpty(TabletBackground) || !string.IsNullOrEmpty(PhoneBackground))
			{
				var viewport = Game.Renderer.Resolution;
				var layout = Platform.IsIOS ? IosSettingsLayout.ForSnapshot(true, IosScreenMetrics.SnapshotFor(viewport)) :
					IosSettingsLayout.ForPreview(Environment.GetEnvironmentVariable("NUKEHOUR_SETTINGS_PREVIEW"), viewport);
				if (layout.Enabled && !layout.IsPhone)
				{
					background = !string.IsNullOrEmpty(TabletWideBackground) &&
						(double)viewport.Width / viewport.Height >= 1.39 ? TabletWideBackground : TabletBackground;
					if (TabletFillViewport)
						bounds = new Rectangle(0, 0, viewport.Width, viewport.Height);
					preserveAspect = TabletPreserveAspectRatio;
				}
				else if (layout.Enabled && layout.IsPhone && !string.IsNullOrEmpty(PhoneBackground))
				{
					background = PhoneBackground;
					preserveAspect = true;
					if (PhoneFullScreenFrame)
					{
						var screen = IosScreenMetrics.SnapshotFor(viewport);
						bounds = new Rectangle(0, 0, viewport.Width, viewport.Height);
						bottomInset = Math.Max(0, viewport.Height - screen.SafeBounds.Bottom);
						fullPhoneFrame = true;
					}
				}
			}
			var sprites = ChromeProvider.TryGetPanelImages(background);
			var sprite = sprites != null && sprites.Length > 4 ? sprites[4] : null;
			if (sprite == null)
				return;

			if (fullPhoneFrame && Game.Settings.Game.MenuTheme != MenuThemeMode.TacticalRounded)
			{
				var slices = CalculatePhoneFrameSlices(sprite.Bounds, bounds, PhoneFrameReserveBottomInset ? bottomInset : 0, PhoneFrameHeaderHeight, PhoneFrameFooterHeight);
				for (var i = 0; i < slices.Length; i++)
				{
					var source = i == 4 ? CalculateAspectFillCrop(slices[i].Source, slices[i].Target.Size) : slices[i].Source;
					var part = new Sprite(sprite.Sheet, source, sprite.ZRamp, sprite.Offset,
						sprite.Channel, sprite.BlendMode, sprite.Size.X / sprite.Bounds.Width);
					WidgetUtils.DrawSprite(part, new float2(slices[i].Target.X, slices[i].Target.Y), slices[i].Target.Size);
				}

				return;
			}

			if (sprite != cachedSource || cachedTargetSize != bounds.Size)
			{
				var crop = preserveAspect ?
					CalculateAspectFillCrop(sprite.Bounds, bounds.Size) : sprite.Bounds;
				var scale = sprite.Size.X / sprite.Bounds.Width;
				cachedSource = sprite;
				cachedTargetSize = bounds.Size;
				cachedCrop = new Sprite(sprite.Sheet, crop, sprite.ZRamp, sprite.Offset,
					sprite.Channel, sprite.BlendMode, scale);
			}

			WidgetUtils.DrawSprite(cachedCrop, new float2(bounds.X, bounds.Y), bounds.Size);
			// Darken scenic surfaces, never the foreground symbols: applying
			// the same veil to an icon destroys its silver highlights.
			if (Game.Settings.Game.MenuTheme == MenuThemeMode.TacticalRounded &&
				!background.EndsWith("-icon", StringComparison.Ordinal) &&
				(background.StartsWith("settings-", StringComparison.Ordinal) || background.StartsWith("thanks-", StringComparison.Ordinal) ||
				 background.StartsWith("cc-mp-", StringComparison.Ordinal) || background.StartsWith("cc-ranked-", StringComparison.Ordinal)))
				WidgetUtils.FillRectWithColor(bounds, Color.FromArgb(155, 1, 12, 24));
		}

		// Preserve the outside rails and corners. Only the scenic center uses an
		// aspect-fill crop; the flexible steel footer absorbs the home-gesture inset.
		public static (Rectangle Source, Rectangle Target)[] CalculatePhoneFrameSlices(Rectangle source, Rectangle target, int bottomInset, int headerHeight = 60, int footerHeight = 100)
		{
			var scale = Math.Min((double)target.Width / source.Width, (double)target.Height / source.Height);
			var side = Math.Min(36, source.Width / 4);
			var top = Math.Min(headerHeight, source.Height / 4);
			var bottom = Math.Min(footerHeight, source.Height / 4);
			var targetSide = Math.Max(1, (int)Math.Round(side * scale));
			var targetTop = Math.Max(1, (int)Math.Round(top * scale));
			var targetBottom = Math.Min(target.Height - targetTop - 1, Math.Max(1, (int)Math.Round(bottom * scale)) + Math.Max(0, bottomInset));
			var sx = new[] { source.Left, source.Left + side, source.Right - side, source.Right };
			var sy = new[] { source.Top, source.Top + top, source.Bottom - bottom, source.Bottom };
			var tx = new[] { target.Left, target.Left + targetSide, target.Right - targetSide, target.Right };
			var ty = new[] { target.Top, target.Top + targetTop, target.Bottom - targetBottom, target.Bottom };
			var result = new (Rectangle Source, Rectangle Target)[9];
			for (var y = 0; y < 3; y++)
				for (var x = 0; x < 3; x++)
					result[y * 3 + x] = (new Rectangle(sx[x], sy[y], sx[x + 1] - sx[x], sy[y + 1] - sy[y]),
						new Rectangle(tx[x], ty[y], tx[x + 1] - tx[x], ty[y + 1] - ty[y]));
			return result;
		}

		public static Rectangle CalculateAspectFillCrop(Rectangle source, Size target)
		{
			if (source.Width <= 0 || source.Height <= 0 || target.Width <= 0 || target.Height <= 0)
				return source;

			var sourceAspect = (double)source.Width / source.Height;
			var targetAspect = (double)target.Width / target.Height;
			if (sourceAspect > targetAspect)
			{
				var width = Math.Clamp((int)Math.Round(source.Height * targetAspect), 1, source.Width);
				return new Rectangle(source.X + (source.Width - width) / 2, source.Y, width, source.Height);
			}

			var height = Math.Clamp((int)Math.Round(source.Width / targetAspect), 1, source.Height);
			return new Rectangle(source.X, source.Y + (source.Height - height) / 2, source.Width, height);
		}

		public override bool HandleMouseInput(MouseInput mi)
		{
			return !ClickThrough && EventBounds.Contains(mi.Location);
		}

		protected StretchBackgroundWidget(StretchBackgroundWidget other)
			: base(other)
		{
			Background = other.Background;
			WideBackground = other.WideBackground;
			TabletBackground = other.TabletBackground;
			TabletWideBackground = other.TabletWideBackground;
			PhoneBackground = other.PhoneBackground;
			TabletFillViewport = other.TabletFillViewport;
			TabletPreserveAspectRatio = other.TabletPreserveAspectRatio;
			WideAspectThreshold = other.WideAspectThreshold;
			ClickThrough = other.ClickThrough;
			PreserveAspectRatio = other.PreserveAspectRatio;
			CompactPhoneSurface = other.CompactPhoneSurface;
			OpaquePhoneSurface = other.OpaquePhoneSurface;
			OpaqueSurface = other.OpaqueSurface;
			SettingsSurface = other.SettingsSurface;
			PosterSurface = other.PosterSurface;
			DialogSurface = other.DialogSurface;
			PosterBorder = other.PosterBorder;
			PhoneFullScreenFrame = other.PhoneFullScreenFrame;
			PhoneFrameHeaderHeight = other.PhoneFrameHeaderHeight;
			PhoneFrameFooterHeight = other.PhoneFrameFooterHeight;
			PhoneFrameReserveBottomInset = other.PhoneFrameReserveBottomInset;
		}

		public override Widget Clone() { return new StretchBackgroundWidget(this); }
	}
}
