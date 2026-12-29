using System;
using OpenRA.Primitives;

namespace OpenRA.Mods.Common.Widgets
{
	// Text remains inside the existing icon cell; touch placement and hit regions do not change.
	public static class SupportPowerIconTextLayout
	{
		public static int2 CenterText(Rectangle band, Rectangle glyphs)
		{
			return new int2(band.X + (band.Width - glyphs.Width) / 2 - glyphs.X,
				band.Y + (band.Height - glyphs.Height) / 2 - glyphs.Y);
		}

		public static Rectangle LabelBounds(Rectangle icon)
		{
			var height = Math.Min(11, icon.Height);
			return new Rectangle(icon.X, icon.Bottom - height, icon.Width, height);
		}

		public static Rectangle StatusBounds(Rectangle icon, int2 textSize)
		{
			return new Rectangle(icon.X, icon.Y, Math.Min(icon.Width, textSize.X + 4),
				Math.Min(Math.Max(0, icon.Height - 11), textSize.Y + 2));
		}
	}
}
