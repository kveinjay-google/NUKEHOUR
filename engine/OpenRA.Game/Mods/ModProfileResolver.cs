using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using static OpenRA.Mods.ModPackageFormat;

namespace OpenRA.Mods
{
	/// <summary>Fail-closed profile preparation. Host-reviewed schemas, exports and resource verification are mandatory.</summary>
	public sealed class ModProfileResolver
	{
		readonly ModProfilePolicy policy;
		static readonly HashSet<string> Forbidden = new(StringComparer.OrdinalIgnoreCase)
		{
			"FileSystem", "Assemblies", "LoadScreen", "Chrome", "ChromeLayout", "ChromeMetrics", "ServerTraits", "SystemPackages", "ContentPackages",
			"Include", "LuaScript", "ScriptTriggers", "MissionData", "Scripts", "Script", "Shader", "Shaders", "RuntimeMapOverlayConfiguration"
		};
		public ModProfileResolver(ModProfilePolicy policy) { this.policy = policy ?? throw new ArgumentNullException(nameof(policy)); }
		public void ValidateYaml(string category, string yaml, string name) => Validate(category, MiniYaml.FromString(yaml, name), null);

		List<MiniYamlNode> Validate(string category, List<MiniYamlNode> nodes, HashSet<string> packageFiles)
		{
			Require(policy.Categories.TryGetValue(category, out var rule), "No reviewed host schema for " + category);
			return Visit(nodes, rule, packageFiles, 0);
		}
		List<MiniYamlNode> Visit(IEnumerable<MiniYamlNode> nodes, ModProfileNodeRule schema, HashSet<string> files, int depth)
		{
			Require(depth <= 32, "Mod YAML depth exceeds 32");
			var result = new List<MiniYamlNode>(); var keys = new HashSet<string>(StringComparer.Ordinal);
			foreach (var node in nodes)
			{
				Require(keys.Add(node.Key), "Duplicate Mod YAML key: " + node.Key);
				var key = node.Key.TrimStart('-').Split('@')[0];
				Require(!Forbidden.Contains(key), "Forbidden host/executable field: " + key);
				Require(schema.Children.TryGetValue(key, out var child) || (child = schema.AdditionalChild) != null, "Unreviewed Mod YAML field/trait: " + key);
				if (child.CompiledType != null && OperatingSystem.IsIOS())
					Require(policy.AotTypeAvailable != null && policy.AotTypeAvailable(child.CompiledType), "Missing AOT capability: " + child.CompiledType.FullName);
				var value = node.Value.Value;
				if (key == "Inherits" && value != null)
					foreach (var template in value.Split(',').Select(x => x.Trim())) Require(policy.Templates.Contains(template), "Unpublished inheritance template: " + template);
				Require(child.ValueValidator == null || child.ValueValidator(value), "Invalid value for " + key);
				var rewritten = RewriteValue(value, files, child.VoxelReference);
				result.Add(new MiniYamlNode(node.Key, rewritten, Visit(node.Value.Nodes, child, files, depth + 1)));
			}
			return result;
		}
		string RewriteValue(string value, HashSet<string> files, bool voxelReference)
		{
			if (value == null) return null;
			var pieces = value.Split(',');
			for (var i = 0; i < pieces.Length; i++)
			{
				var part = pieces[i].Trim();
				Require(!part.Contains('\\') && !part.Contains("../", StringComparison.Ordinal) && !part.StartsWith("/", StringComparison.Ordinal) && !part.Contains("://", StringComparison.Ordinal) && !(part.Length > 1 && part[1] == ':'), "External path/URL in Mod YAML");
				if (!part.Contains('|')) { Require(!part.StartsWith("content/", StringComparison.Ordinal), "Resource references require mod| prefix"); continue; }
				if (part.StartsWith("mod|content/", StringComparison.Ordinal))
				{
					var path = part.Substring(4); Path(path); Require(files == null || files.Contains(path) || (voxelReference && files.Contains(path + ".vxl") && files.Contains(path + ".hva")), "Missing package reference: " + part);
				}
				else
				{
					Require(policy.Exports.TryGetValue(part, out var export), "Unpublished host resource: " + part); pieces[i] = export;
				}
			}
			return string.Join(",", pieces);
		}

