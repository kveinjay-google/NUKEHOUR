using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;

namespace OpenRA.iOS;

// UIKit/renderer independent: preserve one fault's evidence before another run
// replaces engine logs. Never collect settings, accounts, saves or game resources.
static class IosFailureArchive
{
	const int FileLimit = 2 * 1024 * 1024;
	const int TotalLimit = 16 * 1024 * 1024;
	static readonly object Gate = new();

	public static bool TryPersist(IosFailureReport report, string supportDirectory, out string? path, bool logsFlushed = false)
	{
		path = null;
		lock (Gate)
		{
			string? temporary = null;
			try
			{
				var directory = Path.Combine(supportDirectory, "Diagnostics", "Failures");
				Directory.CreateDirectory(directory);
				var target = Path.Combine(directory, $"ios-failure-{report.Id}.zip");
				if (File.Exists(target)) { path = target; return true; }
				temporary = target + ".partial";
				using (var output = File.Create(temporary))
				using (var zip = new ZipArchive(output, ZipArchiveMode.Create))
				{
					Write(zip, "failure-report.txt", report.Text);
					var index = new StringBuilder("NUKE HOUR fault diagnostics\nFault ID: " + report.Id + "\n");
					index.AppendLine("Logger queue flushed before snapshot: " + logsFlushed);
					index.AppendLine("Text credentials/paths are filtered. Oversize files retain their tail; limits and unavailable files are recorded below.");
					var files = new List<string>();
					foreach (var name in new[] { "Logs", "logs", "Diagnostics" })
					{
						var folder = Path.Combine(supportDirectory, name);
						if (!Directory.Exists(folder)) continue;
						files.AddRange(Directory.EnumerateFiles(folder, "*", new EnumerationOptions
						{
							RecurseSubdirectories = true, IgnoreInaccessible = true,
							AttributesToSkip = FileAttributes.ReparsePoint, MaxRecursionDepth = 8
						}).Where(f => new[] { ".log", ".txt", ".json" }.Contains(Path.GetExtension(f).ToLowerInvariant()) ||
								(Path.GetFileName(f).Contains(".log.", StringComparison.OrdinalIgnoreCase) && int.TryParse(Path.GetExtension(f).TrimStart('.'), out _))));
					}
					foreach (var required in new[] { "graphics.log", "exception.log", "debug.log" })
						if (!files.Any(f => Path.GetFileName(f).Equals(required, StringComparison.OrdinalIgnoreCase)))
							index.AppendLine("missing: " + required);
					var remaining = TotalLimit;
					var count = 0;
					foreach (var file in files.Distinct().OrderByDescending(f => Path.GetFileName(f).Equals("graphics.log", StringComparison.OrdinalIgnoreCase))
						.ThenByDescending(f => Path.GetFileName(f).Equals("exception.log", StringComparison.OrdinalIgnoreCase)).ThenByDescending(File.GetLastWriteTimeUtc))
					{
						var name = Path.GetRelativePath(supportDirectory, file).Replace('\\', '/');
						if (count++ >= 32 || remaining <= 0) { index.AppendLine("omitted (archive limit): " + name); continue; }
						try
						{
							using var input = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
							var original = input.Length;
							var length = (int)Math.Min(original, Math.Min(FileLimit, remaining));
							var offset = original - length;
							input.Seek(offset, SeekOrigin.Begin);
							var bytes = new byte[length];
							var read = 0;
							while (read < length) { var n = input.Read(bytes, read, length - read); if (n == 0) break; read += n; }
							remaining -= read;
							using var text = new StringReader(Encoding.UTF8.GetString(bytes, 0, read));
							using var writer = new StreamWriter(zip.CreateEntry(name).Open());
							if (offset > 0) writer.WriteLine($"[truncated: retained tail starting at byte {offset}]");
							string? line;
							while ((line = text.ReadLine()) != null) writer.WriteLine(IosFailureReport.Sanitize(line));
							index.AppendLine($"{name}: original={original}, captured={read}, offset={offset}, truncated={read < original}");
						}
						catch (Exception e) when (e is IOException or UnauthorizedAccessException)
						{ index.AppendLine($"unavailable: {name} ({e.GetType().Name})"); }
					}
					Write(zip, "manifest.txt", index.ToString());
				}
				File.Move(temporary, target);
				path = target;
				foreach (var old in Directory.EnumerateFiles(directory, "ios-failure-*.zip").OrderByDescending(File.GetLastWriteTimeUtc).Skip(IosFailureReport.RetainedReports))
					try { File.Delete(old); } catch (IOException) { } catch (UnauthorizedAccessException) { }
				return true;
			}
			catch { return false; } // Diagnostic failures must never replace the game error.
			finally { if (temporary != null) try { File.Delete(temporary); } catch { } }
		}
	}

	static void Write(ZipArchive zip, string name, string text)
	{
		using var writer = new StreamWriter(zip.CreateEntry(name).Open());
		writer.Write(text);
	}
}
