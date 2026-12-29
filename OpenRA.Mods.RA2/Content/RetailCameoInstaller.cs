using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using OpenRA.FileFormats;
using OpenRA.Graphics;

namespace OpenRA.Mods.RA2.Content
{
	// Only metadata ships. Restored pixels are derived from the player's imported copy,
	// before optional sequences are resolved, including upgrades of existing installs.
	public static class RetailCameoInstaller
	{
		public const string Revision = "classic-scale2x-caption-v1";

		public static void EnsureInstalled(ModData modData)
		{
			var fs = modData.DefaultFileSystem;
			if (!fs.Exists("ra2|production-cameo-restoration.tsv") || !fs.Exists("cameo.pal"))
				return;

			using var paletteStream = fs.Open("cameo.pal");
			var palette = new ImmutablePalette(paletteStream, new[] { 0 }, Array.Empty<int>());
			using var metadata = new StreamReader(fs.Open("ra2|production-cameo-restoration.tsv"));
			var root = Path.Combine(Platform.SupportDir, "Content", modData.Manifest.Id, "uibits");
			var language = (FluentProvider.CurrentLanguage ?? "").StartsWith("zh", StringComparison.OrdinalIgnoreCase);
			IFont font = null;
			try
			{
				while (metadata.ReadLine() is string line)
				{
					if (line.StartsWith("#", StringComparison.Ordinal) || line.Length == 0)
						continue;
					var entry = line.Split('\t');
					if (entry.Length != 5 || entry.Take(2).Any(x => x.Length == 0 || x.Any(c => !char.IsLetterOrDigit(c) && c != '-')))
						throw new InvalidDataException("Invalid retail cameo metadata.");
					var source = entry[2];
					if (!fs.Exists(source) && source.StartsWith("cameomd|", StringComparison.Ordinal))
						source = source.Replace("cameomd|", "runtimecameomd|");
					if (!fs.Exists(source))
						continue; // Optional expansion not imported.
					try
					{
						using var input = fs.Open(source);
						if (input.Length > 4 * 1024 * 1024)
							throw new InvalidDataException("Retail cameo input exceeds limit.");
						var bytes = input.ReadAllBytes();
						var caption = entry[language ? 3 : 4];
						var identity = Revision + ":" + Convert.ToHexString(SHA256.HashData(bytes)) + ":" + caption;
						var hd = Path.Combine(root, "production-cameos-hd", entry[1], entry[0] + ".png");
						var wide = Path.Combine(root, "production-cameos-wide", entry[1], entry[0] + ".png");
						if (UsableCache(hd, identity) && UsableCache(wide, identity))
							continue;
						if (font == null)
						{
							using var fontStream = fs.Open("ra2|fonts/NotoSansCJKsc-Bold.otf");
							font = Game.Renderer.CreateRasterFont(fontStream.ReadAllBytes());
						}
						using var spriteStream = new MemoryStream(bytes, false);
						var frame = FrameLoader.GetFrames(spriteStream, modData.SpriteLoaders, source, out _)?.FirstOrDefault();
						if (frame == null || frame.Type != SpriteFrameType.Indexed8 || frame.Size.Width > 256 || frame.Size.Height > 256)
							throw new InvalidDataException("Unsupported retail cameo frame.");
						foreach (var target in new[] { (hd, 320), (wide, 432) })
						{
							if (File.Exists(target.Item1) && !File.Exists(target.Item1 + ".restoration"))
								continue; // Preserve independently imported/custom HD art.
							var pixels = Restore(frame.Data, frame.Size.Width, frame.Size.Height, palette, target.Item2, 256);
							DrawCaption(pixels, target.Item2, caption, font);
							WriteCache(target.Item1, new Png(pixels, SpriteFrameType.Rgba32, target.Item2, 256).Save(), identity);
						}
					}
					catch (Exception e) when (e is IOException || e is InvalidDataException || e is UnauthorizedAccessException)
					{
						Log.Write("debug", $"Retail cameo restoration failed for {entry[0]}: {e.Message}");
					}
				}
			}
			finally { font?.Dispose(); }
		}

		static bool UsableCache(string path, string identity) =>
			File.Exists(path) && !File.Exists(path + ".restoration") || CacheValid(path, identity);

