using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace OpenRA.Network
{
	// The menu, preview and local server must agree on the active profile and
	// on the exact slot. A backup can have the same leaf name as a live save.
	public static class SaveDirectory
	{
		static readonly char[] Invalid = Path.GetInvalidFileNameChars().Concat(new[] { '/', '\\' }).ToArray();
		static bool IsLink(FileSystemInfo info) => (info.Attributes & FileAttributes.ReparsePoint) != 0;
		static bool IsSave(string name) => name.EndsWith(".orasav", StringComparison.OrdinalIgnoreCase);

		public static IReadOnlyList<FileInfo> List(string root, out bool failed)
		{
			failed = false;
			var files = new List<FileInfo>();
			var pending = new Stack<DirectoryInfo>();
			pending.Push(new DirectoryInfo(root));
			while (pending.Count != 0)
			{
				var folder = pending.Pop();
				try
				{
					if (folder.Exists && IsLink(folder))
					{
						failed = true;
						continue;
					}

					foreach (var entry in folder.EnumerateFileSystemInfos())
					{
						if (IsLink(entry) || entry.Name.IndexOfAny(Invalid) >= 0)
							continue;
						if (entry is DirectoryInfo child)
							pending.Push(child);
						else if (entry is FileInfo file && IsSave(file.Name))
							files.Add(file);
					}
				}
				catch (DirectoryNotFoundException) { failed |= File.Exists(folder.FullName); }
				catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failed = true; }
			}

			return files.OrderByDescending(f => f.LastWriteTimeUtc).ThenBy(f => f.FullName, StringComparer.Ordinal).ToArray();
		}

		public static string EmptyMessage(string root, bool failed)
		{
			if (failed)
				return "label-gamesave-browser-inaccessible";

			// Look for other profiles only when opening an empty list. Never pass
			// those paths to the server, even when map names happen to match.
			try
			{
				var active = new DirectoryInfo(root);
				var profiles = active.Parent;
				if (profiles == null || !profiles.Exists || IsLink(profiles))
					return "label-gamesave-browser-empty";

				var result = "label-gamesave-browser-empty";
				foreach (var folder in profiles.EnumerateDirectories())
				{
					if (folder.Name == active.Name || IsLink(folder) || List(folder.FullName, out _).Count == 0)
						continue;
					if (folder.Name == Manifest.ClassicYuriStorageVersion)
						return "label-gamesave-browser-switch-classic";
					if (folder.Name == "nukehour-storage-v1")
						return "label-gamesave-browser-switch-expanded";
					if (folder.Name.Contains("-mod-", StringComparison.Ordinal))
						result = "label-gamesave-browser-switch-mod";
				}

				return result;
			}
			catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
			{
				return "label-gamesave-browser-inaccessible";
			}
		}

		public static string Key(string root, string path) =>
			Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/');

		public static string DisplayName(string root, string path) =>
			Path.ChangeExtension(Key(root, path), null);

		public static bool ValidLeaf(string filename) => !string.IsNullOrEmpty(filename) &&
			IsSave(filename) && ValidName(Path.GetFileNameWithoutExtension(filename)) &&
			filename.IndexOfAny(Invalid) < 0 && !Path.IsPathRooted(filename);

		public static string Resolve(string root, string key, bool allowFolders)
		{
			if (string.IsNullOrEmpty(key) || !IsSave(key) || Path.IsPathRooted(key) || (!allowFolders && key.Contains('/')))
				throw new InvalidDataException("Invalid save path.");

			var parts = key.Split('/');
			if (parts.Any(part => part.Length == 0 || part == "." || part == ".." ||
				part.IndexOfAny(Invalid) >= 0 || Path.IsPathRooted(part)))
				throw new InvalidDataException("Invalid save component.");

			var path = root;
			foreach (var part in parts)
			{
				if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
					throw new InvalidDataException("Linked save directory.");
				path = Path.Combine(path, part);
			}

			if ((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
				throw new InvalidDataException("Invalid save file.");
			return path;
		}

		// Leave space for the temporary suffix used during atomic replacement.
		public static bool ValidName(string name) => !string.IsNullOrWhiteSpace(name) &&
			name != "." && name != ".." && name.IndexOfAny(Invalid) < 0 && !name.Any(char.IsControl) && Encoding.UTF8.GetByteCount(name) <= 200;

		public static string NewName(string root, string title)
		{
			var safe = new StringBuilder();
			var length = 0;
			foreach (var rune in (title ?? "").EnumerateRunes())
			{
				if ((length += rune.Utf8SequenceLength) > 180)
					break;
				safe.Append(Rune.IsControl(rune) || (rune.IsBmp && Array.IndexOf(Invalid, (char)rune.Value) >= 0) ? "-" : rune.ToString());
			}

			var stem = safe.ToString().Trim();
			if (!ValidName(stem))
				stem = "Save";
			var name = stem;
			for (var i = 1; File.Exists(Path.Combine(root, name + ".orasav")); i++)
				name = stem + $" ({i})";
			return name;
		}
	}
}
