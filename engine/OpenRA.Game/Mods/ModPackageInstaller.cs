using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using static OpenRA.Mods.ModPackageFormat;

namespace OpenRA.Mods
{
	/// <summary>Synchronous bounded streaming import. Call from the host's bounded IO queue, never the render thread.</summary>
	public sealed class ModPackageInstaller
	{
		readonly string root;
		readonly ModPackagePolicy policy;
		public ModPackageInstaller(string libraryRoot, ModPackagePolicy policy)
		{
			root = System.IO.Path.GetFullPath(libraryRoot); this.policy = policy ?? throw new ArgumentNullException(nameof(policy));
		}

		public ModPackage Install(string archivePath, CancellationToken cancellation = default) => Install(archivePath, null, cancellation);

		public ModPackage Install(string archivePath, Action<ModPackageProgress> progress, CancellationToken cancellation = default) => InstallCore(archivePath, progress, null, null, null, false, cancellation);

		public ModPackage InstallExpected(string archivePath, string id, string version, string digest, bool requireRoomDistribution, CancellationToken cancellation = default) =>
			InstallCore(archivePath, null, id, version, digest, requireRoomDistribution, cancellation);

		ModPackage InstallCore(string archivePath, Action<ModPackageProgress> progress, string expectedId, string expectedVersion, string expectedDigest, bool requireRoomDistribution, CancellationToken cancellation)
		{
			cancellation.ThrowIfCancellationRequested();
			Require(new[] { ".nhmod", ".zip" }.Contains(System.IO.Path.GetExtension(archivePath).ToLowerInvariant()), "Expected .nhmod or .zip");
			Directory.CreateDirectory(root); NoLinks(root);
			var stagingRoot = System.IO.Path.Combine(root, "staging"); Directory.CreateDirectory(stagingRoot); NoLinks(stagingRoot);
			var staging = System.IO.Path.Combine(stagingRoot, Guid.NewGuid().ToString("N")); Directory.CreateDirectory(staging);
			try
			{
				using var file = new FileStream(archivePath, FileMode.Open, FileAccess.Read, FileShare.Read);
				ModPackageZip.Validate(file);
				using var zip = new ZipArchive(file, ZipArchiveMode.Read, true);
				foreach (var directory in zip.Entries.Where(x => x.FullName.EndsWith("/", StringComparison.Ordinal)))
					Read(directory.Open(), 0, cancellation);
				var entries = zip.Entries.Where(x => !x.FullName.EndsWith("/", StringComparison.Ordinal)).ToDictionary(x => x.FullName, StringComparer.Ordinal);
				Require(entries.ContainsKey("files.json") && entries.ContainsKey("manifest.json"), "Missing package inventory/manifest");
				var inventoryBytes = Read(entries["files.json"].Open(), MaxJson, cancellation);
				var inventory = Inventory(inventoryBytes);
				var paths = new HashSet<string>(inventory.Select(x => x.Path), StringComparer.Ordinal);
				Require(paths.Count + 1 == entries.Count && paths.All(entries.ContainsKey), "Inventory and ZIP files differ");
				foreach (var path in paths) FileType(path);
				var manifest = Manifest(Read(entries["manifest.json"].Open(), MaxJson, cancellation), policy, paths);
				if (expectedId != null) Require(manifest.Id == expectedId && manifest.Version == expectedVersion && Hash(inventoryBytes) == expectedDigest, "Downloaded package does not match room selection");
				if (requireRoomDistribution) Require(manifest.Redistribution == "room", "Package does not permit room distribution");
				var total = inventory.Sum(x => x.Size) + inventoryBytes.Length;
				Space(total);
				long verified = inventoryBytes.Length;
				foreach (var item in inventory)
				{
					cancellation.ThrowIfCancellationRequested();
					var target = System.IO.Path.Combine(staging, item.Path); Directory.CreateDirectory(System.IO.Path.GetDirectoryName(target));
					using var source = entries[item.Path].Open(); using var destination = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None);
					using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); var buffer = new byte[65536]; long count = 0; int n;
					while ((n = source.Read(buffer, 0, buffer.Length)) > 0)
					{
						cancellation.ThrowIfCancellationRequested(); count += n; Require(count <= item.Size && count <= MaxFile && verified + n <= MaxTotal, "Actual decompressed size exceeds limit");
						Space(n); hash.AppendData(buffer, 0, n); destination.Write(buffer, 0, n); verified += n;
						progress?.Invoke(new ModPackageProgress(item.Path, verified, total));
					}
					Require(count == item.Size && string.Equals(Convert.ToHexString(hash.GetHashAndReset()), item.Hash, StringComparison.OrdinalIgnoreCase), "File size/hash mismatch: " + item.Path);
				}
				File.WriteAllBytes(System.IO.Path.Combine(staging, "files.json"), inventoryBytes);
				// Provenance declarations are validated, but cannot establish actual ownership/license permission.
				Provenance(File.OpenRead(System.IO.Path.Combine(staging, "provenance.json")), paths, cancellation);
				manifest.PackageDigest = Hash(inventoryBytes); manifest.InstalledBytes = total;
				cancellation.ThrowIfCancellationRequested();
				// Cross-process exclusive lock serializes identity checks and atomic directory commit.
				using var gate = new FileStream(System.IO.Path.Combine(root, "catalog.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
				var versionRoot = System.IO.Path.Combine(root, "packages", manifest.Id, manifest.Version);
				Directory.CreateDirectory(versionRoot); NoLinks(versionRoot);
				var destinationPath = System.IO.Path.Combine(versionRoot, manifest.PackageDigest);
				foreach (var existing in Directory.EnumerateFileSystemEntries(versionRoot)) Require(existing == destinationPath, "Same id/version has different immutable content");
				if (Directory.Exists(destinationPath))
				{
					var existing = ValidateInstalled(destinationPath, cancellation);
					Require(existing.Id == manifest.Id && existing.Version == manifest.Version && existing.PackageDigest == manifest.PackageDigest, "Installed identity mismatch"); return existing;
				}
				// The directory itself is the index record: rename publishes both inventory and content in one operation.
				Directory.Move(staging, destinationPath); manifest.InstallPath = destinationPath; return manifest;
			}
			catch (System.Text.DecoderFallbackException e) { throw new InvalidDataException("Invalid UTF-8 provenance", e); }
			catch (EndOfStreamException e) { throw new InvalidDataException("Truncated ZIP", e); }
			finally { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
		}

		public IReadOnlyList<ModPackage> ReadCatalog(CancellationToken cancellation = default)
		{
			var packages = System.IO.Path.Combine(root, "packages"); var result = new List<ModPackage>(); if (!Directory.Exists(packages)) return result.AsReadOnly();
			NoLinks(packages);
			foreach (var id in Directory.EnumerateDirectories(packages).OrderBy(x => x, StringComparer.Ordinal))
			{
				NoLinks(id);
				foreach (var version in Directory.EnumerateDirectories(id).OrderBy(x => x, StringComparer.Ordinal))
				{
					NoLinks(version); var versions = Directory.GetDirectories(version); Require(versions.Length <= 1, "Conflicting installed versions");
					foreach (var digest in versions)
					{
						var package = ValidateInstalled(digest, cancellation);
						Require(package.Id == System.IO.Path.GetFileName(id) && package.Version == System.IO.Path.GetFileName(version) && package.PackageDigest == System.IO.Path.GetFileName(digest), "Catalog identity mismatch"); result.Add(package);
					}
				}
			}
			return result.AsReadOnly();
		}

		// Rebuild only the verified inventory; never zip a mutable cache or user resource directory.
		public string Export(ModPackage package, string destination, CancellationToken cancellation = default)
		{
			if (package == null) throw new ArgumentNullException(nameof(package));
			var expected = System.IO.Path.Combine(root, "packages", package.Id, package.Version, package.PackageDigest);
			Require(System.IO.Path.GetFullPath(package.InstallPath) == expected, "Package does not belong to this library");
			var verified = ValidateInstalled(expected, cancellation);
			Require(verified.PackageDigest == package.PackageDigest, "Package identity changed");
			var inventoryBytes = Read(File.OpenRead(System.IO.Path.Combine(expected, "files.json")), MaxJson, cancellation);
			var items = Inventory(inventoryBytes);
			var full = System.IO.Path.GetFullPath(destination);
			Require(!full.StartsWith(expected + System.IO.Path.DirectorySeparatorChar, StringComparison.Ordinal), "Archive cannot be written inside installed package");
			Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full));
			var temporary = full + "." + Guid.NewGuid().ToString("N") + ".partial";
			try
			{
				using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
				{
					using (var archive = new ZipArchive(output, ZipArchiveMode.Create, true))
					{
						foreach (var item in items)
						{
							cancellation.ThrowIfCancellationRequested();
							var entry = archive.CreateEntry(item.Path, CompressionLevel.Optimal);
							entry.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
							using var source = File.OpenRead(System.IO.Path.Combine(expected, item.Path));
							using var target = entry.Open();
							using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
							var buffer = new byte[65536]; long count = 0; int n;
							while ((n = source.Read(buffer, 0, buffer.Length)) > 0)
							{
								cancellation.ThrowIfCancellationRequested(); count += n; Require(count <= item.Size, "Export source changed");
								Space(n); hash.AppendData(buffer, 0, n); target.Write(buffer, 0, n);
								Require(output.Position <= MaxArchive, "Export archive exceeds limit");
							}
							Require(count == item.Size && Convert.ToHexString(hash.GetHashAndReset()).ToLowerInvariant() == item.Hash, "Export source changed");
						}
						var inventory = archive.CreateEntry("files.json", CompressionLevel.Optimal);
						inventory.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
						using var inventoryStream = inventory.Open(); inventoryStream.Write(inventoryBytes, 0, inventoryBytes.Length);
					}
					ModPackageZip.Validate(output); output.Flush(true);
				}
				cancellation.ThrowIfCancellationRequested(); File.Move(temporary, full, true);
				return full;
			}
			finally { if (File.Exists(temporary)) File.Delete(temporary); }
		}

