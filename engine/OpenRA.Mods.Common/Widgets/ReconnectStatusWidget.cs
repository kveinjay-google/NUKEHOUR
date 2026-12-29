// Copyright 2026 Nuke Hour contributors. GPL-3.0-or-later.
using System;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets
{
	public sealed class ReconnectStatusWidget : Widget
	{
		public Func<string> GetStatus = () => "";

		public override void Draw()
		{
			var layout = new ReconnectPanelLayout(IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution));
			WidgetUtils.FillRectWithColor(RenderBounds, Color.FromArgb(175, 0, 0, 0));
			var panel = layout.Panel.ToRectangle();
			LobbyPosterArt.DrawPanel("lobby-metal-panel", panel);
			void Text(string value, WidgetBounds bounds, string preferredFont, Color color)
			{
				foreach (var name in new[] { preferredFont, "Bold", "Regular", "Tiny" })
				{
					var font = Game.Renderer.Fonts[name];
					var wrapped = WidgetUtils.WrapText(value, bounds.Width, font);
					var size = font.Measure(wrapped);
					if ((size.X > bounds.Width || size.Y > bounds.Height) && name != "Tiny")
						continue;
					font.DrawText(wrapped, new int2(panel.X + bounds.X + (bounds.Width - size.X) / 2,
						panel.Y + bounds.Y + (bounds.Height - size.Y) / 2), color);
					break;
				}
			}

			Text(FluentProvider.GetMessage("reconnect-panel-title"), layout.Title, "SettingsTitle", Color.White);
			var emblem = ChromeProvider.GetImage("cc-connection-steps", "step-1");
			if (emblem != null)
				WidgetUtils.DrawSprite(emblem, new int2(panel.X + layout.Emblem.X, panel.Y + layout.Emblem.Y),
					new int2(layout.Emblem.Width, layout.Emblem.Height));
			Text(GetStatus(), layout.Status, "SettingsBold", Color.White);
			Text(FluentProvider.GetMessage("reconnect-panel-help"), layout.Help, "SettingsRegular", Color.FromArgb(255, 195, 207, 216));
		}

		public override bool HandleMouseInput(MouseInput mi) => RenderBounds.Contains(mi.Location);
	}
}
