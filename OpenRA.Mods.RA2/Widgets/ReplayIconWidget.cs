using System;
using OpenRA.FileFormats;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Widgets
{
	public sealed class ReplayIconWidget : ImageWidget
	{
		static Sheet sheet;
		static Sprite[] icons;
		static int users;
		bool leased;
		static readonly string[] Names = { "play", "pause", "back", "close", "filter", "search", "sort", "more",
			"down", "up", "right", "check", "replay", "edit", "delete", "warning" };
		public ReplayIconWidget() { StretchToFit = true; GetSprite = Icon; }
		ReplayIconWidget(ReplayIconWidget other) : base(other) { GetSprite = Icon; }
		public override Widget Clone() => new ReplayIconWidget(this);
		Sprite Icon()
		{
			if (!leased)
			{
				if (sheet == null)
				{
					using var stream = Game.ModData.DefaultFileSystem.Open("ra2|uibits/replay-icons-v1.png");
					var png = new Png(stream);
					if (png.Width != 1254 || png.Height != 1254) throw new InvalidOperationException("Unexpected replay icon atlas dimensions.");
					var loaded = new Sheet(SheetType.BGRA, new Size(2048, 2048));
					try
					{
						Util.FastCopyIntoSprite(new Sprite(loaded, new Rectangle(0, 0, png.Width, png.Height), TextureChannel.Red), png);
						loaded.ReleaseBuffer();
						loaded.GetTexture().ScaleFilter = TextureScaleFilter.Linear;
						var regions = new[] {
							new Rectangle(80, 80, 200, 210), new Rectangle(375, 78, 188, 211),
							new Rectangle(680, 100, 215, 180), new Rectangle(995, 90, 202, 190),
							new Rectangle(55, 378, 230, 222), new Rectangle(354, 370, 240, 230),
							new Rectangle(675, 375, 225, 220), new Rectangle(978, 440, 238, 94),
							new Rectangle(43, 727, 237, 152), new Rectangle(350, 704, 238, 151),
							new Rectangle(704, 668, 160, 235), new Rectangle(978, 689, 243, 190),
							new Rectangle(45, 962, 240, 239), new Rectangle(350, 959, 242, 246),
							new Rectangle(682, 959, 209, 246), new Rectangle(969, 973, 250, 225) };
						icons = new Sprite[regions.Length];
						for (var i = 0; i < icons.Length; i++) icons[i] = new Sprite(loaded, regions[i], TextureChannel.RGBA);
						sheet = loaded;
					}
					catch { loaded.Dispose(); icons = null; throw; }
				}
				users++;
				leased = true;
			}
			var index = Array.IndexOf(Names, GetImageName());
			return icons[index < 0 ? 0 : index];
		}
		public override void Removed()
		{
			if (leased)
			{
				leased = false;
				if (--users == 0) { sheet.Dispose(); sheet = null; icons = null; }
			}
			base.Removed();
		}
	}
}
