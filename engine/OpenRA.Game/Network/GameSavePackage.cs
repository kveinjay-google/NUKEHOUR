using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using OpenRA.FileSystem;

namespace OpenRA.Network
{
	/// <summary>Portable save archives contain the exact map used by the saved simulation.</summary>
	public static class GameSavePackage
	{
		const long MaximumSaveBytes = 256L * 1024 * 1024;
		const long MaximumMapBytes = 128L * 1024 * 1024;
		const string Marker = "NUKE HOUR save package v1";
		static readonly object ImportLock = new();

		public static bool IsCandidate(string path)
		{
			if (path.EndsWith(".orasav", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".orasav.zip", StringComparison.OrdinalIgnoreCase))
				return true;
			if (!path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) return false;
			try
			{
				// Probe only the ZIP directory. Resource archives can exceed save limits;
				// enforce those limits in Import after identifying a save package.
				using var archive = ZipFile.OpenRead(path);
				return archive.GetEntry("manifest.txt") != null && archive.GetEntry("save.orasav") != null;
			}
			catch (Exception e) when (e is IOException || e is InvalidDataException || e is UnauthorizedAccessException) { return false; }
		}

		public static void Export(string savePath, IReadOnlyPackage map, string destination, string mod = "ra2", string storage = "nukehour-storage-v1")
		{
			CheckSize(savePath, MaximumSaveBytes);
			var settings = GameSave.ReadPreviewSettings(savePath);
			if (map == null || Map.ComputeUID(map) != settings.Map)
				throw new InvalidDataException("找不到存档所需的原地图 / The exact saved map is unavailable.");

			// Build the map first so failures never leave a seemingly valid shared archive.
			using var mapBytes = new MemoryStream();
			using (var zip = new ZipArchive(mapBytes, ZipArchiveMode.Create, true))
			{
				long total = 0;
				var names = map.Contents.ToArray();
				if (names.Length > 512 || names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Length)
					throw new InvalidDataException("Invalid map entries.");
				foreach (var name in names)
				{
					ValidateName(name);
					using var input = map.GetStream(name);
					using var output = zip.CreateEntry(name).Open();
					total += CopyBounded(input, output, MaximumMapBytes - total);
				}
			}

			using var archive = ZipFile.Open(destination, ZipArchiveMode.Create);
			using (var writer = new StreamWriter(archive.CreateEntry("manifest.txt").Open()))
				writer.Write(Marker + "\n" + settings.Map + "\n" + mod + "\n" + storage + "\n" + Game.EngineVersion + "\n" + Path.GetFileName(savePath) + "\n");
			using (var output = archive.CreateEntry("save.orasav").Open())
			using (var input = File.OpenRead(savePath))
				CopyBounded(input, output, MaximumSaveBytes);
			using (var output = archive.CreateEntry("map.oramap").Open())
			{
				mapBytes.Position = 0;
				CopyBounded(mapBytes, output, MaximumMapBytes);
			}
		}

