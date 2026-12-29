using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	// A render-thread snapshot of the room; never writes Session or simulates progress.
	public static class LobbyPosterLoadingPresentation
	{
		static Session.Client[] players;
		static Dictionary<string, LobbyFaction> factions;
		static string title;
		public static bool Active => players != null;

		public static void Begin(Session room, Dictionary<string, LobbyFaction> countries, string mapTitle)
		{
			players = room.Clients.Where(c => c.Slot != null).Take(8).ToArray();
			factions = countries;
			title = mapTitle;
			Game.AfterGameStart -= Clear;
			Game.AfterGameStart += Clear;
		}

		static void Clear()
		{
			Game.AfterGameStart -= Clear;
			players = null;
			factions = null;
			title = null;
		}

		public static void Draw(Renderer renderer)
		{
			// Chrome registration pumps the load screen before every collection.
			// Never resolve portraits or panels from this incomplete generation.
			if (!Active || !ChromeProvider.IsReady || renderer.Fonts == null) return;
			var screen = IosScreenMetrics.SnapshotFor(renderer.Resolution);
			var safe = screen.SafeBounds;
			var gap = screen.LogicalPoints(8);
			var header = screen.LogicalPoints(48);
			var footer = screen.LogicalPoints(48);
			var font = renderer.Fonts["SettingsBold"];
			WidgetUtils.FillRectWithColor(new Rectangle(0, 0, renderer.Resolution.Width, renderer.Resolution.Height), Color.FromArgb(255, 8, 15, 20));
			LobbyPosterArt.DrawPanel("lobby-metal-panel", new Rectangle(safe.X, safe.Y, safe.Width, safe.Height), 2);
			void Text(string text, int y)
			{
				text = WidgetUtils.TruncateText(text ?? "", Math.Max(1, safe.Width - 4 * gap), font);
				font.DrawTextWithShadow(text, new float2(safe.X + (safe.Width - font.Measure(text).X) / 2, y), Color.White, Color.Black, 1);
			}
			Text(title, safe.Y + gap);
			Text(FluentProvider.GetMessage("lobby-poster-loading"), safe.Bottom - footer + gap);
			var count = players.Length;
			if (count == 0) return;
			var columns = Math.Min(count, screen.IsCompactPhone ? 4 : 8);
			var rows = (count + columns - 1) / columns;
			var width = Math.Max(1, (safe.Width - (columns + 1) * gap) / columns);
			var height = Math.Max(1, (safe.Height - header - footer - (rows + 1) * gap) / rows);
			for (var i = 0; i < count; i++)
			{
				var client = players[i];
				var x = safe.X + gap + (i % columns) * (width + gap);
				var y = safe.Y + header + gap + (i / columns) * (height + gap);
				var card = new Rectangle(x, y, width, height);
				LobbyPosterArt.DrawPanel("lobby-metal-control", card, 4);
				if (factions.TryGetValue(client.Faction ?? "", out var country))
				{
					var portrait = ChromeProvider.GetImage("lobby-poster-" + LobbyPosterPolicy.Portrait(client.Faction,country.Side,Game.ModData?.RuntimeMapOverlay?.ModeId,country.Icon), "portrait");
					var box = new WidgetBounds(x + 4, y + 4, Math.Max(1, width - 8), Math.Max(1, height - header - 8));
					var fit = LobbyPosterPolicy.Fit(portrait.Bounds.Width, portrait.Bounds.Height, box);
					WidgetUtils.DrawSprite(portrait, new int2(fit.X, fit.Y), new int2(fit.Width, fit.Height));
				}
				var name = WidgetUtils.TruncateText(client.Name, Math.Max(1, width - 8), font);
				font.DrawTextWithShadow(name, new float2(x + (width - font.Measure(name).X) / 2, y + height - header), Color.White, Color.Black, 1);
			}
		}
	}
}
