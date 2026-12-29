using System;
using OpenRA.Graphics;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets
{
	public sealed class SaveGalleryFrameWidget : BackgroundWidget
	{
		// Keep both the bevel and its clearance proportional on short screens.
		public bool Compact => Bounds.Height < 235;
		public int HorizontalInset => Compact ? 27 : 54;
		public int VerticalInset => Compact ? 23 : 46;

		public override void Draw()
		{
			var sprites = ChromeProvider.GetPanelImages(Background);
			var bounds = RenderBounds;
			var scale = Compact ? .5f : 1f;
			var edge = Math.Min((int)(sprites[0].Size.X * scale), Math.Min(bounds.Width, bounds.Height) / 2);
			for (var row = 0; row < 3; row++)
			{
				var top = row == 0 ? bounds.Top : row == 1 ? bounds.Top + edge : bounds.Bottom - edge;
				var height = row == 1 ? bounds.Height - 2 * edge : edge;
				for (var col = 0; col < 3; col++)
				{
					var left = col == 0 ? bounds.Left : col == 1 ? bounds.Left + edge : bounds.Right - edge;
					var width = col == 1 ? bounds.Width - 2 * edge : edge;
					var sprite = sprites[row * 3 + col];
					DrawGrain(sprite, new Rectangle(left, top, width, height), scale, col == 1, row == 1);
				}
			}
		}

		// An odd mirrored repeat preserves the original pixels against both adjoining trim pieces.
		internal static void DrawGrain(Sprite sprite, Rectangle bounds, float scale, bool tileX, bool tileY)
		{
			if (bounds.Width <= 0 || bounds.Height <= 0)
				return;
			int Repeats(int extent, float source) => 1 + 2 * (int)Math.Round(Math.Max(0, extent / (source * scale) - 1) / 2);
			var columns = tileX ? Repeats(bounds.Width, sprite.Size.X) : 1;
			var rows = tileY ? Repeats(bounds.Height, sprite.Size.Y) : 1;
			for (var row = 0; row < rows; row++)
			{
				var top = bounds.Y + bounds.Height * row / rows;
				var bottom = bounds.Y + bounds.Height * (row + 1) / rows;
				if ((row & 1) != 0)
					(top, bottom) = (bottom, top);
				for (var col = 0; col < columns; col++)
				{
					var left = bounds.X + bounds.Width * col / columns;
					var right = bounds.X + bounds.Width * (col + 1) / columns;
					if ((col & 1) != 0)
						(left, right) = (right, left);
					WidgetUtils.DrawSprite(sprite, new float2(left, top), new float2(right - left, bottom - top));
				}
			}
		}
	}
}
