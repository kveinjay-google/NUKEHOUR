using System;
using System.Linq;
using OpenRA.Primitives;

namespace OpenRA.Mods.RA2.Widgets
{
	public sealed class MacCommandDockLayout
	{
		public static readonly string[] Primary = new[] { "ATTACK_MOVE", "STOP", "DEPLOY", "SCATTER", "GUARD" }
			.Concat(Enumerable.Range(1, 5).Select(i => $"GROUP_{i:D2}"))
			.Concat(new[] { "SELECT_ALL", "SELECT_BY_TYPE", "CYCLE_BASE", "QUEUE_ORDERS", "REPAIR", "AUTO_REPAIR", "SELL", "BEACON" }).ToArray();
		public static readonly string[][] Pages =
		{
			new[] { "FORCE_MOVE", "FORCE_ATTACK", "STANCE_ATTACKANYTHING", "STANCE_DEFEND", "STANCE_RETURNFIRE", "STANCE_HOLDFIRE" },
			new[] { "TO_SELECTION", "TO_LAST_EVENT", "CYCLE_HARVESTERS", "REMOVE_FROM_GROUP", "BUY_CRATE" }
		};
		public const bool DefaultExpanded = true;
		public static bool Enabled(PlatformType platform) => platform == PlatformType.OSX;
		public Rectangle Bounds { get; }
		public int Cell { get; }
		public int MainY { get; }
		public int Columns { get; }
		public const int Padding = 4;
		public const int Gap = 2;
		public const int RowHeight = 42;
		readonly int drawerColumns;
		readonly int drawerCell;
		readonly bool expanded;

		static int MainColumns(int width) => Math.Clamp((Math.Max(1, width) - 2 * Padding + Gap) / 34, 1, Primary.Length + 2);
		public static int ReservedHeight(int width) => 2 * Padding + ((Primary.Length + 1) / MainColumns(width) + 1) * (RowHeight + Gap) - Gap;

		public MacCommandDockLayout(Rectangle available, bool open, int page, bool expanded = DefaultExpanded)
		{
			this.expanded = expanded;
			var width = Math.Max(1, available.Width);
			Columns = MainColumns(width);
			Cell = Math.Max(1, (width - 2 * Padding - (Columns - 1) * Gap) / Columns);
			drawerColumns = Math.Min(Pages[Math.Clamp(page, 0, Pages.Length - 1)].Length, Math.Max(1, (width - 8) / 64));
			drawerCell = Math.Min(90, Math.Max(1, (width - 8 - (drawerColumns - 1) * Gap) / drawerColumns));
			var rows = (Pages[Math.Clamp(page, 0, Pages.Length - 1)].Length + drawerColumns - 1) / drawerColumns;
			MainY = Padding + (expanded && open ? 28 + rows * (RowHeight + Gap) + 4 : 0);
			var height = expanded ? MainY - Padding + ReservedHeight(width) : 24;
			Bounds = new Rectangle(available.X, Math.Max(available.Top, available.Bottom - height), width, height);
		}

		public Rectangle PrimarySlot(int index)
		{
			if (!expanded) return new Rectangle(Bounds.Width - 44, 1, 40, 22);
			var column = index % Columns;
			var usable = Bounds.Width - 2 * Padding;
			var left = usable * column / Columns;
			var right = usable * (column + 1) / Columns;
			return new Rectangle(Padding + left, MainY + index / Columns * (RowHeight + Gap), Math.Max(1, right - left - Gap), RowHeight);
		}
		public Rectangle DrawerSlot(int index) => new(Padding + index % drawerColumns * (drawerCell + Gap),
			Padding + 28 + index / drawerColumns * (RowHeight + Gap), drawerCell, RowHeight);
	}
}
