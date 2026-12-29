using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using OpenRA.Mods;
using OpenRA.Mods.RA2.Content;

namespace OpenRA.Mods.RA2.Mods
{
	public sealed class Ra2ModProfileProvider : IModProfileProvider
	{
		public ModProfile Resolve(ModData baseRuntime, ModPackage package, string supportDirectory, CancellationToken cancellation)
		{
			var library = ModPackageLibrary.Open(supportDirectory);
			// New package-local definitions are not host exports. Redeclaring an unpublished
			// host template must not silently grant inheritance permission to that template.
			var hostDefinitions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (var path in baseRuntime.Manifest.Rules.Concat(baseRuntime.Manifest.Weapons)
				.Concat(baseRuntime.Manifest.Sequences).Concat(baseRuntime.Manifest.ModelSequences).Concat(baseRuntime.Manifest.Voices))
			{
				cancellation.ThrowIfCancellationRequested();
				using var stream = baseRuntime.DefaultFileSystem.Open(path);
				foreach (var node in MiniYaml.FromStream(stream, path)) hostDefinitions.Add(node.Key);
			}
			var localTemplates = new HashSet<string>(StringComparer.Ordinal);
			foreach (var category in new[] { "rules", "weapons", "sequences", "modelSequences", "voices" })
				foreach (var path in package.Content[category])
				{
					cancellation.ThrowIfCancellationRequested();
					var filename = Path.Combine(package.InstallPath, path);
					if (new FileInfo(filename).Length > 16 * 1024 * 1024) throw new InvalidDataException("Mod YAML exceeds parser budget");
					foreach (var node in MiniYaml.FromFile(filename))
						if (!hostDefinitions.Contains(node.Key)) localTemplates.Add(node.Key);
				}
			var resolver = new ModProfileResolver(Ra2ModProfileContract.Create(baseRuntime, localTemplates));
			var retailStatus = new Lazy<RetailContentStatus>(() => new RetailContentCatalog().Inspect(Path.Combine(supportDirectory, "Content", "ra2")));
			ModProfileResource Resource(string resource)
			{
				cancellation.ThrowIfCancellationRequested();
				var status = retailStatus.Value;
				if ((resource == "ra2-retail" && !status.CanLaunchBaseGame) ||
					(resource == "yuris-revenge-retail" && !status.CanLaunchYuriGame) ||
					(resource != "ra2-retail" && resource != "yuris-revenge-retail"))
					throw new InvalidDataException("请先导入此 Mod 所需的基础游戏资源：" + resource);
				// RetailContentCatalog validates actual local archive headers/indexes. Gameplay
				// comes from host/package YAML; the host digest is a capability identity, not
				// a hash of retail bytes. Localized audio/art archives may legitimately differ.
				return new ModProfileResource(resource, baseRuntime.RuntimeContract.Digest);
			}
			void Validate(ModPackage entry, IReadOnlyDictionary<string, List<MiniYamlNode>> documents)
			{
				var actors = new HashSet<string>(baseRuntime.DefaultRules.Actors.Keys, StringComparer.Ordinal);
				foreach (var path in entry.Content["rules"]) foreach (var actor in documents[path]) actors.Add(actor.Key.ToLowerInvariant());
				var factions = documents.Where(d => entry.Content["rules"].Contains(d.Key)).SelectMany(d => d.Value)
					.SelectMany(a => a.Value.Nodes).Where(t => t.Key.StartsWith("Faction@", StringComparison.Ordinal))
					.SelectMany(t => t.Value.Nodes).Where(f => f.Key == "InternalName").Select(f => f.Value.Value).ToArray();
				if (!factions.Contains(entry.DefaultFaction, StringComparer.Ordinal)) throw new InvalidDataException("Mod 默认阵营未定义。");
				foreach (var mapDirectory in entry.Content["mapDirectories"])
				{
					var nodes = documents[mapDirectory + "/map.yaml"];
					var mapMod = nodes.SingleOrDefault(n => n.Key == "RequiresMod")?.Value.Value;
					if (mapMod != baseRuntime.Manifest.Id) throw new InvalidDataException("Mod 地图核心不匹配。");
					var size = nodes.SingleOrDefault(n => n.Key == "MapSize")?.Value.Value?.Split(',');
					if (size == null || size.Length != 2 || size.Any(s => !int.TryParse(s, out var n) || n < 1 || n > 512)) throw new InvalidDataException("Mod 地图尺寸超出限制。");
					foreach (var actor in nodes.Single(n => n.Key == "Actors").Value.Nodes)
						if (!actors.Contains(actor.Value.Value.ToLowerInvariant())) throw new InvalidDataException("Mod 地图使用未定义单位。");
				}
			}
			return resolver.Resolve(library, package.Id, package.Version, package.PackageDigest, baseRuntime.Manifest,
				Path.Combine(supportDirectory, "ModLibrary", "profiles"), Resource, Validate, cancellation);
		}
	}
}
