using System;
using OpenRA.Support;

namespace OpenRA.Mods.RA2.Missions
{
	internal static class RetailChemicalMissileCluster
	{
		const int ImpactCount = 8;
		const int UnitsPerRetailSubcell = 4;

		public static void Detonate(WPos center, MersenneTwister random, Func<WPos, bool> impact)
		{
			var position = center;
			for (var i = 0; i < ImpactCount; i++)
			{
				if (!impact(position))
					break;

				// The original draws the next offset even after the final impact.
				var radius = random.Next(256, 513);
				var direction = WAngle.FromFacing(random.Next() & 255);
				var x = radius * direction.Cos() / 1024;
				var y = -radius * direction.Sin() / 1024;
				position = center + new WVec(x * UnitsPerRetailSubcell, y * UnitsPerRetailSubcell, 0);
			}
		}
	}
}
