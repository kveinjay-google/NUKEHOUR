using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using OpenRA.Primitives;

namespace OpenRA.Graphics
{
	static class EastAsiaSidebarAlpha
	{
		// The outer silhouettes are matted against black in these two atlases.
		// Match decoded BGRA as well as the path so a mod replacing the PNG,
		// or a future export with real alpha, keeps its own pixels.
		static readonly (string Name, Rectangle Bounds)[] Silhouettes =
		{
			("frame", new Rectangle(0, 0, 468, 412)),
			("panel", new Rectangle(0, 414, 800, 243)),
			("panel-active", new Rectangle(0, 659, 800, 243)),
			("background-bottom", new Rectangle(470, 0, 468, 132)),
			("down", new Rectangle(470, 136, 154, 54)),
			("up", new Rectangle(624, 136, 154, 54)),
			("cancel", new Rectangle(0, 904, 680, 120))
		};

		public static Action<byte[], Size> ForImage(string image, IReadOnlyDictionary<string, Rectangle> regions)
		{
			var digest = image switch
			{
				"ra2|uibits/eastasia/hud-sidebar-japan.png" => "F006347171BE879D2406CEDA7156012031CA6AFBB228691AF6958BB961730F20",
				"ra2|uibits/eastasia/hud-sidebar-china.png" => "3DE9050A9EC3F945636FA3CD8709E2359F6B96C677F4AC03B5888B89FA9EEF5D",
				_ => null
			};

			if (digest == null)
				return null;

			return (pixels, size) =>
			{
				if (size.Width != 1024 || size.Height != 1024 || Convert.ToHexString(SHA256.HashData(pixels)) != digest)
					return;

				foreach (var (name, bounds) in Silhouettes)
				{
					// Ignore modded regions and nested icon slices inside the panels.
					if (!regions.TryGetValue(name, out var region) || region != bounds)
						continue;

					// The radar well is open at the bottom. A flood fill from all
					// four sides would erase it. Stop at the first metal on each side.
					for (var y = bounds.Top; y < bounds.Bottom; y++)
					{
						var row = y * size.Width;
						Feather(pixels, 4 * (row + bounds.Left), 4, bounds.Width / 2);
						Feather(pixels, 4 * (row + bounds.Right - 1), -4, bounds.Width / 2);
					}
				}
			};
		}

		static void Feather(byte[] pixels, int offset, int step, int count)
		{
			// Matte noise peaks at 8. Preserve the antialiased edge up to the
			// first solid rim. Black-matted RGB is already premultiplied.
			const int noise = 8;
			const int rim = 40;
			for (var i = 0; i < count; i++, offset += step)
			{
				var peak = Math.Max(pixels[offset], Math.Max(pixels[offset + 1], pixels[offset + 2]));
				if (peak >= rim || pixels[offset + 3] != 255)
					break;

				if (peak <= noise)
					pixels[offset] = pixels[offset + 1] = pixels[offset + 2] = pixels[offset + 3] = 0;
				else
					pixels[offset + 3] = (byte)Math.Max(peak, (peak - noise) * 255 / (rim - noise));
			}
		}
	}
}
