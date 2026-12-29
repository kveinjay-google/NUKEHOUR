using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

namespace OpenRA.Mods.RA2.Content
{
	public enum ThirdPartyMapStatus { Pending, Accepted, Duplicate, Rejected }

	public sealed class ThirdPartyMapFileResult
	{
		public string SourceName { get; set; } = "";
		public long Size { get; set; }
		public string Format { get; set; } = "";
		public string Sha256 { get; set; } = "";
		public ThirdPartyMapStatus Status { get; set; }
		public string Stage { get; set; } = "intake";
		public string Reason { get; set; } = "";
		public string StagedPath { get; set; } = "";
		public IReadOnlyList<string> CompatibilityChanges { get; set; } = Array.Empty<string>();
	}

	public sealed class ThirdPartyMapImportResult
	{
		public IReadOnlyList<ThirdPartyMapFileResult> Files { get; set; } = Array.Empty<ThirdPartyMapFileResult>();
		public string ReportPath { get; set; }
		public string Summary => string.Join("; ", Enum.GetValues<ThirdPartyMapStatus>().Select(s => $"{s}: {Files.Count(f => f.Status == s)}"));
	}

	/// <summary>Bounded intake only. Candidates never enter MapFolders until engine admission succeeds.</summary>
	public static class ThirdPartyMapImporter
	{
		public const long MaximumSourceBytes = 64 * 1024 * 1024;
		public const long MaximumBundleSourceBytes = 512 * 1024 * 1024;
		public const long MaximumBundleExpandedBytes = 512 * 1024 * 1024;
		public const int MaximumBundleEntries = 8192;
		public const long MaximumEntryBytes = 32 * 1024 * 1024;
		public const long MaximumExpandedBytes = 128 * 1024 * 1024;
		public const long MaximumPendingBytes = 256 * 1024 * 1024;
		public const int MaximumEntries = 512;
		public const int MaximumMaps = 1024;
		public const int MaximumFolderEntries = 8192;
		const int ReportFlushBytes = 64 * 1024;
		internal static readonly object Sync = new();
		static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase) { ".map", ".mpr", ".yrm", ".oramap", ".zip" };
		internal static string Root(string supportPath) => Path.Combine(supportPath, "Content", "ra2-third-party-maps-v1");
		public static bool HasAccepted(string supportPath)
		{
			var accepted = Path.Combine(Root(supportPath), "accepted");
			return Directory.Exists(accepted) && Directory.EnumerateFiles(accepted, "*.json").Any(p =>
				File.Exists(Path.Combine(supportPath, "maps", "ra2", "nukehour-storage-v1", "third-party-" + Path.GetFileNameWithoutExtension(p) + ".oramap")));
		}

		public static bool HasPending(string supportPath)
		{
			var pending = Path.Combine(Root(supportPath), "pending");
			return Directory.Exists(pending) && Directory.EnumerateFiles(pending, "*.json").Any(p => new[] { ".map", ".mpr", ".yrm", ".oramap" }.Any(ext => File.Exists(Path.ChangeExtension(p, ext))));
		}

		public static ThirdPartyMapImportResult ProcessPending(ModData modData, string supportPath = null, Action<int, int, string> progress = null, string retailSupportPath = null) => ThirdPartyMapAdmission.ProcessPending(modData, supportPath, progress, retailSupportPath);
		public static string GetReportPath(string supportPath) => Path.Combine(Root(supportPath), "report.json");

		public static ThirdPartyMapImportResult Stage(IEnumerable<string> paths, string supportPath) => Stage(paths, supportPath, true);

