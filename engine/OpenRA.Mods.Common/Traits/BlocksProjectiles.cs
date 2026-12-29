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

using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[Desc("This actor blocks bullets and missiles with 'Blockable' property.")]
	public class BlocksProjectilesInfo : ConditionalTraitInfo, IBlocksProjectilesInfo
	{
		public readonly WDist Height = WDist.FromCells(1);

		[Desc("Determines what projectiles to block based on their allegiance to the wall owner.")]
		public readonly PlayerRelationship ValidRelationships = PlayerRelationship.Ally | PlayerRelationship.Neutral | PlayerRelationship.Enemy;

		public override object Create(ActorInitializer init) { return new BlocksProjectiles(this); }
	}

	public class BlocksProjectiles : ConditionalTrait<BlocksProjectilesInfo>, IBlocksProjectiles
	{
		public BlocksProjectiles(BlocksProjectilesInfo info)
			: base(info) { }

		WDist IBlocksProjectiles.BlockingHeight => Info.Height;

		PlayerRelationship IBlocksProjectiles.ValidRelationships { get { return Info.ValidRelationships; } }

		public static bool AnyBlockingActorAt(World world, WPos pos)
		{
			var dat = world.Map.DistanceAboveTerrain(pos);

			return world.ActorMap.GetActorsAt(world.Map.CellContaining(pos))
				.Any(a => a.TraitsImplementing<IBlocksProjectiles>()
					.Where(t => t.BlockingHeight > dat)
					.Any(Exts.IsTraitEnabled));
		}

		// The broad phase tests geometry and can return ordinary infantry. Avoid
		// building a sequence for actors with no blocking trait. Do not read gate
		// height or allegiance until the original checks below.
		static readonly Func<IBlocksProjectiles, Actor, int, bool> HasBlocker = (trait, actor, state) => true;

		public static bool AnyBlockingActorsBetween(World world, Player owner, WPos start, WPos end, WDist width, out WPos hit)
		{
			// The stock map only indexes actors from this world. Recheck registration
			// on every shot so changes within one tick are visible immediately.
			if (world.ActorMap?.GetType() == typeof(ActorMap) && !world.HasActorsWithTrait<IBlocksProjectiles>())
			{
				hit = WPos.Zero;
				return false;
			}

			var actors = world.FindBlockingActorsOnLine(start, end, width);
			var length = (end - start).Length;
			List<IBlocksProjectiles> blockers = null;

			foreach (var a in actors)
			{
				if (!a.AnyTrait(0, HasBlocker))
					continue;

				// Finish filtering before sampling the projection and live heights.
				// Keep the scratch list local to this ray in case a query is nested.
				blockers ??= new List<IBlocksProjectiles>();
				blockers.Clear();
				foreach (var blocker in a.TraitsImplementing<IBlocksProjectiles>())
					if (blocker.IsTraitEnabled() && blocker.ValidRelationships.HasRelationship(a.Owner.RelationshipWith(owner)))
						blockers.Add(blocker);

				if (blockers.Count == 0)
					continue;

				var hitPos = start.MinimumPointLineProjection(end, a.CenterPosition);
				var dat = world.Map.DistanceAboveTerrain(hitPos);
				if ((hitPos - start).Length < length)
					foreach (var blocker in blockers)
						if (blocker.BlockingHeight > dat)
						{
							hit = hitPos;
							return true;
						}
			}

			hit = WPos.Zero;
			return false;
		}
	}
}
