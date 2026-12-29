using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;

namespace OpenRA
{
	public sealed class RuntimeMapOverlayConfiguration : IGlobalModData
	{
		public readonly string Type;
		public readonly string Directory = "^SupportDir|Mods";
		public RuntimeMapOverlayConfiguration() { }
		public RuntimeMapOverlayConfiguration(MiniYaml yaml) { FieldLoader.Load(this, yaml); }
	}

	// Implementations capture immutable user-content state once per ModData lifetime.
	public interface IRuntimeMapOverlay
	{
		void Initialize(ModData modData, string directory);
		string Fingerprint { get; }
		string ModeId => null;
		MiniYaml PreviewRules { get; }
		void Apply(Map map);
		void ReportFailure(Exception exception);
		IReadOnlyList<string> PrepareMapDirectories(ModData modData);
	}

	public interface IRoomMapValidator
	{
		void ValidateRoomMap(ModData modData, string path);
	}

	// A converted map can carry a complete frozen gameplay snapshot of its selected MOD.
	// Validate identity before any overlay is applied; a bad map must not deactivate the MOD.
	public interface IRuntimeRulesSnapshot : Traits.ITraitInfoInterface
	{
		void ValidateRuntimeIdentity(string activeFingerprint);
	}

	public static class RuntimeMapOverlayIdentity
	{
		public static string Combine(string baseline, string overlay)
		{
			if (string.IsNullOrEmpty(overlay)) return baseline;
			if (overlay.Length != 64 || !Array.TrueForAll(overlay.ToCharArray(), c => c is >= '0' and <= '9' or >= 'a' and <= 'f'))
				throw new InvalidOperationException("Runtime overlay fingerprint must be lowercase SHA256.");
			using var sha = SHA256.Create();
			return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes("runtime-map-overlay-v1\0" + baseline + "\0" + overlay))).Replace("-", "").ToLowerInvariant();
		}
		public static string StorageVersion(string version, string overlay) => string.IsNullOrEmpty(overlay) ? version : version + "-mod-" + overlay;
	}
}
