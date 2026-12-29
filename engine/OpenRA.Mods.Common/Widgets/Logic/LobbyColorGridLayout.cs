using System;
using OpenRA.Widgets;
namespace OpenRA.Mods.Common.Widgets.Logic
{
	public sealed class LobbyColorGridLayout
	{
		public int Width { get; }
		public int Height { get; }
		readonly int gap;
		readonly int cellWidth;
		readonly int cellHeight;
		public LobbyColorGridLayout(IosScreenSnapshot screen)
		{
			gap = screen.LogicalPoints(6);
			Width = new LobbyRosterPickerLayout(screen, 10, true).Width;
			cellWidth = Math.Max(1, (Width - 4 * gap) / 3);
			cellHeight = Math.Max(1, Math.Min(screen.LogicalPoints(60), (screen.SafeBounds.Height - 6 * gap) / 3));
			Height = 3 * cellHeight + 4 * gap;
		}
		public WidgetBounds Cell(int index)
		{
			if (index < 0 || index >= 9)
				throw new ArgumentOutOfRangeException(nameof(index));
			return new WidgetBounds(gap + (index % 3) * (cellWidth + gap), gap + (index / 3) * (cellHeight + gap), cellWidth, cellHeight);
		}
		public static void Prepare(Widget grid, IosScreenSnapshot screen)
		{
			var layout = new LobbyColorGridLayout(screen);
			grid.Bounds.Width = layout.Width;
			grid.Bounds.Height = layout.Height;
			for (var i = 0; i < 9; i++)
			{
				var swatch = grid.Get<ColorBlockWidget>($"SWATCH_{i}");
				swatch.Bounds = layout.Cell(i);
				var mark = swatch.Get<ImageWidget>("SELECTED");
				var size = screen.LogicalPoints(20);
				mark.Bounds = new WidgetBounds((swatch.Bounds.Width - size) / 2, (swatch.Bounds.Height - size) / 2, size, size);
			}
		}
	}
}
