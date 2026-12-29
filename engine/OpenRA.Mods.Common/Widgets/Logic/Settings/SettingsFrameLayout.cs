using System;
using OpenRA.Primitives;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	// Coordinates refer to the aligned 1672 x 941 generated settings artwork.
	public sealed class SettingsFrameLayout
	{
		public int BackgroundBodyHeight { get; }
		public Rectangle NavigationFrame { get; }
		public Rectangle ContentFrame { get; }
		public Rectangle FooterOpening { get; }

		public SettingsFrameLayout(Rectangle window, MenuThemeMode theme, int minimumFooterHeight = 0)
		{
			BackgroundBodyHeight = Math.Min(window.Height * 810 / 941, window.Height - minimumFooterHeight);
			int MapY(int y) => window.Y + (minimumFooterHeight == 0 ? y * window.Height / 941 :
				y <= 810 ? y * BackgroundBodyHeight / 810 :
				BackgroundBodyHeight + (y - 810) * (window.Height - BackgroundBodyHeight) / 131);
			var allied = theme == MenuThemeMode.TacticalRounded;
			var bodyTop = allied ? 128 : 120;
			var bodyBottom = allied ? 796 : 810;
			var left = allied ? 24 : 40;
			var divider = 340;
			var right = allied ? 1640 : 1630;
			Rectangle Target(int x, int y, int width, int height) => Rectangle.FromLTRB(
				window.X + x * window.Width / 1672, MapY(y),
				window.X + (x + width) * window.Width / 1672, MapY(y + height));

			NavigationFrame = Target(left, bodyTop, divider - left, bodyBottom - bodyTop);
			ContentFrame = Target(divider, bodyTop, right - divider, bodyBottom - bodyTop);
			FooterOpening = allied ? Target(40, 820, 1592, 67) : Target(40, 840, 1592, 74);
		}

		public int FooterButtonTop(int height, int safeBottom)
		{
			var bottom = Math.Min(FooterOpening.Bottom, safeBottom);
			return FooterOpening.Top + Math.Max(0, (bottom - FooterOpening.Top - height) / 2);
		}
	}
}
