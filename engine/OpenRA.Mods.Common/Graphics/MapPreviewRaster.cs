using System;
using OpenRA.Graphics;
using OpenRA.Primitives;

namespace OpenRA.Mods.Common.Graphics
{
	// A bounded, local-only rendering of imported map artwork. Pixels use the engine's
	// premultiplied BGRA format so the finished image needs no conversion on upload.
	public sealed class MapPreviewRaster
	{
		public readonly Rectangle Bounds;
		public readonly Size Size;
		public readonly byte[] Pixels;
		public readonly float Scale;

		public MapPreviewRaster(Rectangle bounds, int maximumDimension)
		{
			if (bounds.Width <= 0 || bounds.Height <= 0 || maximumDimension <= 0 || maximumDimension > 4096)
				throw new ArgumentOutOfRangeException(nameof(bounds));
			Bounds = bounds;
			Scale = Math.Min(1f, maximumDimension / (float)Math.Max(bounds.Width, bounds.Height));
			Size = new Size(Math.Max(1, (int)Math.Ceiling(bounds.Width * Scale)), Math.Max(1, (int)Math.Ceiling(bounds.Height * Scale)));
			Pixels = new byte[checked(Size.Width * Size.Height * 4)];
		}

		public void DrawFrame(ISpriteFrame frame, IPalette palette, float2 center, float spriteScale = 1f)
		{
			var size = frame.Size;
			if (size.Width == 0 || size.Height == 0 || spriteScale <= 0)
				return;
			var scale = Scale * spriteScale;
			var origin = Scale * (center - new float2(Bounds.X, Bounds.Y) + spriteScale * (frame.Offset - new float2(size.Width, size.Height) / 2));
			var left = Math.Max(0, (int)Math.Ceiling(origin.X - .5f));
			var top = Math.Max(0, (int)Math.Ceiling(origin.Y - .5f));
			var right = Math.Min(Size.Width, (int)Math.Ceiling(origin.X + size.Width * scale - .5f));
			var bottom = Math.Min(Size.Height, (int)Math.Ceiling(origin.Y + size.Height * scale - .5f));
			var data = frame.Data;
			for (var y = top; y < bottom; y++)
			{
				var sy = Math.Clamp((int)((y + .5f - origin.Y) / scale), 0, size.Height - 1);
				for (var x = left; x < right; x++)
				{
					var sx = Math.Clamp((int)((x + .5f - origin.X) / scale), 0, size.Width - 1);
					var index = sy * size.Width + sx;
					uint color;
					if (frame.Type == SpriteFrameType.Indexed8)
						color = palette[data[index]];
					else
					{
						var channels = frame.Type == SpriteFrameType.Bgr24 || frame.Type == SpriteFrameType.Rgb24 ? 3 : 4;
						index *= channels;
						var rgb = frame.Type == SpriteFrameType.Rgba32 || frame.Type == SpriteFrameType.Rgb24;
						var a = channels == 4 ? data[index + 3] : 255;
						var r = data[index + (rgb ? 0 : 2)];
						var g = data[index + 1];
						var b = data[index + (rgb ? 2 : 0)];
						color = (uint)(a << 24 | r << 16 | g << 8 | b);
					}

					var alpha = (int)(color >> 24);
					if (alpha == 0)
						continue;
					var target = (y * Size.Width + x) * 4;
					var inverse = 255 - alpha;
					Pixels[target] = (byte)(((color & 255) * alpha + Pixels[target] * inverse) / 255);
					Pixels[target + 1] = (byte)((((color >> 8) & 255) * alpha + Pixels[target + 1] * inverse) / 255);
					Pixels[target + 2] = (byte)((((color >> 16) & 255) * alpha + Pixels[target + 2] * inverse) / 255);
					Pixels[target + 3] = (byte)(alpha + Pixels[target + 3] * inverse / 255);
				}
			}
		}
	}
}
