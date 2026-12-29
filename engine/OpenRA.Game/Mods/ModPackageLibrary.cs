using System;
using System.IO;
using System.IO.Compression;
using System.Threading;

namespace OpenRA.Mods
{
	/// <summary>Shared native-picker entry point. Installed data is not activated globally.</summary>
	public static class ModPackageLibrary
	{
		public static ModPackagePolicy DataV1Policy() => new("nukehour-ra2-data-v1",
			new[] { "ra2.voxel.v1", "ra2.sprite.v1" }, new[] { "ra2-retail", "yuris-revenge-retail" });
		public static ModPackageInstaller Open(string supportDirectory) =>
			new(System.IO.Path.Combine(supportDirectory, "ModLibrary"), DataV1Policy());
		public static bool IsStandardArchive(string path)
		{
			if (string.Equals(System.IO.Path.GetExtension(path), ".nhmod", StringComparison.OrdinalIgnoreCase)) return true;
			if (!File.Exists(path) || !string.Equals(System.IO.Path.GetExtension(path), ".zip", StringComparison.OrdinalIgnoreCase)) return false;
			if (new FileInfo(path).Length > 512L * 1024 * 1024) return false;
			using var archive = ZipFile.OpenRead(path);
			return archive.GetEntry("manifest.json") != null;
		}
		public static ModPackage Import(string supportDirectory, string archive, CancellationToken cancellation = default,
			Action<ModPackageProgress> progress = null) => Open(supportDirectory).Install(archive, progress, cancellation);
	}
}
