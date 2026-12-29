#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System.Collections.Generic;
using System.Linq;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Activities
{
	public class MoveWithinRange : MoveAdjacentTo
	{
		readonly WDist maxRange;
		readonly WDist minRange;
		readonly Map map;
		readonly int maxCells;
		readonly int minCells;

		public MoveWithinRange(Actor self, in Target target, WDist minRange, WDist maxRange,
			WPos? initialTargetPosition = null, Color? targetLineColor = null)
			: base(self, target, initialTargetPosition, targetLineColor)
		{
			this.minRange = minRange;
			this.maxRange = maxRange;
			map = self.World.Map;
			maxCells = (maxRange.Length + 1023) / 1024;
			minCells = minRange.Length / 1024;
		}

		protected override bool ShouldStop(Actor self)
		{
			// We are now in range. Don't move any further!
			// HACK: This works around the pathfinder not returning the shortest path
			return AtCorrectRange(self.CenterPosition) && Mobile.CanInteractWithGroundLayer(self) && Mobile.CanStayInCell(self.Location);
		}

		protected override bool ShouldRepath(Actor self, CPos targetLocation)
		{
			return lastVisibleTargetLocation != targetLocation && (!AtCorrectRange(self.CenterPosition)
				|| !Mobile.CanInteractWithGroundLayer(self) || !Mobile.CanStayInCell(self.Location));
		}

		protected override (bool AlreadyAtDestination, List<CPos> Path) CalculatePathToTarget(Actor self, BlockedByActor check)
		{
			if (lastVisibleTargetLocation == self.Location)
				return (true, PathFinder.NoPath);

			// PERF: Assume that candidate cells don't change within a tick to avoid repeated queries
			// when Move enumerates different BlockedByActor values.
			if (searchCellsTick != self.World.WorldTick)
			{
				SearchCells.Clear();
				searchCellsTick = self.World.WorldTick;
				// Snapshot positions only for this synchronous scan. Moving or hidden
				// targets must be evaluated again on the next path calculation.
				var positions = Target.Positions;
				var points = positions as WPos[] ?? positions.ToArray();
				foreach (var cell in map.FindTilesInAnnulus(lastVisibleTargetLocation, minCells, maxCells))
					if (Mobile.CanStayInCell(cell) && Mobile.CanEnterCell(cell) &&
						InsideAttackAnnulus(map.CenterOfSubCell(cell, Mobile.FromSubCell), points, minRange, maxRange))
						SearchCells.Add(cell);
			}

			if (SearchCells.Count == 0)
				return (false, PathFinder.NoPath);

			return (false, Mobile.PathFinder.FindPathToTargetCells(self, self.Location, SearchCells, check));
		}

		static bool InsideAttackAnnulus(WPos origin, WPos[] points, WDist minimum, WDist maximum)
		{
			var withinMaximum = false;
			foreach (var point in points)
			{
				var distance = (point - origin).HorizontalLengthSquared;
				if (distance <= minimum.LengthSquared)
					return false;

				if (distance <= maximum.LengthSquared)
					withinMaximum = true;
			}

			return withinMaximum;
		}

		bool AtCorrectRange(WPos origin)
		{
			return Target.IsInRange(origin, maxRange) && !Target.IsInRange(origin, minRange);
		}
	}
}