		ModPackage ValidateInstalled(string path, CancellationToken cancellation)
		{
			NoLinks(path); var bytes = Read(File.OpenRead(System.IO.Path.Combine(path, "files.json")), MaxJson, cancellation); var items = Inventory(bytes);
			var paths = new HashSet<string>(items.Select(x => x.Path), StringComparer.Ordinal);
			var actual = new HashSet<string>(StringComparer.Ordinal); Walk(path, path, actual);
			Require(actual.SetEquals(paths.Concat(new[] { "files.json" })), "Installed inventory differs");
			foreach (var item in items)
			{
				cancellation.ThrowIfCancellationRequested(); FileType(item.Path); var full = System.IO.Path.Combine(path, item.Path); NoLinks(full);
				using var stream = File.OpenRead(full); Require(stream.Length == item.Size, "Installed file size mismatch");
				using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256); var buffer = new byte[65536]; int n; long count = 0;
				while ((n = stream.Read(buffer, 0, buffer.Length)) > 0) { cancellation.ThrowIfCancellationRequested(); count += n; Require(count <= item.Size, "Installed file grew"); hash.AppendData(buffer, 0, n); }
				Require(count == item.Size && string.Equals(Convert.ToHexString(hash.GetHashAndReset()), item.Hash, StringComparison.OrdinalIgnoreCase), "Installed file hash mismatch");
			}
			var result = Manifest(Read(File.OpenRead(System.IO.Path.Combine(path, "manifest.json")), MaxJson, cancellation), policy, paths);
			Provenance(File.OpenRead(System.IO.Path.Combine(path, "provenance.json")), paths, cancellation);
			result.PackageDigest = Hash(bytes); result.InstallPath = path; result.InstalledBytes = items.Sum(x => x.Size) + bytes.Length; return result;
		}
		static void Walk(string rootPath, string directory, HashSet<string> files)
		{
			foreach (var item in Directory.EnumerateFileSystemEntries(directory))
			{
				NoLinks(item); var relative = System.IO.Path.GetRelativePath(rootPath, item).Replace('\\', '/'); Path(relative);
				if (Directory.Exists(item)) Walk(rootPath, item, files); else { Require(files.Count < MaxEntries && files.Add(relative), "Installed file count exceeded"); }
			}
		}
		static void NoLinks(string path)
		{
			for (var p = System.IO.Path.GetFullPath(path); p != null; p = System.IO.Path.GetDirectoryName(p))
				Require((File.GetAttributes(p) & FileAttributes.ReparsePoint) == 0, "Library paths cannot contain links");
		}
		void Space(long required) => Require(new DriveInfo(root).AvailableFreeSpace >= required + 64L * 1024 * 1024, "Insufficient disk space");
		static byte[] Read(Stream stream, long limit, CancellationToken cancellation)
		{
			using (stream) using (var output = new MemoryStream())
			{
				var buffer = new byte[65536]; int n;
				while ((n = stream.Read(buffer, 0, buffer.Length)) > 0) { cancellation.ThrowIfCancellationRequested(); Require(output.Length + n <= limit, "Metadata exceeds limit"); output.Write(buffer, 0, n); }
				return output.ToArray();
			}
		}
	}
}