		public static bool CacheValid(string path, string identity)
		{
			try
			{
				if (!File.Exists(path) || !File.Exists(path + ".restoration") ||
					new FileInfo(path).Length > 2 * 1024 * 1024 || new FileInfo(path + ".restoration").Length > 4096)
					return false;
				var expected = identity + ":" + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
				return File.ReadAllText(path + ".restoration") == expected;
			}
			catch (IOException) { return false; }
			catch (UnauthorizedAccessException) { return false; }
		}

		public static void WriteCache(string path, byte[] png, string identity)
		{
			Directory.CreateDirectory(Path.GetDirectoryName(path));
			File.WriteAllBytes(path + ".pending", png);
			File.Move(path + ".pending", path, true);
			File.WriteAllText(path + ".restoration.pending", identity + ":" + Convert.ToHexString(SHA256.HashData(png)));
			File.Move(path + ".restoration.pending", path + ".restoration", true);
		}

		public static byte[] Restore(byte[] indices, int width, int height, IPalette palette, int targetWidth, int targetHeight)
		{
			if (width <= 0 || height <= 0 || width > 256 || height > 256 || indices.Length != width * height ||
				targetWidth <= 0 || targetWidth > 512 || targetHeight <= 0 || targetHeight > 512)
				throw new ArgumentOutOfRangeException(nameof(width));
			var colors = indices.Select(i => palette[i]).ToArray();
			for (var pass = 0; pass < 2; pass++)
			{
				var scaled = new uint[width * height * 4];
				for (var y = 0; y < height; y++)
					for (var x = 0; x < width; x++)
					{
						var b = colors[Math.Max(0, y - 1) * width + x];
						var d = colors[y * width + Math.Max(0, x - 1)];
						var e = colors[y * width + x];
						var f = colors[y * width + Math.Min(width - 1, x + 1)];
						var h = colors[Math.Min(height - 1, y + 1) * width + x];
						var at = y * 4 * width + 2 * x;
						scaled[at] = d == b && d != h && b != f ? d : e;
						scaled[at + 1] = b == f && b != d && f != h ? f : e;
						scaled[at + 2 * width] = d == h && d != b && h != f ? d : e;
						scaled[at + 2 * width + 1] = h == f && d != h && b != f ? f : e;
					}
				colors = scaled;
				width *= 2;
				height *= 2;
			}
			var result = new byte[targetWidth * targetHeight * 4];
			for (var y = 0; y < targetHeight; y++)
				for (var x = 0; x < targetWidth; x++)
				{
					var color = colors[Math.Min(height - 1, y * height / targetHeight) * width + Math.Min(width - 1, x * width / targetWidth)];
					var at = (y * targetWidth + x) * 4;
					result[at] = (byte)(color >> 16);
					result[at + 1] = (byte)(color >> 8);
					result[at + 2] = (byte)color;
					result[at + 3] = (byte)(color >> 24);
				}
			return result;
		}

		static void DrawCaption(byte[] pixels, int width, string caption, IFont font)
		{
			FontGlyph[] glyphs = null;
			for (var size = 42; size >= 20; size--)
			{
				glyphs = caption.Select(c => font.CreateGlyph(c, size, 1)).ToArray();
				if (glyphs.Sum(g => g.Advance) <= width - 28)
					break;
			}
			for (var y = 190; y < 256; y++)
				for (var x = 0; x < width; x++)
				{
					var at = (y * width + x) * 4;
					pixels[at] = 6; pixels[at + 1] = 10; pixels[at + 2] = 14; pixels[at + 3] = 255;
				}
			var left = (int)((width - glyphs.Sum(g => g.Advance)) / 2);
			foreach (var g in glyphs)
			{
				for (var y = 0; y < g.Size.Height; y++)
					for (var x = 0; x < g.Size.Width; x++)
					{
						var px = left + g.Offset.X + x;
						var py = 240 + g.Offset.Y + y;
						if (px < 0 || px >= width || py < 190 || py >= 256)
							continue;
						var at = (py * width + px) * 4;
						var alpha = g.Data[y * g.Size.Width + x];
						for (var c = 0; c < 3; c++)
							pixels[at + c] = (byte)((255 * alpha + pixels[at + c] * (255 - alpha)) / 255);
					}
				left += (int)g.Advance;
			}
		}
	}
}
