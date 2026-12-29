using System;
using OpenRA.FileFormats;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Primitives;

namespace OpenRA.Mods.RA2.Widgets
{
	// One atlas shared by visible controls; retain full-resolution art on disk and
	// pad only the GPU upload for desktop OpenGL's power-of-two requirement.
	sealed class ReplaySkin : IDisposable
	{
		static Sheet sheet;
		static Sprite[][] panels;
		static int users;
		bool leased;

		public static int ButtonState(bool primary, bool disabled, bool pressed, bool hover, bool highlighted) =>
			disabled ? 3 : pressed ? 2 : primary || highlighted ? (hover ? 5 : 4) : hover ? 1 : 0;

		void Acquire()
		{
			if (leased) return;
			if (sheet == null)
			{
				using var stream = Game.ModData.DefaultFileSystem.Open("ra2|uibits/replay-controls-v1.png");
				var png = new Png(stream);
				if (png.Width != 1536 || png.Height != 1024)
					throw new InvalidOperationException("Unexpected replay control atlas dimensions.");
				var loaded = new Sheet(SheetType.BGRA, new Size(2048, 1024));
				try
				{
					Util.FastCopyIntoSprite(new Sprite(loaded, new Rectangle(0, 0, png.Width, png.Height), TextureChannel.Red), png);
					loaded.ReleaseBuffer();
					loaded.GetTexture().ScaleFilter = TextureScaleFilter.Linear;
					var regions = new[] {
						new Rectangle(45, 78, 708, 170), new Rectangle(784, 78, 709, 170),
						new Rectangle(45, 297, 708, 171), new Rectangle(784, 297, 709, 171),
						new Rectangle(45, 518, 708, 170), new Rectangle(784, 518, 709, 170),
						new Rectangle(45, 738, 708, 169), new Rectangle(784, 738, 709, 169) };
					panels = new Sprite[regions.Length][];
					for (var p = 0; p < regions.Length; p++)
					{
						var r = regions[p];
						var xs = new[] { r.Left, r.Left + 32, r.Right - 32, r.Right };
						var ys = new[] { r.Top, r.Top + 32, r.Bottom - 32, r.Bottom };
						panels[p] = new Sprite[9];
						for (var y = 0; y < 3; y++)
							for (var x = 0; x < 3; x++)
								panels[p][y * 3 + x] = new Sprite(loaded,
									new Rectangle(xs[x], ys[y], xs[x + 1] - xs[x], ys[y + 1] - ys[y]), TextureChannel.RGBA);
					}
					sheet = loaded;
				}
				catch { loaded.Dispose(); panels = null; throw; }
			}
			users++;
			leased = true;
		}

		public void Draw(Rectangle r, int state)
		{
			if (r.Width <= 0 || r.Height <= 0) return;
			Acquire();
			var edge = Math.Min(6, Math.Min(r.Width, r.Height) / 2);
			for (var y = 0; y < 3; y++)
				for (var x = 0; x < 3; x++)
				{
					var left = x == 0 ? r.Left : x == 1 ? r.Left + edge : r.Right - edge;
					var top = y == 0 ? r.Top : y == 1 ? r.Top + edge : r.Bottom - edge;
					WidgetUtils.DrawSprite(panels[state][y * 3 + x], new float2(left, top),
						new Size(x == 1 ? r.Width - 2 * edge : edge, y == 1 ? r.Height - 2 * edge : edge));
				}
		}

		public void Dispose()
		{
			if (!leased) return;
			leased = false;
			if (--users == 0) { sheet.Dispose(); sheet = null; panels = null; }
		}
	}
}
