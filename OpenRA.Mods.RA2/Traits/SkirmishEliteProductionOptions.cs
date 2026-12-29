using System.Collections.Generic;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Default-off elite production option for local skirmishes, independent of debug cheats.")]
	public sealed class SkirmishEliteProductionOptionsInfo : TraitInfo, ILobbyOptions
	{
		IEnumerable<LobbyOption> ILobbyOptions.LobbyOptions(MapPreview map)
		{
			yield return new LobbyOption(map, ProductionDurationPolicy.OptionId,
				"production-duration-label", "production-duration-description", true, 9,
				new Dictionary<string, string>
				{
					["50"] = "production-duration-50", ["60"] = "production-duration-60",
					["70"] = "production-duration-70", ["80"] = "production-duration-80",
					["90"] = "production-duration-90", ["100"] = "production-duration-100"
				}, "100", false);
			yield return new LobbyBooleanOption(map, SkirmishHeroUnlockPolicy.EliteProductionOptionId,
				"skirmish-elite-production-label", "skirmish-elite-production-description", true, 8, false, false);
		}
		public override object Create(ActorInitializer init) => new SkirmishEliteProductionOptions();
	}
	public sealed class SkirmishEliteProductionOptions { }
}
