using OpenRA.Mods.RA2.Content;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[TraitLocation(SystemActors.World)]
	public sealed class LegacyMapCompatibilityInfo : TraitInfo, IRuntimeRulesSnapshot
	{
		public readonly int AdapterVersion = LegacyMapCompatibilityProfile.AdapterVersion;
		public readonly string SourceSha256;
		public readonly string RequiredModFingerprint = "";
		public readonly string[] RequiredActors = System.Array.Empty<string>();
		public void ValidateRuntimeIdentity(string activeFingerprint) =>
			LegacyMapCompatibilityProfile.ValidateIdentity(AdapterVersion,RequiredModFingerprint,activeFingerprint);
		public override object Create(ActorInitializer init)
		{
			LegacyMapCompatibilityProfile.ValidateMap(init.World.Map,Game.ModData.RuntimeMapOverlay?.Fingerprint);
			return new LegacyMapCompatibility();
		}
	}
	public sealed class LegacyMapCompatibility { }
}
