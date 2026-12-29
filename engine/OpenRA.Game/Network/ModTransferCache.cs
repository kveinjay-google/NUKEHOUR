using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace OpenRA.Network
{
	/// <summary>Quota applies only to generated transfer caches, never installed packages or user imports.</summary>
	public sealed class ModTransferCache : IDisposable
	{
		const long Quota = 2L * 1024 * 1024 * 1024;
		static readonly object Gate = new();
		static readonly Dictionary<string, long> Reserved = new(StringComparer.Ordinal);
		readonly string root;
		readonly long bytes;
		bool disposed;
		public ModTransferCache(string directory, long additionalBytes)
		{
			root = Path.GetFullPath(directory);
			if (Path.GetFileName(Path.GetDirectoryName(root)) == "room-cache") root = Path.GetDirectoryName(root);
			if (additionalBytes < 0 || additionalBytes > Quota) throw new ArgumentOutOfRangeException(nameof(additionalBytes));
			bytes = additionalBytes;
			for (var ancestor = root; ancestor != null; ancestor = Path.GetDirectoryName(ancestor))
				if (Directory.Exists(ancestor) && (File.GetAttributes(ancestor) & FileAttributes.ReparsePoint) != 0) throw new IOException("Mod cache contains a link.");
			Directory.CreateDirectory(root);
			lock (Gate)
			{
				long size = 0; var count = 0;
				foreach (var path in CacheFiles(root))
				{
					if (++count > 4096) throw new IOException("Mod 传输缓存数量已达上限。");
					var info = new FileInfo(path);
					if ((info.Attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("Mod cache contains a link.");
					if (info.LastWriteTimeUtc < DateTime.UtcNow.AddHours(-24) && (info.Extension == ".partial" || info.Extension == ".nhmod"))
					{
						try { using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { } File.Delete(path); continue; }
						catch (IOException) { }
					}
					size = checked(size + info.Length);
				}
				Reserved.TryGetValue(root, out var pending);
				if (size + pending + bytes > Quota) throw new IOException("Mod 传输缓存已满，请稍后重试。");
				Reserved[root] = pending + bytes;
			}
		}
		static IEnumerable<string> CacheFiles(string directory)
		{
			var directories = new Stack<string>(); directories.Push(directory); var entries = 0;
			while (directories.Count > 0)
				foreach (var path in Directory.EnumerateFileSystemEntries(directories.Pop()))
				{
					if (++entries > 8192) throw new IOException("Mod cache contains too many entries.");
					var attributes = File.GetAttributes(path);
					if ((attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("Mod cache contains a link.");
					if ((attributes & FileAttributes.Directory) != 0) directories.Push(path); else yield return path;
				}
		}
		public void Dispose()
		{
			lock (Gate) { if (disposed) return; disposed = true; Reserved[root] -= bytes; if (Reserved[root] == 0) Reserved.Remove(root); }
		}
	}
}
