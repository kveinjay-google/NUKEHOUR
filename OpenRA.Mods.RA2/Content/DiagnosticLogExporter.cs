using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace OpenRA.Mods.RA2.Content
{
	// Keep complete multi-game sync reports whenever possible, with bounded memory
	// and output. An index makes any unavoidable truncation explicit.
	public static class DiagnosticLogExporter
	{
		public const long TotalLimit = 32 * 1024 * 1024;
		public static bool IsSyncReport(string file) => Path.GetFileName(file).StartsWith("syncreport-", StringComparison.OrdinalIgnoreCase);

		public static void Export(ZipArchive zip, string root, IEnumerable<string> files)
		{
			var remaining = TotalLimit;
			var index = new List<string>();
			var buffer = new byte[16384];
			foreach (var file in files.Distinct()
				.OrderByDescending(f => Path.GetFileName(f) is "ios-session.log" or "ios-session-previous.log")
				.ThenByDescending(IsSyncReport).ThenByDescending(File.GetLastWriteTimeUtc).Take(25))
			{
				try
				{
					using (var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
					{
						var original = input.Length;
						var length = Math.Min(Math.Min(original, IsSyncReport(file) ? 8 * 1024 * 1024 : 1024 * 1024), remaining);
						var offset = original - length;
						input.Seek(offset, SeekOrigin.Begin);
						long copied = 0;
						if (length > 0)
							using (var entry = zip.CreateEntry(Path.GetRelativePath(root, file)).Open())
								while (copied < length)
								{
									var read = input.Read(buffer, 0, (int)Math.Min(buffer.Length, length - copied));
									if (read == 0) break;
									entry.Write(buffer, 0, read);
									copied += read;
									remaining -= read;
								}
						index.Add($"{Path.GetRelativePath(root, file)}: original={original}, exported={copied}, offset={offset}, truncated={copied < original}");
					}
				}
				catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
				{
					index.Add($"{Path.GetRelativePath(root, file)}: unavailable ({e.GetType().Name})");
				}
			}

			using (var writer = new StreamWriter(zip.CreateEntry("log-export-index.txt").Open()))
				foreach (var line in index) writer.WriteLine(line);
		}
	}
}
