using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	sealed partial class GameInfoStatsLogic
	{
		sealed class MatchChartBarWidget : ColorBlockWidget
		{
			public MatchChartBarWidget(ModData modData) : base(modData) { }
			public override bool HandleMouseInput(MouseInput mi) => false;
		}

		static string FitMatchText(LabelWidget label, string text, int width)
		{
			var font = Game.Renderer.Fonts[label.Font];
			var wrapped = Ingame.IosSupportPowerTooltipPolicy.FitText(text, width, 100000,
				value => { var size = font.Measure(value); return new Size(size.X, size.Y); });
			label.GetText = () => wrapped;
			return wrapped;
		}

		static void SetupMatchResults(Widget widget, ModData modData, World world)
		{
			widget.RemoveChildren();
			widget.Id = "NUKEHOUR_MATCH_STATS";
			var finished = world.IsGameOver;
			var heading = new LabelWidget(modData) { Font = "Bold", GetText = () =>
				FluentProvider.GetMessage(finished ? "match-results-title" : "match-results-live") };
			var explanationText = FluentProvider.GetMessage("match-results-formula");
			var explanation = new LabelWidget(modData) { Font = "Regular",
				VAlign = TextVAlign.Top, GetText = () => explanationText };
			var list = new ScrollPanelWidget(modData) { Id = "MATCH_RESULT_LIST", ItemSpacing = 12, EnableContentDragging = true };
			widget.AddChild(heading);
			widget.AddChild(explanation);
			widget.AddChild(list);
			var rows = new List<(ContainerWidget Row, LabelWidget Name, string Title, List<(LabelWidget Label, LabelWidget Value, ColorBlockWidget Track, ColorBlockWidget Bar, int Amount, int Maximum)> Bars)>();
			var players = world.Players.Where(p => p.Playable && !p.NonCombatant &&
				MatchRating.CanShowPlayer(finished, p == world.LocalPlayer))
				.Select(p => (Player: p, Stats: p.PlayerActor.TraitOrDefault<PlayerStatistics>(),
					Resources: p.PlayerActor.TraitOrDefault<PlayerResources>()))
				.Select(p => (p.Player, p.Stats, p.Resources, Score: Math.Max(0, p.Stats?.Experience ?? 0)))
				.OrderByDescending(p => p.Score).ToArray();
			foreach (var p in players)
			{
				var row = new ContainerWidget();
				var status = FluentProvider.GetMessage(p.Player.WinState == WinState.Won ? "match-results-won" :
					p.Player.WinState == WinState.Lost ? "match-results-lost" : "match-results-playing");
				var title = p.Player.PlayerName + " · " + status;
				var name = new LabelWidget(modData) { Font = "Bold", TextColor = p.Player.Color,
					GetText = () => title, VAlign = TextVAlign.Top };
				row.AddChild(name);
				var values = new[] { p.Score, p.Stats?.KillsCost ?? 0, p.Stats?.DeathsCost ?? 0,
					p.Resources?.Earned ?? 0, p.Resources?.Spent ?? 0 };
				var maxima = new[] { players.Max(v => v.Score), players.Max(v => v.Stats?.KillsCost ?? 0),
					players.Max(v => v.Stats?.DeathsCost ?? 0), players.Max(v => v.Resources?.Earned ?? 0),
					players.Max(v => v.Resources?.Spent ?? 0) };
				var keys = new[] { "score", "destroyed", "lost", "earned", "spent" };
				var bars = new List<(LabelWidget, LabelWidget, ColorBlockWidget, ColorBlockWidget, int, int)>();
				for (var i = 0; i < values.Length; i++)
				{
					var amount = Math.Max(0, values[i]);
					var caption = FluentProvider.GetMessage("match-chart-" + keys[i]);
					var label = new LabelWidget(modData) { Font = "Regular", GetText = () => caption };
					var value = new LabelWidget(modData) { Font = "Regular", Align = TextAlign.Right,
						GetText = () => amount.ToString("N0") };
					var track = new MatchChartBarWidget(modData) { Color = Color.FromArgb(255, 45, 48, 54) };
					var bar = new MatchChartBarWidget(modData) { Color = p.Player.Color, IsVisible = () => amount > 0 };
					row.AddChild(track);
					row.AddChild(bar);
					row.AddChild(label);
					row.AddChild(value);
					bars.Add((label, value, track, bar, amount, maxima[i]));
				}
				list.AddChild(row);
				rows.Add((row, name, title, bars));
			}

			// Only geometry is refreshed. No world traversal, scoring or graph work in Tick.
			var previous = new int2(-1, -1);
			var ticker = new LogicTickerWidget();
			ticker.OnTick = () =>
			{
				var size = new int2(widget.Bounds.Width, widget.Bounds.Height);
				if (size == previous) return;
				previous = size;
				var width = MatchRating.ContentWidth(size.X, list.ScrollbarWidth, list.BorderWidth);
				heading.Bounds = new WidgetBounds(0, 0, width, 28);
				explanation.Bounds = new WidgetBounds(0, 32, width, 1);
				var explanationHeight = Game.Renderer.Fonts[explanation.Font].Measure(
					FitMatchText(explanation, explanationText, width)).Y + 8;
				explanation.Bounds.Height = explanationHeight;
				list.Bounds = new WidgetBounds(0, 40 + explanationHeight, size.X, Math.Max(40, size.Y - 40 - explanationHeight));
				foreach (var row in rows)
				{
					row.Row.Bounds.Width = width;
					var nameHeight = Game.Renderer.Fonts[row.Name.Font].Measure(
						FitMatchText(row.Name, row.Title, width)).Y + 8;
					row.Name.Bounds = new WidgetBounds(0, 0, width, nameHeight);
					for (var i = 0; i < row.Bars.Count; i++)
					{
						var metric = row.Bars[i];
						var y = nameHeight + i * 48;
						var valueWidth = Math.Min(width, Math.Max(110,
							Game.Renderer.Fonts[metric.Value.Font].Measure(metric.Amount.ToString("N0")).X + 16));
						metric.Label.Bounds = new WidgetBounds(0, y, Math.Max(0, width - valueWidth - 12), 26);
						metric.Value.Bounds = new WidgetBounds(Math.Max(0, width - valueWidth), y, valueWidth, 26);
						metric.Track.Bounds = new WidgetBounds(0, y + 28, width, 12);
						metric.Bar.Bounds = new WidgetBounds(0, y + 28,
							MatchRating.ChartWidth(metric.Amount, metric.Maximum, width), 12);
					}
					row.Row.Bounds.Height = nameHeight + row.Bars.Count * 48;
				}
				list.Layout.AdjustChildren();
			};
			widget.AddChild(ticker);
			ticker.OnTick();
		}
	}
}
