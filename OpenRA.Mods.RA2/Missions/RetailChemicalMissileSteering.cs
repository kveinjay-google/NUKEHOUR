namespace OpenRA.Mods.RA2.Missions
{
	internal static class RetailChemicalMissileSteering
	{
		// Retail packs the turn rate into the high byte of a 16-bit angle.
		public static ushort TurnToward(ushort current, ushort target, byte turnRate, bool courseLocked)
		{
			var allowance = courseLocked ? 0 : turnRate << 8;
			var difference = unchecked((short)(target - current));
			if (difference > allowance)
				return unchecked((ushort)(current + allowance));
			if (difference < -allowance)
				return unchecked((ushort)(current - allowance));

			return target;
		}
	}
}
