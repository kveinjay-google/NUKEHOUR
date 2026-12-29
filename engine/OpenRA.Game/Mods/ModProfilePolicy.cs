using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace OpenRA.Mods
{
	/// <summary>Explicit host-reviewed MiniYaml grammar. A compiled type alone never grants permission.</summary>
	public sealed class ModProfileNodeRule
	{
		internal IReadOnlyDictionary<string, ModProfileNodeRule> Children { get; }
		internal ModProfileNodeRule AdditionalChild { get; }
		internal Type CompiledType { get; }
		internal Func<string, bool> ValueValidator { get; }
		internal bool VoxelReference { get; }
		public ModProfileNodeRule(IReadOnlyDictionary<string, ModProfileNodeRule> children = null,
			ModProfileNodeRule additionalChild = null, Type compiledType = null, Func<string, bool> valueValidator = null, bool voxelReference = false)
		{
			Children = new ReadOnlyDictionary<string, ModProfileNodeRule>(children == null ? new Dictionary<string, ModProfileNodeRule>() : children.ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal));
			AdditionalChild = additionalChild; CompiledType = compiledType; ValueValidator = valueValidator; VoxelReference = voxelReference;
			// The reviewed fields must actually exist on the runtime's info class. Nested dictionary schemas have no Type.
			if (compiledType != null)
				foreach (var field in Children.Keys)
					if (compiledType.GetField(field, System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance) == null)
						throw new ArgumentException("Schema field does not exist on compiled type: " + compiledType.FullName + "." + field);
		}
	}

	public sealed class ModProfilePolicy
	{
		public string EngineContract { get; }
		public string HostFingerprint { get; }
		public string AdapterVersion { get; }
		internal IReadOnlyDictionary<string, ModProfileNodeRule> Categories { get; }
		internal IReadOnlyDictionary<string, string> Exports { get; }
		internal HashSet<string> Templates { get; }
		internal Func<Type, bool> AotTypeAvailable { get; }
		public ModProfilePolicy(string engineContract, string hostFingerprint, string adapterVersion,
			IReadOnlyDictionary<string, ModProfileNodeRule> categories, IReadOnlyDictionary<string, string> exports,
			IEnumerable<string> templates, Func<Type, bool> aotTypeAvailable = null)
		{
			if (string.IsNullOrWhiteSpace(hostFingerprint) || string.IsNullOrWhiteSpace(adapterVersion)) throw new ArgumentException("Host and adapter identity required");
			EngineContract = engineContract; HostFingerprint = hostFingerprint; AdapterVersion = adapterVersion;
			Categories = new ReadOnlyDictionary<string, ModProfileNodeRule>(categories.ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal));
			Exports = new ReadOnlyDictionary<string, string>(exports.ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal));
			Templates = new HashSet<string>(templates, StringComparer.Ordinal); AotTypeAvailable = aotTypeAvailable;
			foreach (var export in Exports)
				if (!(export.Key.StartsWith("base|", StringComparison.Ordinal) || export.Key.StartsWith("retail|", StringComparison.Ordinal)) || string.IsNullOrWhiteSpace(export.Value)) throw new ArgumentException("Invalid host export");
		}
	}

	/// <summary>The host verifier must inspect actual imported content, including archive integrity, and hash its gameplay identity.</summary>
	public sealed class ModProfileResource
	{
		public string ResourceSet { get; }
		public string GameplayFingerprint { get; }
		public ModProfileResource(string resourceSet, string gameplayFingerprint)
		{
			if (string.IsNullOrWhiteSpace(gameplayFingerprint)) throw new ArgumentException("Verified resource fingerprint required");
			ResourceSet = resourceSet; GameplayFingerprint = gameplayFingerprint;
		}
	}
}
