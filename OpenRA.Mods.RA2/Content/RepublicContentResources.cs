using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenRA.FileSystem;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.Cnc.FileSystem;
using OpenRA.Mods.RA2.Missions;
using FS = OpenRA.FileSystem.FileSystem;

namespace OpenRA.Mods.RA2.Content
{
	// Expose data assets only. Imported INI files are interpreted by our adapters;
	// executable files, YAML, scripts and shaders never enter the runtime filesystem.
	public sealed class RepublicContentResources
	{
		sealed class Assets : IReadOnlyPackage
		{
			readonly IReadOnlyPackage source;
			readonly Dictionary<string, string> files;
			public Assets(IReadOnlyPackage source)
			{
				this.source = source;
				files = source.Contents.Where(Allowed).GroupBy(n => n.ToLowerInvariant()).ToDictionary(g => g.Key, g => g.First());
			}
			public string Name => source.Name;
			public IEnumerable<string> Contents => files.Keys;
			public bool Contains(string name) => files.ContainsKey(name.ToLowerInvariant());
			public Stream GetStream(string name) => files.TryGetValue(name.ToLowerInvariant(), out var original) ? source.GetStream(original) : null;
			public IReadOnlyPackage OpenPackage(string filename, FS context) => null;
			public void Dispose() => source.Dispose();
		}
		readonly FS filesystem;
		public IReadOnlyDictionary<string, MiniYamlNode> BaselineSequences { get; }
		public IReadOnlyDictionary<string, string> BaselineActorKeys { get; }
		readonly List<IReadOnlyPackage> mounted = new();
		public bool Exists(string filename) => filesystem.Exists(filename);
		public int SpriteFrameCount(string filename)
		{
			using var stream = filesystem.Open(filename);
			if (stream.Length < 8 || stream.Length > 64 * 1024 * 1024) throw new InvalidDataException("Invalid Republic sprite size: " + filename);
			using var reader = new BinaryReader(stream);
			if (reader.ReadUInt16() != 0) throw new InvalidDataException("Republic infantry requires TS sprite format: " + filename);
			var width = reader.ReadUInt16(); var height = reader.ReadUInt16(); var count = reader.ReadUInt16();
			if (width == 0 || height == 0 || width > 2048 || height > 2048 || count == 0 || 8L + 24L * count > stream.Length)
				throw new InvalidDataException("Invalid Republic sprite frame table: " + filename);
			return count;
		}
		public IniFile Art { get; private set; }
		public IniFile Sounds { get; private set; } = new IniFile(new MemoryStream());
		public Ra2CsfTable Text { get; }
		static bool Allowed(string name) => !name.Contains('/') && !name.Contains('\\') && new[] { ".shp", ".vxl", ".hva", ".pal", ".aud", ".wav", ".csf", ".png", ".tmp", ".tem", ".sno", ".urb", ".int", ".des", ".lun", ".ubn", ".idx", ".bag" }.Contains(Path.GetExtension(name).ToLowerInvariant());
		public RepublicContentResources(ModData mod, string directory, IniFile rules)
		{
			filesystem = mod.ModFiles;
			BaselineSequences = MiniYaml.Load(filesystem, mod.Manifest.Sequences, null).ToDictionary(n => n.Key);
			BaselineActorKeys = MiniYaml.Load(filesystem, mod.Manifest.Rules, null).ToDictionary(n => n.Key, n => n.Key, StringComparer.OrdinalIgnoreCase);
			var files = SourceFiles(directory).OrderBy(p => p, StringComparer.Ordinal).ToArray();
			Art = new IniFile(new MemoryStream());
			if (filesystem.TryOpen("sound.ini", out var baselineSounds))
			{
				using (baselineSounds)
				{
					if (baselineSounds.Length > 4 * 1024 * 1024) throw new InvalidDataException("Sound metadata exceeds 4 MiB.");
					Sounds = new IniFile(baselineSounds);
				}
			}
			foreach (var path in files.Where(p => Path.GetFileName(p).Equals("art.ini", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".art.ini", StringComparison.OrdinalIgnoreCase)))
			{
				if (new FileInfo(path).Length > 4 * 1024 * 1024) throw new InvalidDataException("Republic art metadata exceeds 4 MiB.");
				using var stream = File.OpenRead(path); Art.Load(stream);
			}
			var names = filesystem.MountedPackages.SelectMany(p => p.Contents).Where(n => !n.Contains('/') && !n.Contains('\\')).ToHashSet(StringComparer.Ordinal);
			foreach (var section in rules.Sections.Concat(Art.Sections))
			{
				foreach (var stem in new[] { section.Name, RepublicModeProfile.Value(section, "Image"), RepublicModeProfile.Value(section, "Cameo"), RepublicModeProfile.Value(section, "AltCameo") }.Where(n => n != null && LegacyMapRuleCompatibility.IsCandidateSection(n)))
					foreach (var extension in new[] { ".shp", ".vxl", ".hva", "tur.vxl", "tur.hva", "barl.vxl", "barl.hva" }) names.Add(stem.ToLowerInvariant() + extension);
			}
			foreach (var special in new[] { "ra2.csf", "art.ini", "sound.ini", "local.mix", "conquer.mix", "cameo.mix", "cache.mix", "audio.mix", "sound.mix", "generic.mix", "audio.bag", "audio.idx" }) names.Add(special);
			if (names.Count > 131072) throw new InvalidDataException("Republic resource name inventory exceeds 131072 entries.");
			try
			{
				void MountMix(Stream stream, string name, int depth)
				{
					if (depth > 8 || mounted.Count >= 64) { stream.Dispose(); throw new InvalidDataException("Mod archive nesting exceeds bounded limits."); }
					var package = new MixLoader.MixFile(stream, name, names.ToArray());
					try
					{
						foreach (var metadataName in new[] { "sound.ini", "art.ini" })
							if (package.Contains(metadataName))
							{
								using var metadata = package.GetStream(metadataName);
								if (metadata.Length > 4 * 1024 * 1024) throw new InvalidDataException("Mod metadata exceeds 4 MiB.");
								if (metadataName == "sound.ini") Sounds = new IniFile(metadata); else Art = new IniFile(metadata);
							}
						var assets = new Assets(package); filesystem.Mount(assets); mounted.Add(assets);
						foreach (var bag in package.Contents.Where(n => n.EndsWith(".bag", StringComparison.OrdinalIgnoreCase)).ToArray())
						{
							var index = Path.ChangeExtension(bag, ".idx");
							if (!package.Contains(index) || mounted.Count >= 64) throw new InvalidDataException("Mod nested audio index is missing or exceeds archive limits.");
							var audioStream = package.GetStream(bag);
							try
							{
								using var metadata = package.GetStream(index);
								RepublicAudioIndex.Validate(metadata, audioStream.Length);
								var audio = AudioBagLoader.FromIndex(audioStream, metadata, name + "|" + bag);
								filesystem.Mount(audio); mounted.Add(audio);
							}
							catch { audioStream.Dispose(); throw; }
						}
						foreach (var child in package.Contents.Where(n => n.EndsWith(".mix", StringComparison.OrdinalIgnoreCase)).ToArray())
							MountMix(package.GetStream(child), name + "|" + child, depth + 1);
					}
					catch { if (!mounted.Any(p => p.Name == package.Name)) package.Dispose(); throw; }
				}
				int Priority(string path) => Path.GetFileName(path).StartsWith("expand", StringComparison.OrdinalIgnoreCase) ? 2 : Path.GetFileName(path).StartsWith("ecache", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
				foreach (var path in files.Where(p => Path.GetExtension(p).Equals(".mix", StringComparison.OrdinalIgnoreCase) &&
					!Path.GetFileName(p).StartsWith("movies", StringComparison.OrdinalIgnoreCase) && !Path.GetFileName(p).StartsWith("maps", StringComparison.OrdinalIgnoreCase))
					.OrderBy(Priority).ThenBy(p => p, StringComparer.OrdinalIgnoreCase))
					MountMix(File.OpenRead(path), path, 0);
				foreach (var folder in files.Where(p => Allowed(Path.GetFileName(p))).Select(Path.GetDirectoryName).Distinct())
				{
					var assets = new Assets(new Folder(folder)); filesystem.Mount(assets); mounted.Add(assets);
				}
				foreach (var bag in files.Where(p => p.EndsWith(".bag", StringComparison.OrdinalIgnoreCase)))
				{
					var index = files.FirstOrDefault(p => p.Equals(Path.ChangeExtension(bag, ".idx"), StringComparison.OrdinalIgnoreCase));
					if (index == null) throw new InvalidDataException("Mod audio.bag requires its matching index.");
					using var metadata = File.OpenRead(index);
					RepublicAudioIndex.Validate(metadata, new FileInfo(bag).Length);
					var audioStream = File.OpenRead(bag);
					IReadOnlyPackage audio;
					try { audio = AudioBagLoader.FromIndex(audioStream, metadata, bag); }
					catch { audioStream.Dispose(); throw; }
					filesystem.Mount(audio); mounted.Add(audio);
				}
				foreach (var path in files.Where(p => Path.GetFileName(p).Equals("art.ini", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".art.ini", StringComparison.OrdinalIgnoreCase)))
				{
					if (new FileInfo(path).Length > 4 * 1024 * 1024) throw new InvalidDataException("Mod art metadata exceeds 4 MiB.");
					using var metadata = File.OpenRead(path); Art = new IniFile(metadata);
				}
				foreach (var path in files.Where(p => Path.GetFileName(p).Equals("sound.ini", StringComparison.OrdinalIgnoreCase) || p.EndsWith(".sound.ini", StringComparison.OrdinalIgnoreCase)))
				{
					if (new FileInfo(path).Length > 4 * 1024 * 1024) throw new InvalidDataException("Mod sound metadata exceeds 4 MiB.");
					using var metadata = File.OpenRead(path); Sounds = new IniFile(metadata);
				}
				if (filesystem.TryOpen("ra2.csf", out var csf))
				{
					using (csf) { if (csf.Length > 16 * 1024 * 1024) throw new InvalidDataException("Republic text exceeds 16 MiB."); Text = Ra2CsfTable.Parse(csf); }
				}
			}
			catch { Unmount(); throw; }
		}
		internal static IEnumerable<string> SourceFiles(string directory)
		{
			var pending = new Stack<(string Path, int Depth)>();
			pending.Push((directory, 0));
			var count = 0;
			while (pending.Count != 0)
			{
				var current = pending.Pop();
				if (current.Depth > 16) throw new InvalidDataException("Republic resources exceed directory depth limit.");
				if ((File.GetAttributes(current.Path) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Republic resources cannot follow symbolic links.");
				foreach (var path in Directory.EnumerateFileSystemEntries(current.Path))
				{
					// Converted map profiles belong to the runtime, not the imported asset package.
					if (current.Depth == 0 && Path.GetFileName(path).Equals("profiles", StringComparison.OrdinalIgnoreCase)) continue;
					if (++count > 4096) throw new InvalidDataException("Republic resources exceed 4096 entries.");
					var attributes = File.GetAttributes(path);
					if ((attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Republic resources cannot follow symbolic links.");
					if ((attributes & FileAttributes.Directory) != 0) pending.Push((path, current.Depth + 1));
					else yield return path;
				}
			}
		}

		public void Unmount()
		{
			foreach (var package in mounted.AsEnumerable().Reverse()) filesystem.Unmount(package);
			mounted.Clear();
		}
	}
}
