using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Mods.Common.Widgets.Logic.Ingame;
using OpenRA.Primitives;

namespace OpenRA.Mods.Common.Widgets
{
	public interface ISupportPowerHeader
	{
		int HeaderCount { get; }
		void SetHeaderCells(IReadOnlyList<Rectangle> cells, Size artSize);
	}

	public static class SupportPowerHeroHeaderLayout
	{
		public static IosSupportPowerLayout Create(bool mobile, IosScreenSnapshot screen, int heroes, int powers, IosSupportPowerObstacles obstacles)
		{
			if (heroes < 0 || heroes > 6 || powers < 0) throw new ArgumentOutOfRangeException();
			var standard = IosSupportPowerLayoutPolicy.Create(mobile, screen, 0, obstacles);
			var size = mobile ? standard.CellSize : new Size(60,48);
			var gap = mobile ? standard.Gap : 6;
			var margin = mobile ? standard.Margin : 8;
			var safe = screen.SafeBounds;
			var right = obstacles.Production.Visible ? Math.Min(safe.Right, obstacles.Production.Bounds.Left - margin) : safe.Right;
			var left = safe.Left + margin;
			// A small horizontal header leaves the map visible; powers begin on the next row.
			var width = Math.Max(size.Width, (right - left) / 2);
			var columns = Math.Max(1, Math.Min(6, (width + gap) / (size.Width + gap)));
			IosSupportPowerLayout TryColumns(int count)
			{
				var cells = new List<Rectangle>();
				var y = safe.Top + margin;
				var column = 0;
				bool AddCell()
				{
					while (y + size.Height <= safe.Bottom - margin)
					{
						var cell = new Rectangle(left + column * (size.Width + gap), y, size.Width, size.Height);
						if (++column == count) { column = 0; y += size.Height + gap; }
						if (cell.Right > right || obstacles.Visible.Any(o => o.Bounds.IntersectsWith(cell))) continue;
						cells.Add(cell); return true;
					}
					return false;
				}
				var fits = powers <= 256;
				for (var i=0; fits && i<heroes; i++) fits = AddCell();
				if (column != 0) { column = 0; y += size.Height + gap; }
				for (var i=0; fits && i<powers; i++) fits = AddCell();
				return new IosSupportPowerLayout(IosSupportPowerLayoutMode.SafeTopLeft, fits, cells,
					new Rectangle(left,safe.Top+margin,Math.Max(0,right-left),Math.Max(0,safe.Height-2*margin)),size,gap,margin);
			}
			var result = TryColumns(columns);
			if (result.FitsAll) return result;
			// Six heroes plus the powers must not disappear merely because a narrow
			// left group cannot fit. Expand across available map width before fallback.
			return TryColumns(Math.Max(columns, Math.Min(12,(right-left+gap)/(size.Width+gap))));
		}
	}
}
