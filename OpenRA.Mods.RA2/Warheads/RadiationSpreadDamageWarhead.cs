using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Traits;

namespace OpenRA.Mods.RA2.Warheads
{
	public sealed class RadiationSpreadDamageWarhead : SpreadDamageWarhead
	{
		public override bool IsValidAgainst(Actor victim, Actor firedBy)
			=> base.IsValidAgainst(victim, firedBy) && DamagedByTintedCells.CanReceiveRadiation(victim);
	}

	public sealed class RadiationTargetDamageWarhead : TargetDamageWarhead
	{
		public override bool IsValidAgainst(Actor victim, Actor firedBy)
			=> base.IsValidAgainst(victim, firedBy) && DamagedByTintedCells.CanReceiveRadiation(victim);
	}
}
