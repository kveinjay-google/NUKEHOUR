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


using System.Linq;
using OpenRA.GameRules;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Warheads
{
	[Desc("Permanently explores terrain under the firing aircraft without dealing damage.")]
	public sealed class SpyPlaneSnapshotWarhead : Warhead
	{
		[Desc("Radius of terrain explored around the camera position.")]
		public readonly WDist RevealRadius = WDist.FromCells(6);

		public override void DoImpact(in Target target, WarheadArgs args)
		{
			var plane = args.SourceActor;
			if (!plane.IsInWorld || plane.IsDead || args.Source is not WPos camera)
				return;

			var world = plane.World;
			var map = world.Map;
			var ground = camera - new WVec(WDist.Zero, WDist.Zero, map.DistanceAboveTerrain(camera));
			var cells = Shroud.ProjectedCellsInRange(map, ground, WDist.Zero, RevealRadius).ToArray();
			foreach (var player in world.Players)
				if (plane.Owner.RelationshipWith(player) == PlayerRelationship.Ally)
					player.Shroud.ExploreProjectedCells(cells);
		}
	}
}
