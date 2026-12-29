namespace OpenRA.Mods.RA2.Missions
{
	internal sealed class RetailChemicalMissileFuse
	{
		// Retail cells contain 256 distance units; OpenRA cells contain 1024.
		const int OpenRaUnitsPerRetailUnit = 4;
		readonly WPos target;
		readonly int armDelay;
		int previousDistance;

		public RetailChemicalMissileFuse(WPos source, WPos target, int armDelay)
		{
			this.target = target;
			this.armDelay = armDelay;
			previousDistance = (source - target).Length / OpenRaUnitsPerRetailUnit;
		}

		public bool ShouldDetonate(WPos position, int elapsedTicks)
		{
			if (elapsedTicks < armDelay)
				return false;

			// The original proximity check halves the distance after arming.
			var distance = (position - target).Length / (2 * OpenRaUnitsPerRetailUnit);
			if (distance < 32 || (distance < 256 && distance > previousDistance))
				return true;

			previousDistance = distance;
			return false;
		}
	}
}
