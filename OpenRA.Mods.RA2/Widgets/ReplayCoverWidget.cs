using System;
using OpenRA.FileFormats;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Widgets
{
	// One bounded, read-only atlas shared by all visible replay cards and the detail cover.
	// Padding is only in GPU upload memory; no generated files or per-replay textures.
	public sealed class ReplayCoverWidget : ImageWidget
	{
		static Sheet atlas;
		static Sprite[] covers;
		static int users;
		bool ownsLease;

		public ReplayCoverWidget() { CoverToFit = true; GetSprite = CoverSprite; }
		ReplayCoverWidget(ReplayCoverWidget other) : base(other) { GetSprite = CoverSprite; }
		public override Widget Clone() => new ReplayCoverWidget(this);

		Sprite CoverSprite()
		{
			if (!ownsLease)
			{
				if (atlas == null)
				{
					using var stream = Game.ModData.DefaultFileSystem.Open("ra2|uibits/replay-covers-v1.png");
					var png = new Png(stream);
					if (png.Width != 1536 || png.Height != 1024)
						throw new InvalidOperationException("Unexpected replay cover atlas dimensions.");
					var loaded = new Sheet(SheetType.BGRA, new Size(2048, 1024));
					try
					{
						Util.FastCopyIntoSprite(new Sprite(loaded, new Rectangle(0, 0, png.Width, png.Height), TextureChannel.Red), png);
						loaded.ReleaseBuffer();
						var regions = new[] {
							new Rectangle(4, 4, 756, 332), new Rectangle(776, 4, 756, 332),
							new Rectangle(4, 350, 756, 328), new Rectangle(776, 350, 756, 328),
							new Rectangle(4, 694, 756, 326), new Rectangle(776, 694, 756, 326) };
						covers = new Sprite[6];
						for (var i = 0; i < covers.Length; i++) covers[i] = new Sprite(loaded, regions[i], TextureChannel.RGBA);
						atlas = loaded;
					}
					catch { loaded.Dispose(); throw; }
				}
				users++;
				ownsLease = true;
			}
			var index = GetImageName() switch { "snow" => 0, "desert" => 1, "grass" => 2, "city" => 3, "island" => 4, _ => 5 };
			return covers[index];
		}

		public override void Removed()
		{
			if (ownsLease)
			{
				ownsLease = false;
				if (--users == 0) { atlas.Dispose(); atlas = null; covers = null; }
			}
			base.Removed();
		}
	}
}
