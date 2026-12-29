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
using OpenRA.Activities;
using OpenRA.Mods.Common.Pathfinder;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Activities
{
	public static class HarvesterSearchPolicy
	{
		public static IReadOnlyList<int?> SearchRadiusSquared(int localRadius, bool searchEntireMapOnFailure)
		{
			if (localRadius <= 0)
				return new int?[] { null };

			var localRadiusSquared = localRadius * localRadius;
			return searchEntireMapOnFailure
				? new int?[] { localRadiusSquared, null }
				: new int?[] { localRadiusSquared };
		}
	}

	public class FindAndDeliverResources : Activity
	{
		readonly Harvester harv;
		readonly HarvesterInfo harvInfo;
		readonly Mobile mobile;
		readonly ResourceClaimLayer claimLayer;
		readonly DockClientManager dockClient;
		readonly MoveCooldownHelper moveCooldownHelper;
		CPos? orderLocation;
		CPos? lastHarvestedCell;
		bool hasDeliveredLoad;
		bool hasHarvestedCell;
		bool hasWaited;

		public bool LastSearchFailed { get; private set; }

		public FindAndDeliverResources(Actor self, CPos? orderLocation = null)
		{
			harv = self.Trait<Harvester>();
			harvInfo = self.Info.TraitInfo<HarvesterInfo>();
			dockClient = self.Trait<DockClientManager>();

			mobile = self.Trait<Mobile>();
			claimLayer = self.World.WorldActor.Trait<ResourceClaimLayer>();
			moveCooldownHelper = new MoveCooldownHelper(self.World, mobile) { RetryIfDestinationBlocked = true };
			if (orderLocation.HasValue)
				this.orderLocation = orderLocation.Value;
		}

		protected override void OnFirstRun(Actor self)
		{
			// If an explicit "harvest" order is given, direct the harvester to the ordered location instead of
			// the previous harvested cell for the initial search.
			if (orderLocation != null)
			{
				lastHarvestedCell = orderLocation;

				// If two "harvest" orders are issued consecutively, we deliver the load first if needed.
				// We have to make sure the actual "harvest" order is not skipped if a third order is queued,
				// so we keep deliveredLoad false.
				if (harv.IsFull)
					QueueChild(new MoveToDock(self, dockLineColor: dockClient.DockLineColor));
			}
		}

		public override bool Tick(Actor self)
		{
			if (IsCanceling || harv.IsTraitDisabled)
				return true;

			if (NextActivity != null)
			{
				// Interrupt automated harvesting after clearing the first cell.
				if (!harvInfo.QueueFullLoad && (hasHarvestedCell || LastSearchFailed))
					return true;

				// Interrupt automated harvesting after first complete harvest cycle.
				if (hasDeliveredLoad || harv.IsFull)
					return true;
			}

			// Are we full or have nothing more to gather? Deliver resources.
			if (harv.IsFull || (!harv.IsEmpty && LastSearchFailed))
			{
				// If we are reserved it means docking was already initiated and we should wait.
				if (harv.DockClientManager.ReservedHost != null)
					return false;

				QueueChild(new MoveToDock(self, dockLineColor: dockClient.DockLineColor));
				hasDeliveredLoad = true;

				// A delivery can relocate the actor (e.g. a Chrono Miner). Search for the next
				// field only after unloading, using the actor's new position.
				return false;
			}

			// After a failed search, wait and sit still for a bit before searching again.
			if (LastSearchFailed && !hasWaited)
			{
				QueueChild(new Wait(harv.Info.WaitDuration));
				hasWaited = true;
				return false;
			}

			hasWaited = false;

			// Scan the current field first, then use the configured complete-map fallback when needed.
			// If no reachable resource exists, wait before trying again.
			var closestHarvestableCell = ClosestHarvestablePos(self);
			if (!closestHarvestableCell.HasValue)
			{
				if (lastHarvestedCell != null)
				{
					lastHarvestedCell = null; // Forces search from backup position.

					// A complete-map fallback already searched from the harvester position,
					// so repeating the backup search would only duplicate an expensive path scan.
					if (!harvInfo.SearchEntireMapOnFailure && harvInfo.SearchFromHarvesterRadius > 0)
						closestHarvestableCell = ClosestHarvestablePos(self);

					LastSearchFailed = !closestHarvestableCell.HasValue;
				}
				else
					LastSearchFailed = true;
			}
			else
				LastSearchFailed = false;

			var result = moveCooldownHelper.Tick(false);
			if (result != null)
				return result.Value;

			// If no harvestable position could be found and we are at the refinery, get out of the way
			// of the refinery entrance.
			if (LastSearchFailed)
			{
				var lastproc = harv.DockClientManager?.LastReservedHost;
				if (lastproc != null)
				{
					var deliveryLoc = self.World.Map.CellContaining(lastproc.DockPosition);
					if (self.Location == deliveryLoc && harv.IsEmpty)
					{
						var unblockCell = deliveryLoc + harv.Info.UnblockCell;
						var moveTo = mobile.NearestMoveableCell(unblockCell, 1, 5);
						moveCooldownHelper.NotifyMoveQueued();
						QueueChild(mobile.MoveTo(moveTo, 1));
					}
				}

				return false;
			}

			// If we get here, our search for resources was successful. Commence harvesting.
			moveCooldownHelper.NotifyMoveQueued();
			QueueChild(new HarvestResource(self, closestHarvestableCell.Value));
			lastHarvestedCell = closestHarvestableCell.Value;
			// The explicit order directs the first harvest. Subsequent searches retain
			// this field as their preference, but must check reachability from the actor.
			orderLocation = null;
			hasHarvestedCell = true;
			return false;
		}

		/// <summary>
		/// Finds the closest harvestable pos between the current position of the harvester
		/// and the last order location.
		/// </summary>
		CPos? ClosestHarvestablePos(Actor self)
		{
			// Harvesters should respect an explicit harvest order instead of harvesting the current cell.
			if (orderLocation == null)
			{
				if (harv.CanHarvestCell(self.Location) && claimLayer.CanClaimCell(self, self.Location))
					return self.Location;
			}
			else
			{
				if (harv.CanHarvestCell(orderLocation.Value) && claimLayer.CanClaimCell(self, orderLocation.Value))
					return orderLocation;

				orderLocation = null;
			}

			// Determine where to search from and how far to search:
			// Prioritise search by these locations in this order: lastHarvestedCell -> lastLinkedDock -> self.
			CPos searchFromLoc;
			int searchRadius;
			var dockPos = harv.DockClientManager?.LastReservedHost?.DockPosition;

			if (lastHarvestedCell.HasValue)
			{
				searchRadius = harvInfo.SearchFromHarvesterRadius;
				searchFromLoc = lastHarvestedCell.Value;
			}
			else
			{
				searchRadius = harvInfo.SearchFromProcRadius;
				if (dockPos != null)
					searchFromLoc = self.World.Map.CellContaining(dockPos.Value);
				else
					searchFromLoc = self.Location;
			}

			var map = self.World.Map;
			var harvPos = self.CenterPosition;

			// Search the current field first to keep routine harvest cycles cheap. If that field is
			// exhausted, optionally fall back to a complete-map search from the harvester itself.
			// The predicate pathfinder returns the closest reachable matching cell by path cost.
			foreach (var searchRadiusSquared in HarvesterSearchPolicy.SearchRadiusSquared(
				searchRadius,
				harvInfo.SearchEntireMapOnFailure))
			{
				// The previous field defines the search radius, never a path origin. It may
				// now be across impassable terrain after teleportation or transport.
				var searchSources = new[] { self.Location };

				var path = mobile.PathFinder.FindPathToTargetCellByPredicate(
					self,
					searchSources,
					loc =>
						harv.CanHarvestCell(loc) &&
						claimLayer.CanClaimCell(self, loc),
					BlockedByActor.Stationary,
					loc =>
					{
						if (searchRadiusSquared.HasValue &&
							(loc - searchFromLoc).LengthSquared > searchRadiusSquared.Value)
							return PathGraph.PathCostForInvalidPath;

						// Add a cost modifier to harvestable cells to prefer resources that are closer to the refinery.
						// This reduces the tendency for harvesters to move in straight lines.
						if (dockPos.HasValue && harvInfo.ResourceRefineryDirectionPenalty > 0 && harv.CanHarvestCell(loc))
						{
							var pos = map.CenterOfCell(loc);

							// Calculate harv-cell-refinery angle (cosine rule)
							var b = pos - dockPos.Value;

							if (b != WVec.Zero)
							{
								var c = pos - harvPos;
								if (c != WVec.Zero)
								{
									var a = harvPos - dockPos.Value;
									var cosA = (int)(512 * (b.LengthSquared + c.LengthSquared - a.LengthSquared) / b.Length / c.Length);

									// Cost modifier varies between 0 and ResourceRefineryDirectionPenalty
									return Math.Abs(harvInfo.ResourceRefineryDirectionPenalty / 2) +
										harvInfo.ResourceRefineryDirectionPenalty * cosA / 2048;
								}
							}
						}

						return 0;
					});

				if (path.Count > 0)
					return path[0];
			}

			return null;
		}

		public override IEnumerable<Target> GetTargets(Actor self)
		{
			yield return Target.FromCell(self.World, self.Location);
		}

		public override IEnumerable<TargetLineNode> TargetLineNodes(Actor self)
		{
			if (ChildActivity != null)
				foreach (var n in ChildActivity.TargetLineNodes(self))
					yield return n;

			if (orderLocation != null)
				yield return new TargetLineNode(Target.FromCell(self.World, orderLocation.Value), harvInfo.HarvestLineColor);
			else
			{
				var manager = harv.DockClientManager;
				if (manager?.ReservedHostActor != null)
					yield return new TargetLineNode(Target.FromActor(manager.ReservedHostActor), manager.DockLineColor);
			}
		}
	}
}
