using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace OpenRA.Mods
{
	/// <summary>Host-published structural capabilities; this is not a resource-integrity or gameplay verdict.</summary>
	public sealed class ModPackagePolicy
	{
		internal readonly string Contract;
		internal readonly HashSet<string> Capabilities;
		internal readonly HashSet<string> Resources;
		public ModPackagePolicy(string engineContract, IEnumerable<string> capabilities, IEnumerable<string> resourceSets)
		{
			Contract = engineContract ?? throw new ArgumentNullException(nameof(engineContract));
			Capabilities = new HashSet<string>(capabilities, StringComparer.Ordinal);
			Resources = new HashSet<string>(resourceSets, StringComparer.Ordinal);
		}
	}

	/// <summary>A verified immutable inventory. Resolution of references, traits, factions, maps and licenses is still required.</summary>
	public sealed class ModPackage
	{
		public string Id { get; internal set; }
		public string Version { get; internal set; }
		public string PackageDigest { get; internal set; }
		public string InstallPath { get; internal set; }
		public string Author { get; internal set; }
		public string Redistribution { get; internal set; }
		public string EngineContract { get; internal set; }
		public string DefaultMapDirectory { get; internal set; }
		public string DefaultFaction { get; internal set; }
		public string Preview { get; internal set; }
		public long InstalledBytes { get; internal set; }
		public IReadOnlyDictionary<string, string> Name { get; internal set; }
		public IReadOnlyDictionary<string, string> Description { get; internal set; }
		public IReadOnlyDictionary<string, IReadOnlyList<string>> Content { get; internal set; }
		public IReadOnlyList<string> Modes { get; internal set; }
		public IReadOnlyList<string> Capabilities { get; internal set; }
		public IReadOnlyList<string> ResourceSets { get; internal set; }
		// Import must never grant gameplay or redistribution permission by itself.
		public bool IsPlayable => false;
		public bool IsStructurallyValid => true;
		public string ResolutionStatus => "Requires host resource, reference, map, faction and license validation";
	}

	public static class ModPackageDisplayName
	{
		public static string Resolve(IReadOnlyDictionary<string, string> names, string language)
		{
			language ??= "en";
			string Match(string tag) => names.FirstOrDefault(pair => string.Equals(pair.Key, tag, StringComparison.OrdinalIgnoreCase)).Value;
			var exact = Match(language);
			if (exact != null) return exact;
			var chinese = language.Equals("zh-CN", StringComparison.OrdinalIgnoreCase) || language.Equals("zh-SG", StringComparison.OrdinalIgnoreCase) ? "zh-Hans" :
				language.Equals("zh-TW", StringComparison.OrdinalIgnoreCase) || language.Equals("zh-HK", StringComparison.OrdinalIgnoreCase) ? "zh-Hant" : language;
			var localized = Match(chinese);
			if (localized != null) return localized;
			var separator = language.IndexOf('-');
			return (separator > 0 ? Match(language.Substring(0, separator)) : null) ?? Match("en") ?? names.Values.First();
		}
	}

	public sealed class ModPackageProgress
	{
		public string Path { get; }
		public long VerifiedBytes { get; }
		public long TotalBytes { get; }
		internal ModPackageProgress(string path, long bytes, long total) { Path = path; VerifiedBytes = bytes; TotalBytes = total; }
	}
}
