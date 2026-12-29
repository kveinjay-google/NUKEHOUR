using System;

namespace OpenRA.Mods.RA2.Widgets
{
	// Keep fractional positions between frames, including on high-refresh displays.
	public static class SupporterRollMetrics
	{
		public const int MaximumVisibleRows = 12;
		public static int VisibleRows(double height)
			=> double.IsFinite(height) ? (int)Math.Clamp(Math.Floor(height / 60), 2, MaximumVisibleRows) : 2;
		public static double RowHeight(double height)
			=> double.IsFinite(height) && height > 0 ? height / VisibleRows(height) : 0;

		public static double CycleHeight(int count, double height)
			=> Math.Max(0, count) * RowHeight(height);

		// Each supporter row is rendered once. The trailing space separates roll cycles.
		public static int RepeatedRowCount(int count)
			=> Math.Max(0, count);

		public static double WrapOffset(double offset, int count, double height)
		{
			var cycle = CycleHeight(count, height);
			if (cycle <= 0 || !double.IsFinite(cycle) || !double.IsFinite(offset))
				return 0;
			return (offset % cycle + cycle) % cycle;
		}

		public static double Advance(double offset, int count, double height, double elapsedSeconds)
		{
			var elapsed = double.IsFinite(elapsedSeconds) ? Math.Clamp(elapsedSeconds, 0, .1) : 0;
			return WrapOffset(offset + 18 * elapsed, count, height);
		}

		public static double ResizeOffset(double offset, double oldHeight, double newHeight, int count)
			=> oldHeight > 0 && double.IsFinite(oldHeight)
				? WrapOffset(offset * RowHeight(newHeight) / RowHeight(oldHeight), count, newHeight) : 0;
	}
}
