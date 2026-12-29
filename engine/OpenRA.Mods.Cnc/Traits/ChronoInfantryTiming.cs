// Copyright (c) The OpenRA Developers and Contributors
// This file is part of OpenRA, which is free software. It is made
// available under the terms of the GNU General Public License
// as published by the Free Software Foundation, either version 3 of
// the License, or (at your option) any later version.

using System;

namespace OpenRA.Mods.Cnc.Traits
{
	public static class ChronoInfantryTiming
	{
		// Retail uses 256 leptons/cell; OpenRA uses 1024 world units/cell.
		public static int ChargeTicks(int worldDistance, int distanceFactor = 48, int minimumDelay = 16)
			=> (int)Math.Max(Math.Max(0, minimumDelay), Math.Max(0, (long)worldDistance) / (4L * Math.Max(1, distanceFactor)));
	}
}
