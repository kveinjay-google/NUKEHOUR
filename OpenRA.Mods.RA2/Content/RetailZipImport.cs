using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace OpenRA.Mods.RA2.Content
{
	// Extract only data into generated directories. Archive paths never become disk paths.
	internal sealed class RetailZipImport : IDisposable
	{
		const long MaxBytes = 16L * 1024 * 1024 * 1024;
		const int MaxEntries = 20000;
		readonly string staging;
		long extracted;
		public RetailZipImport(string contentRoot) => staging = Path.Combine(contentRoot, ".zip-import-" + Guid.NewGuid().ToString("N"));
		public long ExtractedBytes => extracted;

		public async Task<IReadOnlyList<string>> ExpandAsync(RetailImportRequest request, CancellationToken token,
			Action<long, long> progress, Action<string> phase)
		{
			var files = new List<string>();
			foreach (var source in request.SourceFiles)
			{
				token.ThrowIfCancellationRequested();
				if (!Path.GetExtension(source).Equals(".zip", StringComparison.OrdinalIgnoreCase))
				{ files.Add(source); continue; }
				CheckDirectoryBudget(source);
				if (DemoDetector.IsCandidate(source)) { files.Add(source); continue; }
				ZipArchive archive;
				try { archive = ZipFile.OpenRead(source); }
				catch (InvalidDataException) { files.Add(source); continue; } // Existing validator reports malformed ZIPs.
				using (archive)
				{
					if (archive.Entries.Count > MaxEntries) throw new InvalidDataException("ZIP 文件数量过多 / Too many ZIP entries.");
					// Preserve native map packages and their existing admission checks.
					if (archive.Entries.Any(e => e.FullName.Equals("map.yaml", StringComparison.OrdinalIgnoreCase)))
					{ files.Add(source); continue; }
					var entries = archive.Entries.Where(e => !string.IsNullOrEmpty(e.Name)
						&& PublicContentSafetyPolicy.IsSupportedDataFileName(e.Name)
						&& !Path.GetExtension(e.Name).Equals(".zip", StringComparison.OrdinalIgnoreCase)
						&& !e.FullName.Replace('\\', '/').Split('/').Any(p => p.StartsWith(".") || p == "__MACOSX")).ToArray();
					// A traversal is invalid even though paths are never used for extraction.
					foreach (var entry in archive.Entries)
					{
						var name = entry.FullName.Replace('\\', '/');
						if (name.StartsWith("/") || name.Contains(':') || name.Split('/').Contains("..")
							|| ((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000)
							throw new InvalidDataException("ZIP 包含不安全路径 / Unsafe ZIP path: " + name);
					}
					if (entries.Length == 0)
					{
						var containsInstaller = archive.Entries.Any(entry =>
							Path.GetExtension(entry.FullName).Equals(".exe", StringComparison.OrdinalIgnoreCase));
						throw new InvalidDataException(Path.GetFileName(source) + ": " + (containsInstaller
							? "ZIP 中只有安装程序，没有可导入的游戏资源。请先在电脑上安装游戏，再将完整游戏目录打包为 ZIP 导入。 / This ZIP contains a Windows installer without importable game data. Install the game on a computer, then ZIP the complete installed game folder and import it."
							: "ZIP 中未找到支持的游戏资源。请导入包含 MIX 等资源文件的完整游戏目录 ZIP。 / No supported game data was found in this ZIP. Import a ZIP of the complete game folder containing MIX resource files."));
					}
					long total = 0;
					foreach (var entry in entries)
					{
						if (entry.Length < 0 || entry.Length > MaxBytes - total - extracted)
							throw new InvalidDataException("ZIP 解压数据超过 16 GiB / ZIP expands beyond 16 GiB.");
						total += entry.Length;
					}
					Directory.CreateDirectory(staging);
					var available = request.AvailableBytes.HasValue ? request.AvailableBytes.Value - extracted
						: new DriveInfo(Path.GetFullPath(staging)).AvailableFreeSpace;
					if (available < total * 2 + 64L * 1024 * 1024)
						throw new RetailZipSpaceException();
					phase?.Invoke("正在解压游戏 ZIP / Extracting game ZIP: " + Path.GetFileName(source));
					long done = 0;
					var lastPercent = -1;
					var buffer = new byte[65536];
					foreach (var entry in entries)
					{
						token.ThrowIfCancellationRequested();
						var directory = Path.Combine(staging, Guid.NewGuid().ToString("N"));
						Directory.CreateDirectory(directory);
						var name = entry.FullName.Replace('\\', '/').Split('/').Last();
						var path = Path.Combine(directory, name);
						using var input = entry.Open();
						using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
						long length = 0;
						int read;
						while ((read = await input.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false)) > 0)
						{
							length += read;
							if (length > entry.Length) throw new InvalidDataException("ZIP entry size mismatch.");
							await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
							done += read; extracted += read;
							var percent = total == 0 ? 100 : (int)(done * 100 / total);
							if (percent != lastPercent) { progress?.Invoke(done, total); lastPercent = percent; }
						}
						if (length != entry.Length) throw new InvalidDataException("ZIP entry is truncated.");
						files.Add(path);
					}
				}
			}
			return files;
		}

		static void CheckDirectoryBudget(string path)
		{
			// Bound metadata before ZipArchive/DemoDetector materialize the directory.
			using var input = File.OpenRead(path);
			var tail = new byte[(int)Math.Min(input.Length, 65557)];
			input.Position = input.Length - tail.Length;
			var count = 0;
			while (count < tail.Length)
			{
				var read = input.Read(tail, count, tail.Length - count);
				if (read == 0) break;
				count += read;
			}
			for (var i = count - 22; i >= 0; i--)
				if (tail[i] == 0x50 && tail[i + 1] == 0x4b && tail[i + 2] == 5 && tail[i + 3] == 6
					&& i + 22 + BitConverter.ToUInt16(tail, i + 20) == count)
				{
					if (BitConverter.ToUInt16(tail, i + 10) > MaxEntries || BitConverter.ToUInt32(tail, i + 12) > 16 * 1024 * 1024)
						throw new InvalidDataException("ZIP 目录过大 / ZIP directory exceeds import limits.");
					return;
				}
		}

		public void Dispose()
		{
			try { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
			catch (IOException) { }
			catch (UnauthorizedAccessException) { }
		}
	}

	internal sealed class RetailZipSpaceException : IOException
	{
		public RetailZipSpaceException() : base("空间不足，无法解压并导入 ZIP / Not enough space to extract and import ZIP.") { }
	}
}
