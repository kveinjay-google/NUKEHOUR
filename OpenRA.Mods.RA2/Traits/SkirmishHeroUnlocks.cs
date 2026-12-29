using System.Collections.Generic;
using System.Linq;
using OpenRA.Mods.Common.Traits;
using OpenRA.Network;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Allows Hollywood hero production only when the serialized local skirmish option is enabled.")]
	public sealed class SkirmishHeroUnlocksInfo : TraitInfo, ILobbyOptions, ITechTreePrerequisiteInfo
	{
		IEnumerable<LobbyOption> ILobbyOptions.LobbyOptions(MapPreview map)
		{
			yield return new LobbyBooleanOption(map, SkirmishHeroUnlockPolicy.OptionId,
				"skirmish-heroes-label", "skirmish-heroes-description", true, 7, false, false);
		}

		IEnumerable<string> ITechTreePrerequisiteInfo.Prerequisites(ActorInfo actor)
		{
			yield return SkirmishHeroUnlockPolicy.Prerequisite;
		}

		public override object Create(ActorInitializer init) => new SkirmishHeroUnlocks(init.World.LobbyInfo.GlobalSettings);
	}

	public sealed class SkirmishHeroUnlocks : ITechTreePrerequisite
	{
		readonly bool enabled;
		public SkirmishHeroUnlocks(Session.Global settings) => enabled = SkirmishHeroUnlockPolicy.Enabled(settings);
		public IEnumerable<string> ProvidesPrerequisites => enabled ?
			new[] { SkirmishHeroUnlockPolicy.Prerequisite } : Enumerable.Empty<string>();
	}
}
