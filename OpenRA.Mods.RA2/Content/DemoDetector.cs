using System;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace OpenRA.Mods.RA2.Content
{
	public static class DemoDetector
	{
		public static bool IsCandidate(string path)
		{
			if (string.IsNullOrEmpty(path)) return false;
			if (Path.GetFileName(path).Equals("NukeHourDemo.zip", StringComparison.OrdinalIgnoreCase)) return true;
			if (!Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase) || !File.Exists(path)) return false;
			// Do not let detection itself allocate a giant central directory.
			if (new FileInfo(path).Length > DemoValidator.MaxArchiveBytes)
			{
				// Detection must stay bounded for unrelated large retail ZIPs.
				using var stream = File.OpenRead(path);
				var buffer = new byte[65536];
				foreach (var offset in new[] { 0L, Math.Max(0, stream.Length - buffer.Length) })
				{
					stream.Position = offset;
					var read = stream.Read(buffer, 0, buffer.Length);
					if (System.Text.Encoding.ASCII.GetString(buffer, 0, read).IndexOf("manifest.json", StringComparison.OrdinalIgnoreCase) >= 0) return true;
				}
				return false;
			}
			try
			{
				using var zip = ZipFile.OpenRead(path);
				return zip.Entries.Any(entry => entry.FullName.Replace('\\', '/').Split('/').Last().Equals("manifest.json", StringComparison.OrdinalIgnoreCase));
			}
			catch (InvalidDataException) { return false; }
			catch (IOException) { return false; }
		}
	}
}
