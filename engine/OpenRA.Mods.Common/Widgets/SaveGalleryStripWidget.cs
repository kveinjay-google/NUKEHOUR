using System;
using OpenRA.Graphics;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets
{
	// Stretch only the two plain gaps. Back controls, titles and corner fixtures keep their proportions.
	public sealed class SaveGalleryStripWidget : ImageWidget
	{
		public bool TileGaps;
		public int LeftEnd = 178;
		public int CenterStart = 202;
		public int CenterEnd = 455;
		public int RightStart = 548;

		public SaveGalleryStripWidget() { }

		SaveGalleryStripWidget(SaveGalleryStripWidget other) : base(other)
		{
			TileGaps = other.TileGaps;
			LeftEnd = other.LeftEnd;
			CenterStart = other.CenterStart;
			CenterEnd = other.CenterEnd;
			RightStart = other.RightStart;
		}

		public override Widget Clone() => new SaveGalleryStripWidget(this);

		Sprite current;
		Sprite[] slices;

		public override void Draw()
		{
			var image = GetSprite();
			var bounds = RenderBounds;
			var scale = bounds.Height / (float)image.Bounds.Height;
			if (bounds.Width <= image.Bounds.Width * scale)
			{
				base.Draw();
				return;
			}

			if (image != current)
			{
				var cuts = new[] { 0, LeftEnd, CenterStart, CenterEnd, RightStart, image.Bounds.Width };
				slices = new Sprite[5];
				for (var i = 0; i < slices.Length; i++)
				{
					var source = new Rectangle(image.Bounds.X + cuts[i], image.Bounds.Y, cuts[i + 1] - cuts[i], image.Bounds.Height);
					slices[i] = new Sprite(image.Sheet, source, image.Channel);
				}
				current = image;
			}

			var extra = (bounds.Width - image.Bounds.Width * scale) / 2;
			var x = bounds.X;
			for (var i = 0; i < slices.Length; i++)
			{
				var right = i == 4 ? bounds.Right : bounds.X + (int)Math.Round((slices[i].Bounds.Right - image.Bounds.Left) * scale + (i >= 1 ? extra : 0) + (i >= 3 ? extra : 0));
				if (TileGaps && (i == 1 || i == 3))
					SaveGalleryFrameWidget.DrawGrain(slices[i], new Rectangle(x, bounds.Y, right - x, bounds.Height), scale, true, false);
				else
					WidgetUtils.DrawSprite(slices[i], new float2(x, bounds.Y), new float2(right - x, bounds.Height));
				x = right;
			}
		}
	}
}
