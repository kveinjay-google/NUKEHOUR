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

using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.Common
{
	public static class ShroudExts
	{
		internal static bool AnyFootprintCell(this Shroud shroud, IOccupySpace space, bool requireVisible)
		{
			// Only the standard Mobile footprint is known here. Custom occupants can redefine OccupiedCells.
			if (space.GetType() != typeof(Mobile))
			{
				var cells = space.OccupiedCells();
				return requireVisible ? shroud.AnyVisible(cells) : shroud.AnyExplored(cells);
			}

			// Mirror Mobile.OccupiedCells in order, without allocating a temporary array.
			// Moving shared-cell units occupy the destination only.
			var mobile = (Mobile)space;
			var from = mobile.FromCell;
			var to = mobile.ToCell;
			if (from != to && !mobile.Info.LocomotorInfo.SharesCell &&
				(requireVisible ? shroud.IsVisible(from) : shroud.IsExplored(from)))
				return true;

			return requireVisible ? shroud.IsVisible(to) : shroud.IsExplored(to);
		}

		public static bool AnyExplored(this Shroud shroud, (CPos Cell, SubCell SubCell)[] cells)
		{
			// PERF: Avoid LINQ.
			foreach (var cell in cells)
				if (shroud.IsExplored(cell.Cell))
					return true;

			return false;
		}

		public static bool AnyExplored(this Shroud shroud, PPos[] puvs)
		{
			// PERF: Avoid LINQ.
			foreach (var puv in puvs)
				if (shroud.IsExplored(puv))
					return true;

			return false;
		}

		public static bool AnyVisible(this Shroud shroud, (CPos Cell, SubCell SubCell)[] cells)
		{
			// PERF: Avoid LINQ.
			foreach (var cell in cells)
				if (shroud.IsVisible(cell.Cell))
					return true;

			return false;
		}
	}
}