		public static string Import(string source, string supportPath, string mod, string storage)
		{
			const string standard = "nukehour-storage-v1";
			const string prefix = standard + "-mod-";
			var mapStorage = storage;
			if (mod == "ra2" && storage.StartsWith(prefix, StringComparison.Ordinal))
			{
				if (storage.Length != prefix.Length + 64 || !storage.Skip(prefix.Length).All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f'))
					throw new InvalidDataException("Invalid runtime mod fingerprint.");

				// Only the share manifest carries the runtime overlay fingerprint.
				if (source.EndsWith(".orasav", StringComparison.OrdinalIgnoreCase))
					throw new InvalidDataException("外部 MOD 需要完整的存档分享包 / Import the complete .orasav.zip package for this mod.");

				// User maps are mounted from the standard folder even under an
				// overlay. Only saves use the isolated runtime storage version.
				mapStorage = standard;
			}

			lock (ImportLock)
			{
				var staging = Path.Combine(supportPath, ".save-import-" + Guid.NewGuid().ToString("N"));
				Directory.CreateDirectory(staging);
				try
				{
					var save = Path.Combine(staging, "save.orasav");
					string map = null;
					string expectedUid = null;
					var saveName = Path.GetFileName(source);
					if (!source.EndsWith(".orasav", StringComparison.OrdinalIgnoreCase))
					{
						CheckSize(source, MaximumSaveBytes + MaximumMapBytes);
						using var archive = ZipFile.OpenRead(source);
						var required = new[] { "manifest.txt", "save.orasav", "map.oramap" };
						if (archive.Entries.Count != 3 || !required.All(n => archive.Entries.Count(e => e.FullName == n) == 1))
							throw new InvalidDataException("存档包内容不完整 / Invalid save package entries.");
						using (var manifest = new MemoryStream())
						{
							using var input = archive.GetEntry("manifest.txt").Open();
							CopyBounded(input, manifest, 1024);
							manifest.Position = 0;
							using var reader = new StreamReader(manifest);
							if (reader.ReadLine() != Marker) throw new InvalidDataException("Unsupported save package version.");
							expectedUid = reader.ReadLine();
							if (reader.ReadLine() != mod || reader.ReadLine() != storage)
								throw new InvalidDataException("请先启用此存档所需的相同 MOD / Enable the same mod required by this save first.");
							reader.ReadLine(); // Exporting engine version, retained for diagnostics.
							saveName = reader.ReadLine();
							ValidateName(saveName);
							if (saveName.Contains('/') || !saveName.EndsWith(".orasav", StringComparison.OrdinalIgnoreCase))
								throw new InvalidDataException("Invalid saved filename.");
						}

						Extract(archive.GetEntry("save.orasav"), save, MaximumSaveBytes);
						map = Path.Combine(staging, "map.oramap");
						Extract(archive.GetEntry("map.oramap"), map, MaximumMapBytes);
						ValidateMap(map, expectedUid);
					}
					else
					{
						if (!source.EndsWith(".orasav", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Unsupported save file.");
						CheckSize(source, MaximumSaveBytes);
						File.Copy(source, save);
					}

					var parsed = new GameSave(save);
					if (mod == "ra2")
					{
						var classic = storage == Manifest.ClassicYuriStorageVersion;
						if (parsed.Snapshot?.Rules is { } rules && rules.IsClassicYuri != classic)
							throw new InvalidDataException("请切换至存档对应的游戏版本 / Switch to the game version used by this save.");
						if (classic && map == null && parsed.Snapshot?.Rules == null)
							throw new InvalidDataException("无法识别此存档的版本，请导入完整的存档分享包 / Import the complete shared save package to identify its version.");
					}

					if (map != null && parsed.GlobalSettings.Map != expectedUid)
						throw new InvalidDataException("存档与地图不匹配 / Save and map identities differ.");
					if (map != null && !HasInstalledMap(supportPath, mod, mapStorage, expectedUid))
					{
						var maps = Path.Combine(supportPath, "maps", mod, mapStorage);
						Directory.CreateDirectory(maps);
						File.Move(map, Path.Combine(maps, "save-" + expectedUid + "-" + Guid.NewGuid().ToString("N") + ".oramap"));
					}

					var saves = Path.Combine(supportPath, "Saves", mod, storage);
					Directory.CreateDirectory(saves);
					var name = saveName;
					var target = Path.Combine(saves, name);
					if (File.Exists(target)) target = Path.Combine(saves, Path.GetFileNameWithoutExtension(name) + "-" + Guid.NewGuid().ToString("N") + ".orasav");
					File.Move(save, target);
					return target;
				}
				finally { Directory.Delete(staging, true); }
			}
		}

		static bool HasInstalledMap(string supportPath, string mod, string storage, string uid)
		{
			// Match the normal user and campaign map mounts. A map in an obsolete
			// storage directory is not necessarily discoverable by this client.
			var versions = new[] { storage, Game.EngineVersion, mod == "ra2" ? "nukehour-campaign-v1" : null,
				mod == "ra2" && storage == Manifest.ClassicYuriStorageVersion ? "nukehour-storage-v1" : null };
			foreach (var version in versions.Where(v => !string.IsNullOrEmpty(v)).Distinct())
			{
				var root = Path.Combine(supportPath, "maps", mod, version);
				if (!Directory.Exists(root)) continue;
				foreach (var path in Directory.EnumerateFileSystemEntries(root))
				{
					var folder = Directory.Exists(path) && File.Exists(Path.Combine(path, "map.yaml"));
					if (!folder && !path.EndsWith(".oramap", StringComparison.OrdinalIgnoreCase)) continue;
					try
					{
						using IReadOnlyPackage package = folder ? new Folder(path)
							: new ZipFileLoader.ReadOnlyZipFile(File.OpenRead(path), path);
						if (Map.ComputeUID(package) == uid) return true;
					}
					catch (Exception e) when (e is IOException || e is InvalidDataException
						|| e is UnauthorizedAccessException || e is YamlException || e is FormatException)
					{
						// A damaged unrelated map must not prevent importing a valid bundle.
					}
				}
			}

			return false;
		}

		static void ValidateMap(string path, string uid)
		{
			using (var zip = ZipFile.OpenRead(path))
			{
				if (zip.Entries.Count > 512 || zip.Entries.Select(e => e.FullName).Distinct(StringComparer.OrdinalIgnoreCase).Count() != zip.Entries.Count)
					throw new InvalidDataException("Invalid map entries.");
				long total = 0;
				foreach (var entry in zip.Entries)
				{
					ValidateName(entry.FullName);
					using var input = entry.Open();
					total += CopyBounded(input, Stream.Null, MaximumMapBytes - total);
				}
			}

			using var package = new ZipFileLoader.ReadOnlyZipFile(File.OpenRead(path), path);
			if (Map.ComputeUID(package) != uid) throw new InvalidDataException("地图校验失败 / Map identity mismatch.");
		}

		static void ValidateName(string name)
		{
			if (string.IsNullOrEmpty(name) || name.Contains('\\') || name.Contains(':') || name.StartsWith('/')
				|| name.Split('/').Any(p => p == ".." || p == "." || p.Length == 0))
				throw new InvalidDataException("Unsafe map path.");
		}

		static void CheckSize(string path, long limit)
		{
			var length = new FileInfo(path).Length;
			if (length == 0 || length > limit) throw new InvalidDataException("Save package exceeds the supported size.");
		}

		static void Extract(ZipArchiveEntry entry, string path, long limit)
		{
			if (entry.Length > limit) throw new InvalidDataException("Save package entry is too large.");
			using var input = entry.Open();
			using var output = File.Create(path);
			CopyBounded(input, output, limit);
		}

		static long CopyBounded(Stream input, Stream output, long limit)
		{
			var buffer = new byte[65536];
			long total = 0;
			int count;
			while ((count = input.Read(buffer, 0, buffer.Length)) != 0)
			{
				total += count;
				if (total > limit) throw new InvalidDataException("Save package expanded size exceeds the limit.");
				output.Write(buffer, 0, count);
			}

			return total;
		}
	}
}
