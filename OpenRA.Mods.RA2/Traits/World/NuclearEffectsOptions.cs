using System.Collections.Generic;
using OpenRA.Mods.Common;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[TraitLocation(SystemActors.World)]
	public sealed class NuclearEffectsOptionsInfo : TraitInfo, ILobbyOptions
	{
		public const string AirborneRadiation = "airborne-radiation";
		public const string NuclearOreDamage = "nuclear-ore-damage";

		IEnumerable<LobbyOption> ILobbyOptions.LobbyOptions(MapPreview map)
		{
			yield return new LobbyBooleanOption(map, AirborneRadiation, "checkbox-airborne-radiation.label",
				"checkbox-airborne-radiation.description", true, 11, false, false);
			yield return new LobbyBooleanOption(map, NuclearOreDamage, "checkbox-nuclear-ore-damage.label",
				"checkbox-nuclear-ore-damage.description", true, 12, false, false);
		}

		public override object Create(ActorInitializer init) => new object();
	}
}
