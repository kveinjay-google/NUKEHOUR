using System;
using System.Linq;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public sealed class LobbyOptionPickerLayout
	{
		public int Width { get; }
		public int Height { get; }
		public int ContentHeight { get; }
		public int Columns { get; }
		public int CellWidth { get; }
		public int CellHeight { get; }
		public int Gap { get; }
		public int Scrollbar { get; }

		public LobbyOptionPickerLayout(IosScreenSnapshot screen, int count, bool touch = false)
		{
			Gap = screen.LogicalPoints(6);
			Scrollbar = screen.LogicalPoints(20);
			Width = Math.Max(1, Math.Min(screen.LogicalPoints(340), screen.SafeBounds.Width - 2 * Gap));
			Columns = Math.Min(Math.Max(1, count), Width >= screen.LogicalPoints(280) ? 2 : 1);
			Width = Math.Min(Width, Columns * screen.LogicalPoints(150) + (Columns + 1) * Gap + Scrollbar);
			CellWidth = Math.Max(1, (Width - Scrollbar - (Columns + 1) * Gap) / Columns);
			CellHeight = screen.LogicalPoints(44);
			var rows = Math.Max(1, (count + Columns - 1) / Columns);
			ContentHeight = rows * CellHeight + (rows + 1) * Gap;
			Height = Math.Max(1, Math.Min(ContentHeight,
				Math.Min(3 * CellHeight + 4 * Gap, screen.SafeBounds.Height - 2 * Gap)));
			if (ContentHeight <= Height)
			{
				Width -= Scrollbar;
				Scrollbar = 0;
			}
		}

		public static void Prepare(ScrollPanelWidget panel, IosScreenSnapshot screen, bool touch)
		{
			var items = panel.Children.OfType<ScrollItemWidget>().ToArray();
			var layout = new LobbyOptionPickerLayout(screen, items.Length, touch);
			panel.RemoveChildren();
			panel.Bounds.Width = layout.Width;
			panel.Bounds.Height = layout.Height;
			panel.ScrollbarWidth = layout.Scrollbar;
			panel.TopBottomSpacing = panel.ItemSpacing = layout.Gap;
			panel.EnableContentDragging = true;
			panel.ContentDragThreshold = screen.LogicalPoints(8);
			panel.Layout = new GridLayout(panel);
			if (LobbyPosterArt.SovietConsole)
			{
				panel.Background = LobbyPosterArt.RoomPanel;
				panel.ScrollBarBackground = LobbyPosterArt.RoomPanel;
				panel.Button = LobbyPosterArt.RoomControl;
			}
			else
			{
				panel.Background = "match-options-panel";
				panel.ScrollBarBackground = "match-options-panel";
				panel.Button = "match-options-control";
			}
			panel.BorderWidth = 2;
			panel.ScrollBar = layout.ContentHeight > layout.Height ? ScrollBar.Right : ScrollBar.Hidden;
			panel.ScrollbarWidth = panel.ScrollBar == ScrollBar.Hidden ? 0 : layout.Scrollbar;
			panel.ContentHeight = layout.ContentHeight;
			foreach (var item in items)
			{
				if (LobbyPosterArt.SovietConsole)
					item.SetBackground(LobbyPosterArt.RoomControl);
				else
					item.SetBackground("match-options-control");
				item.Bounds = new WidgetBounds(0, 0, layout.CellWidth, layout.CellHeight);
				foreach (var label in item.Children.OfType<LabelWidget>())
				{
					label.Bounds = new WidgetBounds(layout.Gap, 0, layout.CellWidth - 2 * layout.Gap, layout.CellHeight);
					label.Align = TextAlign.Center;
					label.Font = "SettingsRegular";
					var originalText = label.GetText;
					label.GetText = CampaignBrowserLayout.CreateTitleGetter(originalText,
						() => label.Bounds.Width, text => Game.Renderer.Fonts[label.Font].Measure(text).X);
				}
				panel.AddChild(item);
			}
		}
	}
}