		public static ThirdPartyMapImportResult Stage(IEnumerable<string> paths, string supportPath, bool refreshAccepted)
		{
			if (paths == null) throw new ArgumentNullException(nameof(paths));
			lock (Sync)
			{
				var files = new List<ThirdPartyMapFileResult>();
				Directory.CreateDirectory(Path.Combine(Root(supportPath), "pending"));
				foreach (var path in ExpandSources(paths, files))
				{
					if (files.Count >= MaximumMaps) { files.Add(Rejected(Path.GetFileName(path), $"Batch exceeds {MaximumMaps} maps.")); break; }
					try
					{
						var info = new FileInfo(path);
						var extension = Path.GetExtension(path).ToLowerInvariant();
						var sourceLimit = extension == ".zip" ? MaximumBundleSourceBytes : MaximumSourceBytes;
						if (!info.Exists || (info.Attributes & FileAttributes.ReparsePoint) != 0 || info.Length > sourceLimit || info.Length == 0)
							throw new InvalidDataException($"Source is missing, empty, a symbolic link, or larger than {sourceLimit / (1024 * 1024)} MiB.");
						if (!Extensions.Contains(extension)) throw new InvalidDataException("Unsupported map extension.");
						if (extension == ".zip")
						{
							using var zip = ZipFile.OpenRead(path);
							ValidateArchive(zip, mapBundle: zip.GetEntry("map.yaml") == null);
							if (zip.GetEntry("map.yaml") != null) StageOne(path, Path.GetFileName(path), ".oramap", supportPath, files, refreshAccepted);
							else
							{
								var candidates = zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name) && IsMapFile(e.FullName)).ToArray();
								if (candidates.Length == 0) throw new InvalidDataException("ZIP contains no supported maps; nested ZIP archives are not expanded.");
								foreach (var entry in candidates)
								{
									if (files.Count >= MaximumMaps) { files.Add(Rejected(entry.FullName, $"Batch exceeds {MaximumMaps} maps.")); break; }
									var temp = Path.Combine(Root(supportPath), Guid.NewGuid().ToString("N") + ".tmp");
									try
									{
										using (var input = entry.Open()) using (var output = File.Create(temp)) CopyBounded(input, output, MaximumEntryBytes);
									StageOne(temp, Path.GetFileName(path) + ":" + entry.FullName, Path.GetExtension(entry.FullName).ToLowerInvariant(), supportPath, files, refreshAccepted);
									}
									catch (Exception e) when (Recoverable(e)) { files.Add(Rejected(entry.FullName, e.Message)); }
									finally { if (File.Exists(temp)) File.Delete(temp); }
								}
							}
						}
						else StageOne(path, Path.GetFileName(path), extension, supportPath, files, refreshAccepted);
					}
					catch (Exception e) when (Recoverable(e)) { files.Add(Rejected(Path.GetFileName(path), e.Message)); }
				}
				return SaveReport(supportPath, files);
			}
		}

		static bool IsMapFile(string path) => Extensions.Contains(Path.GetExtension(path)) && !Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase);

		static IReadOnlyList<string> ExpandSources(IEnumerable<string> paths, List<ThirdPartyMapFileResult> results)
		{
			var sources = new List<string>();
			var scanned = 0;
			foreach (var path in paths.Take(MaximumMaps + 1))
			{
				if (sources.Count > MaximumMaps) break;
				if (!Directory.Exists(path)) { sources.Add(path); continue; }
				var before = sources.Count;
				try
				{
					if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
						throw new InvalidDataException("Symbolic-link folders are unsupported.");
					var folders = new Stack<string>();
					folders.Push(path);
					while (folders.Count != 0 && sources.Count <= MaximumMaps)
						foreach (var entry in Directory.EnumerateFileSystemEntries(folders.Pop()))
						{
							if (++scanned > MaximumFolderEntries)
								throw new InvalidDataException("Folder scan exceeds 8192 entries; select a smaller map folder.");
							var attributes = File.GetAttributes(entry);
							// Never follow links, including directory loops or links outside the selection.
							if ((attributes & FileAttributes.ReparsePoint) != 0) continue;
							if ((attributes & FileAttributes.Directory) != 0) folders.Push(entry);
							else if (Extensions.Contains(Path.GetExtension(entry))) sources.Add(entry);
							if (sources.Count > MaximumMaps) break;
						}
					if (sources.Count == before)
						throw new InvalidDataException("Folder contains no supported maps or ZIP bundles.");
				}
				catch (Exception e) when (Recoverable(e)) { results.Add(Rejected(Path.GetFileName(path), e.Message)); }
			}
			return sources;
		}

		static ThirdPartyMapFileResult Rejected(string name, string reason) => new() { SourceName = name, Status = ThirdPartyMapStatus.Rejected, Reason = reason };
		internal static bool Recoverable(Exception e) => e is not OutOfMemoryException && e is not StackOverflowException;
		static void StageOne(string path, string name, string extension, string supportPath, List<ThirdPartyMapFileResult> files, bool refreshAccepted)
		{
			var result = new ThirdPartyMapFileResult { SourceName = name, Size = new FileInfo(path).Length, Format = extension };
			files.Add(result);
			try
			{
				using (var source = File.OpenRead(path)) result.Sha256 = Convert.ToHexString(SHA256.Create().ComputeHash(source)).ToLowerInvariant();
				if (extension == ".oramap") ThirdPartyMapAdmission.ValidatePackageStructure(path);
				else ThirdPartyMapAdmission.ValidateLegacyStructure(path);
				var pending = Path.Combine(Root(supportPath), "pending", result.Sha256 + ".json");
				var accepted = Path.Combine(Root(supportPath), "accepted", result.Sha256 + ".json");
				var acceptedPackage = Path.Combine(supportPath, "maps", "ra2", "nukehour-storage-v1", "third-party-" + result.Sha256 + ".oramap");
				var pendingExists = File.Exists(pending) && new[] { ".map", ".mpr", ".yrm", ".oramap" }.Any(ext => File.Exists(Path.Combine(Root(supportPath), "pending", result.Sha256 + ext)));
				var acceptedExists = File.Exists(accepted) && File.Exists(acceptedPackage);
				if (pendingExists || (acceptedExists && !refreshAccepted))
				{
					result.Status = ThirdPartyMapStatus.Duplicate;
					result.Reason = acceptedExists ? "Already admitted." : "Already waiting for engine compatibility checks.";
					return;
				}
				result.StagedPath = Path.Combine(Root(supportPath), "pending", result.Sha256 + extension);
				var currentBytes = Directory.EnumerateFiles(Path.GetDirectoryName(pending)).Where(p => !p.EndsWith(".json", StringComparison.Ordinal)).Sum(p => new FileInfo(p).Length);
				if (currentBytes + result.Size > MaximumPendingBytes) throw new InvalidDataException("Pending map storage exceeds 256 MiB; check the current pending maps before adding more.");
				var temp = result.StagedPath + ".tmp-" + Guid.NewGuid().ToString("N");
				try { File.Copy(path, temp); File.Move(temp, result.StagedPath, true); }
				finally { if (File.Exists(temp)) File.Delete(temp); }
				result.Status = ThirdPartyMapStatus.Pending;
				result.Stage = "engine-pending";
				result.Reason = "Waiting for current engine compatibility checks; base game resources are required. Hidden from the map list.";
				WriteFileResult(pending, result);
			}
			catch (Exception e) when (Recoverable(e)) { result.Status = ThirdPartyMapStatus.Rejected; result.Reason = e.Message; }
		}

		internal static void ValidateArchive(ZipArchive zip, bool mapBundle = false)
		{
			var entryLimit = mapBundle ? MaximumBundleEntries : MaximumEntries;
			var expandedLimit = mapBundle ? MaximumBundleExpandedBytes : MaximumExpandedBytes;
			if (zip.Entries.Count > entryLimit) throw new InvalidDataException($"ZIP exceeds {entryLimit} entries.");
			long total = 0;
			var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (var entry in zip.Entries)
			{
				var name = entry.FullName.Replace('\\', '/');
				if (name.StartsWith('/') || name.Contains(':') || name.Split('/').Any(s => s == ".." || s == ".") || !names.Add(name) ||
					((entry.ExternalAttributes >> 16) & 0xf000) == 0xa000)
					throw new InvalidDataException("Unsafe, duplicate, or symbolic-link ZIP entry: " + name);
				// A bundle may contain readmes/installers. Never open or extract them.
				// Native ORAMAP packages retain strict whole-package validation.
				if (mapBundle && !IsMapFile(name)) continue;
				total = checked(total + entry.Length);
				if (entry.Length > MaximumEntryBytes || total > expandedLimit) throw new InvalidDataException($"ZIP exceeds the 32 MiB entry / {expandedLimit / (1024 * 1024)} MiB expanded limit.");
				var ext = Path.GetExtension(name).ToLowerInvariant();
				if (new[] { ".exe", ".dll", ".so", ".dylib", ".lua", ".js", ".sh", ".bat" }.Contains(ext))
					throw new InvalidDataException("Executable or unsupported scripted entry: " + name);
			}
		}

		internal static void CopyBounded(Stream source, Stream target, long limit)
		{
			var buffer = new byte[65536]; long copied = 0; int count;
			while ((count = source.Read(buffer, 0, buffer.Length)) != 0)
			{
				copied += count;
				if (copied > limit) throw new InvalidDataException("Expanded entry exceeds its size limit.");
				target.Write(buffer, 0, count);
			}
		}

		internal static ThirdPartyMapImportResult SaveReport(string supportPath, IEnumerable<ThirdPartyMapFileResult> files)
		{
			var result = new ThirdPartyMapImportResult { Files = files.ToArray(), ReportPath = GetReportPath(supportPath) };
			AtomicJson(result.ReportPath, writer =>
			{
				writer.WriteStartObject(); writer.WriteString("ReportPath", result.ReportPath); writer.WriteString("Summary", result.Summary);
				writer.WriteStartArray("Files"); foreach (var file in result.Files) WriteResult(writer, file); writer.WriteEndArray(); writer.WriteEndObject();
			});
			return result;
		}
		internal static void WriteFileResult(string path, ThirdPartyMapFileResult file) => AtomicJson(path, writer => WriteResult(writer, file));
		static void AtomicJson(string path, Action<Utf8JsonWriter> write)
		{
			Directory.CreateDirectory(Path.GetDirectoryName(path)); var temp = path + ".tmp-" + Guid.NewGuid().ToString("N");
			try { using (var output = File.Create(temp)) using (var writer = new Utf8JsonWriter(output, new JsonWriterOptions { Indented = true })) write(writer); File.Move(temp, path, true); }
			finally { if (File.Exists(temp)) File.Delete(temp); }
		}
		static void WriteResult(Utf8JsonWriter w, ThirdPartyMapFileResult f)
		{
			w.WriteStartObject(); w.WriteString("SourceName", f.SourceName); w.WriteNumber("Size", f.Size); w.WriteString("Format", f.Format);
			w.WriteString("Sha256", f.Sha256); w.WriteString("Status", f.Status.ToString()); w.WriteString("Stage", f.Stage); w.WriteString("Reason", f.Reason); w.WriteString("StagedPath", f.StagedPath);
			// Utf8JsonWriter buffers the entire stream until Flush or Dispose. Drain
			// long reports into the temporary file without publishing partial results.
			w.WriteStartArray("CompatibilityChanges");
			foreach (var change in f.CompatibilityChanges)
			{
				w.WriteStringValue(change);
				if (w.BytesPending >= ReportFlushBytes)
					w.Flush();
			}

			w.WriteEndArray();
			w.WriteEndObject();
			if (w.BytesPending >= ReportFlushBytes)
				w.Flush();
		}
		internal static ThirdPartyMapFileResult ReadResult(JsonElement e) => new()
		{
			SourceName = e.GetProperty("SourceName").GetString(), Size = e.GetProperty("Size").GetInt64(), Format = e.GetProperty("Format").GetString(),
			Sha256 = e.GetProperty("Sha256").GetString(), Status = Enum.Parse<ThirdPartyMapStatus>(e.GetProperty("Status").GetString()),
			Stage = e.GetProperty("Stage").GetString(), Reason = e.GetProperty("Reason").GetString(), StagedPath = e.GetProperty("StagedPath").GetString(),
			CompatibilityChanges = e.TryGetProperty("CompatibilityChanges", out var changes) ? changes.EnumerateArray().Select(c => c.GetString()).ToArray() : Array.Empty<string>(),
		};
		public static ThirdPartyMapImportResult ReadLatestReport(string supportPath)
		{
			lock (Sync)
			{
				var path = GetReportPath(supportPath);
				if (!File.Exists(path)) return null;
				try
				{
					using var stream = File.OpenRead(path);
					using var doc = JsonDocument.Parse(stream);
					return new ThirdPartyMapImportResult { ReportPath = path, Files = doc.RootElement.GetProperty("Files").EnumerateArray().Select(ReadResult).ToArray() };
				}
				catch (Exception e) when (Recoverable(e)) { return null; }
			}
		}
	}
}
