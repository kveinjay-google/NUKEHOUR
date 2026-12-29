using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.Cnc.FileSystem;

namespace OpenRA.Mods.RA2.Content
{
	public sealed class ManagedMod
	{
		public string Id { get; set; }
		public string Name { get; set; }
		public string Fingerprint { get; set; }
		public string[] Rules { get; set; }
		public string[] Maps { get; set; }
		public string[] Reports { get; set; }
	}

	// All imported files stay under a caller-supplied private user-data directory.
	// Native code is never copied, loaded, or executed. Rules are translated only at map preparation.
	public sealed partial class ModManagement
	{
		const long MaxFile = 512 * 1024 * 1024;
		const long MaxTotal = 2L * 1024 * 1024 * 1024;
		const int MaxEntries = 4096;
		const int MaxArchiveEntries = 65535;
		readonly string root;
		public ModManagement(string privateRoot) { root = Path.GetFullPath(privateRoot); Directory.CreateDirectory(root); }
		readonly List<string> catalogErrors = new();
		public IReadOnlyList<string> CatalogErrors => catalogErrors.ToArray();
		static bool Digest(string id) => id != null && id.Length == 64 && id.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
		static bool RelativePath(string path) => !string.IsNullOrEmpty(path) && path.Length <= 512 && !Path.IsPathRooted(path) && !path.Contains(':') && path.Replace('\\', '/').Split('/').All(p => p.Length > 0 && p != "." && p != "..");
		static string ReadBounded(string path, int limit)
		{
			using var stream = File.OpenRead(path);
			if (stream.Length > limit) throw new InvalidDataException("Mod metadata exceeds size limit.");
			var bytes = new byte[limit + 1]; var count = 0; int read;
			while (count < bytes.Length && (read = stream.Read(bytes, count, bytes.Length - count)) != 0) count += read;
			if (count > limit) throw new InvalidDataException("Mod metadata exceeds size limit.");
			return Encoding.UTF8.GetString(bytes, 0, count);
		}
		public IReadOnlyList<ManagedMod> List()
		{
			catalogErrors.Clear(); var result = new List<ManagedMod>();
			foreach (var directory in Directory.EnumerateDirectories(root).Take(129))
			{
				if (result.Count >= 128) { catalogErrors.Add("Catalog exceeds 128 Mods."); break; }
				if (!Digest(Path.GetFileName(directory))) continue;
				try
				{
					if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Mod directory is a symbolic link.");
					var mod = JsonSerializer.Deserialize<ManagedMod>(ReadBounded(Path.Combine(directory, "manifest.json"), 262144));
					if (mod == null || mod.Id != Path.GetFileName(directory) || !Digest(mod.Fingerprint) || mod.Id != mod.Fingerprint || string.IsNullOrWhiteSpace(mod.Name) || mod.Name.Length > 128 ||
						mod.Rules == null || mod.Rules.Length > 32 || mod.Maps == null || mod.Maps.Length > 128 || mod.Reports == null || mod.Reports.Length > 128 ||
						mod.Rules.Concat(mod.Maps).Any(p => !RelativePath(p)) || mod.Reports.Any(r => r == null || r.Length > 2048)) throw new InvalidDataException("Invalid bounded Mod manifest.");
					var error = Path.Combine(directory, "runtime-error.txt");
					if (File.Exists(error)) { var text = ReadBounded(error, 8192); if (text.Length > 0) mod.Reports = mod.Reports.Concat(new[] { text }).ToArray(); }
					var compatibility = Directory.EnumerateFiles(directory, "compatibility-*.json").Take(16).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
					if (compatibility != null)
					{
						using var report = JsonDocument.Parse(ReadBounded(compatibility, 262144));
						var entries = report.RootElement.GetProperty("Entries").EnumerateArray().Take(64).Select(e => e.GetString()).Where(e => e != null && e.Length <= 512);
						mod.Reports = mod.Reports.Concat(new[] { "Compatibility conversion report (bounded excerpts; full count " + report.RootElement.GetProperty("Count").GetInt32() + "): " + compatibility }).Concat(entries).ToArray();
					}
					result.Add(mod);
				}
				catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is JsonException || e is InvalidDataException || e is KeyNotFoundException || e is InvalidOperationException || e is FormatException) { catalogErrors.Add(Path.GetFileName(directory) + ": " + e.Message); }
			}
			return result.OrderBy(m => m.Name, StringComparer.Ordinal).ToArray();
		}
		public ManagedMod Active
		{
			get
			{
				try { var file = Path.Combine(root, "active.txt"); if (!File.Exists(file)) return null; var id = ReadBounded(file, 128).Trim(); return Digest(id) ? List().FirstOrDefault(m => m.Id == id) : null; }
				catch (IOException e) { catalogErrors.Add(e.Message); return null; }
				catch (UnauthorizedAccessException e) { catalogErrors.Add(e.Message); return null; }
			}
		}
		public string IsolationKey => Active?.Fingerprint ?? "base";
		public string ContentDirectory(string id)
		{
			if (!Digest(id) || !List().Any(m => m.Id == id)) throw new InvalidDataException("Unknown imported Mod.");
			return Path.Combine(root, id);
		}
		public string ResolveContentFile(string id, string relative)
		{
			if (!RelativePath(relative)) throw new InvalidDataException("Unsafe Mod content path.");
			var directory = ContentDirectory(id); var path = Path.GetFullPath(Path.Combine(directory, relative));
			if (!path.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.Ordinal)) throw new InvalidDataException("Unsafe Mod content path.");
			for (var current = path; current != directory; current = Path.GetDirectoryName(current))
				if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Mod content symbolic links are not accepted.");
			return path;
		}
		public IReadOnlyList<string> ActiveMapFiles => Active is ManagedMod mod ? mod.Maps.Select(p => ResolveContentFile(mod.Id, p)).ToArray() : Array.Empty<string>();
		public void Activate(string id)
		{
			var mod = List().SingleOrDefault(m => m.Id == id) ?? throw new InvalidDataException("Unknown imported Mod.");
			if (mod.Rules.Length == 0) throw new InvalidDataException("This package has no compatible rules; importing files does not activate gameplay.");
			File.WriteAllText(Path.Combine(ContentDirectory(mod.Id), "runtime-error.txt"), "");
			File.WriteAllText(Path.Combine(root, "active.tmp"), mod.Id);
			File.Move(Path.Combine(root, "active.tmp"), Path.Combine(root, "active.txt"), true);
		}
		// Caller reloads on the game thread. Persist only a validated choice, and
		// restore the previous selection if loading the chosen version fails.
		public void SwitchVersion(string id, Action reload)
		{
			if (reload == null) throw new ArgumentNullException(nameof(reload));
			var previous = Active?.Id;
			if (id == null) Deactivate(); else Activate(id);
			try { reload(); }
			catch
			{
				if (previous == null) Deactivate(); else Activate(previous);
				throw;
			}
		}
		public void Deactivate() => File.WriteAllText(Path.Combine(root, "active.txt"), "");
		public IReadOnlyList<string> ApplyActiveToMap(Map map)
		{
			var mod = Active;
			if (mod == null) return Array.Empty<string>();
			var reports = new List<string>();
			foreach (var rule in mod.Rules)
			{
				using var stream = File.OpenRead(ResolveContentFile(mod.Id, rule));
				reports.AddRange(ApplyRulesToMap(map, new IniFile(stream)));
			}
			return reports;
		}
		static void ValidateZipEnvelope(string path, int maximumEntries)
		{
			using var stream = File.OpenRead(path);
			if (stream.Length > MaxFile) throw new InvalidDataException("Compressed Mod archive exceeds 512 MiB.");
			var length = (int)Math.Min(stream.Length, 65557); var tail = new byte[length]; stream.Position = stream.Length - length;
			var read = 0; while (read < length) { var amount = stream.Read(tail, read, length - read); if (amount == 0) throw new InvalidDataException("Truncated ZIP directory."); read += amount; }
			for (var i = length - 22; i >= 0; i--)
			{
				if (BitConverter.ToUInt32(tail, i) != 0x06054b50 || i + 22 + BitConverter.ToUInt16(tail, i + 20) != length) continue;
				if (BitConverter.ToUInt16(tail, i + 4) != 0 || BitConverter.ToUInt16(tail, i + 6) != 0 || BitConverter.ToUInt16(tail, i + 8) != BitConverter.ToUInt16(tail, i + 10) || BitConverter.ToUInt16(tail, i + 10) > maximumEntries)
					throw new InvalidDataException("ZIP exceeds bounded entry limits; split/ZIP64 archives are unsupported.");
				var size = BitConverter.ToUInt32(tail, i + 12); var offset = BitConverter.ToUInt32(tail, i + 16);
				if (size > 4 * 1024 * 1024 || (long)offset + size != stream.Length - length + i) throw new InvalidDataException("ZIP central directory exceeds bounded metadata limits.");
				var central = new byte[(int)size]; stream.Position = offset;
				var count = 0; while (count < central.Length) { var amount = stream.Read(central, count, central.Length - count); if (amount == 0) throw new InvalidDataException("Truncated ZIP central directory."); count += amount; }
				var cursor = 0; var entries = 0;
				while (cursor < central.Length)
				{
					if (++entries > maximumEntries || central.Length - cursor < 46 || BitConverter.ToUInt32(central, cursor) != 0x02014b50) throw new InvalidDataException("Invalid bounded ZIP central directory.");
					var record = 46 + BitConverter.ToUInt16(central, cursor + 28) + BitConverter.ToUInt16(central, cursor + 30) + BitConverter.ToUInt16(central, cursor + 32);
					if (record > central.Length - cursor) throw new InvalidDataException("Truncated ZIP central entry.");
					cursor += record;
				}
				if (entries != BitConverter.ToUInt16(tail, i + 10)) throw new InvalidDataException("ZIP central entry count does not match bounded inventory.");
				return;
			}
			throw new InvalidDataException("Missing bounded ZIP directory.");
		}
		public ManagedMod ImportRepublic(string source)
		{
			if (!Directory.Exists(source) && !Path.GetExtension(source).Equals(".zip", StringComparison.OrdinalIgnoreCase))
				throw new InvalidDataException("请选择完整 GHra2 文件夹或 ZIP，不要单独选择 MIX 文件。 / Select the complete GHra2 folder or ZIP, not an individual MIX file.");
			return Import(source, "共和国之辉", true);
		}
		public void Delete(string id)
		{
			if (Active?.Id == id) throw new InvalidOperationException("Switch to base mode before deleting the active Mod.");
			Directory.Delete(ContentDirectory(id), true);
		}

		public ManagedMod Import(string source, string name, bool requireRepublic = false)
		{
			var staging = Path.Combine(root, ".import-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(staging);
			try
			{
			if (string.IsNullOrWhiteSpace(name) || name.Length > 128) throw new InvalidDataException("Mod name must contain 1..128 characters.");
			var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			var reports = new List<string>();
			var count = 0;
			long total = 0;
			HashSet<string> requiredAssets = null;
			bool Selected(string relative)
			{
				relative = relative.Replace('\\', '/');
				if (!RelativePath(relative)) throw new InvalidDataException("Unsafe archive path.");
				if (relative.Split('/').Any(part => part == "__MACOSX" || part.StartsWith("._", StringComparison.Ordinal))) return false;
				if (!requireRepublic) return true;
				return requiredAssets == null ? RepublicImportFiles.Metadata.Contains(Path.GetFileName(relative)) : requiredAssets.Contains(Path.GetFileName(relative));
			}
			void Copy(string relative, Stream stream, long length, bool extractedMetadata = false)
			{
				if (!extractedMetadata && !Selected(relative)) return;
				relative = relative.Replace('\\', '/');
				if (++count > MaxEntries || length < 0 || length > MaxFile || (total += length) > MaxTotal) throw new InvalidDataException("Mod exceeds bounded import limits.");
				if (!names.Add(relative)) throw new InvalidDataException("Unsafe archive path.");
				var extension = Path.GetExtension(relative).ToLowerInvariant();
				if (extension == ".exe" || extension == ".dll") { if (reports.Count < 128) reports.Add(relative + ": Windows native code is incompatible and was excluded."); return; }
				if (!new[] { ".ini", ".mix", ".mpr", ".mmx", ".map", ".yrm", ".oramap", ".csf", ".shp", ".vxl", ".hva", ".pal", ".png", ".aud", ".wav", ".bag", ".idx", ".tmp", ".tem", ".sno", ".urb", ".int", ".des", ".lun", ".ubn" }.Contains(extension)) return;
				var target = Path.Combine(staging, relative);
				Directory.CreateDirectory(Path.GetDirectoryName(target));
				using var output = new FileStream(target, FileMode.CreateNew);
				var buffer = new byte[65536];
				long copied = 0;
				int read;
				while ((read = stream.Read(buffer, 0, buffer.Length)) != 0) { copied += read; if (copied > length) throw new InvalidDataException("Archive entry exceeded declared size."); output.Write(buffer, 0, read); }
				if (copied != length) throw new InvalidDataException("Truncated Mod file.");
			}
			void CopySource()
			{
				if (Directory.Exists(source))
				{
					void Visit(string directory, int depth = 0)
					{
						if (++count > MaxEntries) throw new InvalidDataException("Mod directory inventory exceeds 4096 entries.");
						if (depth > 32) throw new InvalidDataException("Mod directory nesting exceeds 32 levels.");
						foreach (var path in Directory.EnumerateFileSystemEntries(directory))
						{
							if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Mod symlinks are not accepted.");
							if (Directory.Exists(path)) Visit(path, depth + 1);
							else if (Selected(Path.GetRelativePath(source, path))) { using var stream = File.OpenRead(path); Copy(Path.GetRelativePath(source, path), stream, stream.Length); }
						}
					}
					Visit(source);
				}
				else
				{
					ValidateZipEnvelope(source, requireRepublic ? MaxArchiveEntries : MaxEntries);
					using var archive = ZipFile.OpenRead(source);
					if (archive.Entries.Count > (requireRepublic ? MaxArchiveEntries : MaxEntries)) throw new InvalidDataException("Mod archive exceeds bounded inventory limits.");
					foreach (var entry in archive.Entries)
					{
						if (((entry.ExternalAttributes >> 16) & 0xf000) == 0xa000) throw new InvalidDataException("ZIP symbolic links are not accepted.");
						if (!entry.FullName.EndsWith('/') && Selected(entry.FullName)) { using var stream = entry.Open(); Copy(entry.FullName, stream, entry.Length); }
					}
				}
			}
			CopySource();
			// Expand only named rules from MIX archives; no arbitrary archive filename becomes a path.
			foreach (var path in Directory.GetFiles(staging, "*", SearchOption.AllDirectories).Where(p => Path.GetExtension(p).Equals(".mix", StringComparison.OrdinalIgnoreCase)))
			{
				// Some Republic distributions replace optional cinematics with tiny
				// placeholders. They contain no rules and are not required by this adapter.
				if (new FileInfo(path).Length < 6 && new[] { "movies01.mix", "movies02.mix", "movmd03.mix" }.Contains(Path.GetFileName(path).ToLowerInvariant()))
				{
					reports.Add("Skipped optional movie placeholder: " + Path.GetFileName(path));
					continue;
				}
				using var mix = new MixLoader.MixFile(File.OpenRead(path), path, new[] { "rules.ini", "rulesmd.ini", "art.ini", "artmd.ini", "sound.ini", "soundmd.ini" });
				foreach (var rule in new[] { "rules.ini", "rulesmd.ini", "art.ini", "artmd.ini", "sound.ini", "soundmd.ini" })
					if (mix.Contains(rule)) { using var stream = mix.GetStream(rule); Copy(Path.GetRelativePath(staging, path) + "." + rule, stream, stream.Length, extractedMetadata: true); }
			}
			if (requireRepublic)
			{
				requiredAssets = RepublicImportFiles.ReferencedAssets(staging);
				CopySource();
			}

			var files = Directory.GetFiles(staging, "*", SearchOption.AllDirectories).OrderBy(p => Path.GetRelativePath(staging, p), StringComparer.Ordinal).ToArray();
			using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
			foreach (var path in files) { hash.AppendData(Encoding.UTF8.GetBytes(Path.GetRelativePath(staging, path).Replace('\\', '/') + "\0" + new FileInfo(path).Length + "\0")); using var stream = File.OpenRead(path); var buffer = new byte[65536]; int n; while ((n = stream.Read(buffer, 0, buffer.Length)) > 0) hash.AppendData(buffer, 0, n); }
			var fingerprint = Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant();
			var mod = new ManagedMod { Id = fingerprint, Name = name, Fingerprint = fingerprint,
				Rules = files.Where(p => Path.GetFileName(p).Equals("rules.ini", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".rules.ini", StringComparison.OrdinalIgnoreCase) || Path.GetFileName(p).Equals("rulesmd.ini", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".rulesmd.ini", StringComparison.OrdinalIgnoreCase)).Select(p => Path.GetRelativePath(staging, p)).ToArray(),
				Maps = files.Where(p => new[] { ".mpr", ".mmx", ".map", ".yrm", ".oramap" }.Contains(Path.GetExtension(p).ToLowerInvariant())).Select(p => Path.GetRelativePath(staging, p)).ToArray(), Reports = reports.ToArray() };
			if (mod.Rules.Length > 32 || mod.Maps.Length > 128) throw new InvalidDataException("Mod rules/map inventory exceeds bounded limits.");
			if (requireRepublic && !mod.Rules.Any(rule =>
			{
				using var stream = File.OpenRead(Path.Combine(staging, rule));
				return IsRepublicRules(new IniFile(stream));
			})) throw new InvalidDataException("未识别到共和国之辉规则。请选完整 GHra2 目录，包含 expand01.mix；原版资源与已有 Mod 未改动。 / Republic rules not found. Select the complete GHra2 folder including expand01.mix. Base data and existing Mods are unchanged.");
			File.WriteAllText(Path.Combine(staging, "manifest.json"), JsonSerializer.Serialize(mod));
			var destination = Path.Combine(root, mod.Id);
			if (!Directory.Exists(destination)) Directory.Move(staging, destination);
			return mod;
			}
			finally { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
		}
	}
}
