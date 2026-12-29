using System;
using System.IO;
using System.IO.Compression;
using OpenRA.Graphics;
using OpenRA.Primitives;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	// A preview is disposable local presentation data. Keep it outside the orders stream.
	static class SaveGalleryPreview
	{
		public const int Width = 384;
		public const int Height = 216;
		const string Suffix = ".preview";

		public static void Write(string save, byte[] pixels)
		{
			if (save == null)
				return;
			Try(() =>
			{
				if (pixels == null)
				{
					File.Delete(save + Suffix);
					return;
				}

				var file = new FileInfo(save);
				var temp = save + Suffix + "." + Guid.NewGuid().ToString("N");
				try
				{
					using (var stream = File.Create(temp))
					using (var writer = new BinaryWriter(stream))
					{
						writer.Write(file.Length);
						writer.Write(file.LastWriteTimeUtc.Ticks);
						using var compressed = new DeflateStream(stream, CompressionLevel.Fastest, true);
						compressed.Write(pixels);
					}

					File.Move(temp, save + Suffix, true);
				}
				finally { File.Delete(temp); }
			});
		}

		public static Sprite FromPixels(byte[] pixels)
		{
			if (pixels == null || pixels.Length != Width * Height * 4)
				return null;
			var size = new Size(Width, Height);
			var sheet = new Sheet(SheetType.BGRA, size.NextPowerOf2());
			try
			{
				var buffer = sheet.GetData();
				for (var y = 0; y < Height; y++)
					pixels.AsSpan(y * Width * 4, Width * 4).CopyTo(buffer.AsSpan(y * sheet.Size.Width * 4));
				sheet.ReleaseBuffer();
				return new Sprite(sheet, new Rectangle(int2.Zero, size), TextureChannel.RGBA);
			}
			catch
			{
				sheet.Dispose();
				throw;
			}
		}

		public static Sprite Read(string save)
		{
			if (save == null || !File.Exists(save + Suffix))
				return null;

			Sprite sprite = null;
			Try(() =>
			{
				var file = new FileInfo(save);
				using var stream = File.OpenRead(save + Suffix);
				using var reader = new BinaryReader(stream);
				if (stream.Length > Width * Height * 5 || reader.ReadInt64() != file.Length ||
					reader.ReadInt64() != file.LastWriteTimeUtc.Ticks)
					return;

				using var compressed = new DeflateStream(stream, CompressionMode.Decompress);
				var size = new Size(Width, Height);
				var sheet = new Sheet(SheetType.BGRA, size.NextPowerOf2());
				try
				{
					var buffer = sheet.GetData();
					for (var y = 0; y < Height; y++)
					{
						var line = buffer.AsSpan(y * sheet.Size.Width * 4, Width * 4);
						while (line.Length > 0)
						{
							var count = compressed.Read(line);
							if (count == 0)
								throw new InvalidDataException("Truncated battlefield preview");
							line = line.Slice(count);
						}
					}

					sheet.ReleaseBuffer();
					sprite = new Sprite(sheet, new Rectangle(int2.Zero, size), TextureChannel.RGBA);
				}
				finally
				{
					if (sprite == null)
						sheet.Dispose();
				}
			});
			return sprite;
		}

		public static void Rename(string oldSave, string newSave) => Try(() =>
		{
			if (File.Exists(oldSave + Suffix))
				File.Move(oldSave + Suffix, newSave + Suffix, true);
		});

		public static void Delete(string save) => Try(() => File.Delete(save + Suffix));

		static void Try(Action action)
		{
			try { action(); }
			catch (Exception e) { Log.Write("debug", $"Save thumbnail unavailable: {e.Message}"); }
		}
	}
}
