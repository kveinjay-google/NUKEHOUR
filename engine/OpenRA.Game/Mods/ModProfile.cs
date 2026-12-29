using System;
using System.Collections.Generic;
using System.IO;
using OpenRA.FileSystem;

namespace OpenRA.Mods
{
	public sealed class ModProfile
	{
		public ModPackage Package { get; }
		public string RuntimeFingerprint { get; }
		public Manifest Manifest { get; }
		public string CacheDirectory { get; }
		internal ModProfile(ModPackage package, string fingerprint, Manifest manifest, string cache)
		{ Package = package; RuntimeFingerprint = fingerprint; Manifest = manifest; CacheDirectory = cache; }
		// Construction is presentation-free; Game.PrepareRoomRuntime also validates the selected map.
		public ModData CreateModData(InstalledMods installedMods, bool dedicatedServer = false) =>
			new(Manifest, installedMods, false, dedicatedServer, initializePresentation: false);
	}

	internal sealed class ModProfileManifestPackage : IReadOnlyPackage
	{
		readonly IReadOnlyPackage host;
		readonly string directory;
		internal ModProfileManifestPackage(IReadOnlyPackage host, string directory) { this.host = host; this.directory = directory; }
		public string Name => directory;
		public IEnumerable<string> Contents => host.Contents;
		public Stream GetStream(string filename) => filename == "mod.yaml" ? File.OpenRead(System.IO.Path.Combine(directory, "mod.yaml")) : host.GetStream(filename);
		public bool Contains(string filename) => filename == "mod.yaml" || host.Contains(filename);
		public IReadOnlyPackage OpenPackage(string filename, OpenRA.FileSystem.FileSystem context) => host.OpenPackage(filename, context);
		public void Dispose() { /* Shared host package ownership remains with InstalledMods. */ }
	}
}
