using System;
using OpenRA.Primitives;

namespace OpenRA.Mods.Common.Widgets
{
	// Clip existing artwork without replacing its material or drawing an extra frame.
	public static class RoundedWidgetClip
	{
		public static void Draw(Rectangle bounds, int radius, Action draw)
		{
			radius = Math.Clamp(radius, 0, Math.Min(bounds.Width, bounds.Height) / 2);
			if (radius == 0)
			{
				draw();
				return;
			}

			void Strip(int y, int height, int inset)
			{
				if (height <= 0) return;
				Game.Renderer.EnableScissor(new Rectangle(bounds.X + inset, y, bounds.Width - 2 * inset, height));
				try { draw(); }
				finally { Game.Renderer.DisableScissor(); }
			}

			Strip(bounds.Y + radius, bounds.Height - 2 * radius, 0);
			for (var y = 0; y < radius; y++)
			{
				var dy = radius - y - 0.5;
				var inset = (int)Math.Ceiling(radius - Math.Sqrt(radius * radius - dy * dy));
				Strip(bounds.Y + y, 1, inset);
				Strip(bounds.Bottom - 1 - y, 1, inset);
			}
		}
	}
}