		public ModProfile Resolve(ModPackageInstaller catalog, string id, string version, string digest, Manifest host,
			string cacheRoot, Func<string, ModProfileResource> verifyResourceSet,
			Action<ModPackage, IReadOnlyDictionary<string, List<MiniYamlNode>>> validateGameplay,
			CancellationToken cancellation = default)
		{
			if (validateGameplay == null) throw new ArgumentNullException(nameof(validateGameplay), "Actual map/faction/reference validation is mandatory");
			var package = catalog.ReadCatalog(cancellation).SingleOrDefault(x => x.Id == id && x.Version == version && x.PackageDigest == digest);
			Require(package != null && package.EngineContract == policy.EngineContract, "Package identity/contract unavailable");
			var resourceIdentities = new List<string>();
			foreach (var resource in package.ResourceSets)
			{
				cancellation.ThrowIfCancellationRequested();
				var verified = verifyResourceSet?.Invoke(resource); Require(verified != null && verified.ResourceSet == resource, "Missing or unverified resource set: " + resource);
				resourceIdentities.Add(resource + "=" + verified.GameplayFingerprint);
			}
			var files = new HashSet<string>(Directory.EnumerateFiles(package.InstallPath, "*", SearchOption.AllDirectories).Select(x => System.IO.Path.GetRelativePath(package.InstallPath, x).Replace('\\', '/')), StringComparer.Ordinal);
			var documents = new Dictionary<string, List<MiniYamlNode>>(StringComparer.Ordinal);
			void Document(string path, string category)
			{
				if (documents.ContainsKey(path)) return;
				cancellation.ThrowIfCancellationRequested();
				Require(new FileInfo(System.IO.Path.Combine(package.InstallPath, path)).Length <= 16 * 1024 * 1024, "YAML document exceeds parser budget");
				var nodes = MiniYaml.FromFile(System.IO.Path.Combine(package.InstallPath, path));
				documents.Add(path, Validate(category, nodes, files));
			}
			foreach (var category in package.Content)
				if (category.Key != "translations" && category.Key != "mapDirectories") foreach (var path in category.Value) Document(path, category.Key);
			foreach (var map in package.Content["mapDirectories"]) Document(map + "/map.yaml", "map");
			// No unexamined indirect YAML is permitted; a future contract may define explicit recursive include semantics.
			foreach (var path in files.Where(x => x.EndsWith(".yaml", StringComparison.Ordinal))) Require(documents.ContainsKey(path), "Undeclared indirect YAML requires a reviewed loader: " + path);
			validateGameplay(package, documents);
			var identityParts = new[] { "nukehour-profile-v1", package.PackageDigest, policy.EngineContract, policy.HostFingerprint, policy.AdapterVersion }.Concat(resourceIdentities.OrderBy(x => x, StringComparer.Ordinal));
			// Length-prefixed identities prevent separator collisions.
			var fingerprint = Hash(Encoding.UTF8.GetBytes(string.Concat(identityParts.Select(x => x.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + x))));
			var destination = System.IO.Path.Combine(System.IO.Path.GetFullPath(cacheRoot), fingerprint);
			CheckCachePath(System.IO.Path.GetFullPath(cacheRoot));
			CheckCachePath(destination);
			Directory.CreateDirectory(System.IO.Path.GetFullPath(cacheRoot));
			var staging = System.IO.Path.Combine(System.IO.Path.GetFullPath(cacheRoot), ".preparing-" + Guid.NewGuid().ToString("N"));
			Directory.CreateDirectory(staging);
			try
			{
				foreach (var doc in documents)
				{
					var path = System.IO.Path.Combine(staging, doc.Key); Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)); doc.Value.WriteToFile(path);
				}
				BuildManifest(host, package, staging, destination);
				cancellation.ThrowIfCancellationRequested();
				if (Directory.Exists(destination))
				{
					var expectedFiles = Directory.GetFiles(staging, "*", SearchOption.AllDirectories);
					Require(Directory.GetFiles(destination, "*", SearchOption.AllDirectories).Length == expectedFiles.Length, "Derived cache is damaged");
					foreach (var file in expectedFiles)
					{
						var target = System.IO.Path.Combine(destination, System.IO.Path.GetRelativePath(staging, file));
						CheckCachePath(target);
						using var left = File.OpenRead(file); using var right = File.OpenRead(target); using var sha = SHA256.Create();
						Require(sha.ComputeHash(left).SequenceEqual(sha.ComputeHash(right)), "Derived cache is damaged");
					}
				}
				else Directory.Move(staging, destination);
				var manifest = new Manifest(host.Id, new ModProfileManifestPackage(host.Package, destination));
				return new ModProfile(package, fingerprint, manifest, destination);
			}
			finally { if (Directory.Exists(staging)) Directory.Delete(staging, true); }
		}

		static void CheckCachePath(string path)
		{
			for (var current = path; current != null; current = System.IO.Path.GetDirectoryName(current))
				if (File.Exists(current) || Directory.Exists(current)) Require((File.GetAttributes(current) & FileAttributes.ReparsePoint) == 0, "Derived cache path contains a link");
		}

		static void BuildManifest(Manifest host, ModPackage package, string cache, string mountDirectory)
		{
			var nodes = MiniYaml.FromStream(host.Package.GetStream("mod.yaml"), "host:mod.yaml");
			Require(!nodes.Any(n => n.Key == "Include"), "Host manifest includes must be flattened by the host before profile preparation");
			void Replace(string key, IEnumerable<MiniYamlNode> children, string value = null)
			{
				var index = nodes.FindIndex(n => n.Key == key); var node = new MiniYamlNode(key, value, children);
				if (index < 0) nodes.Add(node); else nodes[index] = node;
			}
			var fs = nodes.Single(n => n.Key == "FileSystem");
			Require(fs.Value.Value == "ContentInstallerFileSystem", "Unsupported host filesystem loader");
			var fsChildren = fs.Value.Nodes.ToList(); var mounts = fsChildren.Single(n => n.Key == "SystemPackages");
			var system = mounts.Value.Nodes.ToList(); Require(!system.Any(n => n.Value.Value == "mod" || n.Value.Value == "profile"), "Reserved runtime aliases already mounted");
			system.Add(new MiniYamlNode(package.InstallPath, "mod")); system.Add(new MiniYamlNode(mountDirectory, "profile"));
			fsChildren[fsChildren.IndexOf(mounts)] = new MiniYamlNode("SystemPackages", null, system); Replace("FileSystem", fsChildren, fs.Value.Value);
			var map = new Dictionary<string, string> { ["rules"] = "Rules", ["weapons"] = "Weapons", ["sequences"] = "Sequences", ["modelSequences"] = "ModelSequences", ["voices"] = "Voices", ["translations"] = "FluentMessages" };
			foreach (var pair in map)
			{
				var existing = nodes.FirstOrDefault(n => n.Key == pair.Value)?.Value.Nodes.ToList() ?? new List<MiniYamlNode>();
				Replace(pair.Value, existing.Concat(package.Content[pair.Key].Select(path => new MiniYamlNode((pair.Key == "translations" ? "mod|" : "profile|") + path, (string)null))));
			}
			// MapCache enumerates children of each folder, so use a host-created view containing only declared maps.
			var mapRoots = package.Content["mapDirectories"].Select(path => System.IO.Path.GetDirectoryName(path).Replace('\\', '/')).Distinct(StringComparer.Ordinal);
			Replace("MapFolders", mapRoots.Select(path => new MiniYamlNode("profile|" + path, "System")));
			nodes.RemoveAll(n => n.Key == "RuntimeMapOverlayConfiguration");
			File.WriteAllText(System.IO.Path.Combine(cache, "mod.yaml"), nodes.WriteToString(), new UTF8Encoding(false));
			// Map binary/preview data are immutable inputs; profile map folders need their direct files for MapCache.
			foreach (var directory in package.Content["mapDirectories"])
				foreach (var filename in new[] { "map.bin", "map.png" }) File.Copy(System.IO.Path.Combine(package.InstallPath, directory, filename), System.IO.Path.Combine(cache, directory, filename), true);
		}
	}
}
