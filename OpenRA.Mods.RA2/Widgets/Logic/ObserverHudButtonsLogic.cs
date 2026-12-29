using System;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Widgets.Logic
{
	public sealed class ObserverHudButtonsLayout
	{
		public Rectangle Options { get; }
		public Rectangle Information { get; }
		public Rectangle Radar { get; }
		public Rectangle ObserverControls { get; }

		public ObserverHudButtonsLayout(IosScreenSnapshot screen, bool touch, int controlsHeight = 55)
		{
			var phone = touch && screen.IsCompactPhone;
			int Scale(int points) => touch ? screen.LogicalPoints(points) : points;
			var safe = screen.SafeBounds;
			var gap = Scale(phone ? 6 : 8);
			var height = Scale(touch ? (phone ? 48 : 52) : 36);
			var available = Math.Max(2, safe.Width - 3 * gap);
			var optionsWidth = Math.Min(Scale(phone ? 96 : touch ? 128 : 112), available * 2 / 5);
			var informationWidth = Math.Min(Scale(phone ? 152 : touch ? 192 : 168), available - optionsWidth);
			var bottom = safe.Bottom - gap;
			Information = new Rectangle(safe.Right - gap - informationWidth, bottom - height, informationWidth, height);
			Options = new Rectangle(Information.Left - gap - optionsWidth, Information.Top, optionsWidth, height);

			// The observer interface replaces the build sidebar. Keep its existing radar
			// and replay controls above the new footer on short screens, reducing only
			// the radar square when the original 250-pixel panel would overlap.
			var panelGap = 5;
			var panelTop = safe.Top + panelGap;
			var panelRight = safe.Right - panelGap;
			var radarSize = Math.Max(1, Math.Min(250, Options.Top - gap - controlsHeight - panelGap - panelTop));
			Radar = new Rectangle(panelRight - radarSize, panelTop, radarSize, radarSize);
			ObserverControls = new Rectangle(panelRight - 250, Radar.Bottom + panelGap, 250, controlsHeight);
		}
	}

	public sealed class ObserverHudButtonsLogic : ChromeLogic
	{
		readonly Widget root;
		readonly MenuButtonWidget options;
		readonly DropDownButtonWidget information;
		readonly Widget radar;
		readonly Widget controls;
		Size lastSize;
		Size lastNativeSize;
		Rectangle lastSafe;
		int lastControlsHeight;

		[ObjectCreator.UseCtor]
		public ObserverHudButtonsLogic(Widget widget)
		{
			root = widget;
			options = widget.Get<MenuButtonWidget>("OPTIONS_BUTTON");
			information = widget.Get<DropDownButtonWidget>("STATS_DROPDOWN");
			radar = widget.Get("RADAR_BG");
			controls = widget.Get("OBSERVER_CONTROL_BG");

			// Preserve the original callbacks while keeping both controls above the
			// statistics content in draw and input order. Reparent without disposal.
			foreach (var button in new Widget[] { options, information })
			{
				button.Parent.Children.Remove(button);
				root.AddChild(button);
			}

			information.PreferPopupAbove = true;
			information.GetPopupSafeBounds = () => IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution).SafeBounds;
			Apply();
		}

		public override void Tick()
		{
			var screen = IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution);
			if (screen.EffectiveSize != lastSize || screen.NativePointSize != lastNativeSize ||
				screen.SafeBounds != lastSafe || controls.Bounds.Height != lastControlsHeight)
				Apply();
		}

		void Apply()
		{
			var screen = IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution);
			lastSize = screen.EffectiveSize;
			lastNativeSize = screen.NativePointSize;
			lastSafe = screen.SafeBounds;
			lastControlsHeight = controls.Bounds.Height;
			var layout = new ObserverHudButtonsLayout(screen, Platform.IsIOS, lastControlsHeight);
			SetAbsolute(options, layout.Options);
			SetAbsolute(information, layout.Information);
			if (Platform.IsIOS)
				options.Font = information.Font = "IosBold";

			SetAbsolute(radar, layout.Radar);
			SetAbsolute(controls, layout.ObserverControls);
			var map = radar.Get("INGAME_RADAR");
			map.Bounds.Width = Math.Max(1, radar.Bounds.Width - 19);
			map.Bounds.Height = Math.Max(1, radar.Bounds.Height - 19);
			var video = radar.Get("PLAYER");
			video.Bounds.Width = Math.Max(1, radar.Bounds.Width - 20);
			video.Bounds.Height = Math.Max(1, radar.Bounds.Height - 20);
		}

		static void SetAbsolute(Widget widget, Rectangle bounds)
		{
			var origin = widget.Parent?.ChildOrigin ?? int2.Zero;
			widget.Bounds = new WidgetBounds(bounds.X - origin.X, bounds.Y - origin.Y, bounds.Width, bounds.Height);
		}
	}
}
