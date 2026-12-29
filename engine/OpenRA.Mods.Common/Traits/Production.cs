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
using OpenRA.Mods.Common.Pathfinder;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[Desc("This unit has access to build queues.")]
	public class ProductionInfo : PausableConditionalTraitInfo
	{
		[FieldLoader.Require]
		[Desc("e.g. Infantry, Vehicles, Aircraft, Buildings")]
		public readonly string[] Produces = Array.Empty<string>();

		[Desc("When owner is changed, should the Faction be updated to the new owner's faction?")]
		public readonly bool UpdateFactionOnOwnerChange = false;

		public override object Create(ActorInitializer init) { return new Production(init, this); }
	}

	public class Production : PausableConditionalTrait<ProductionInfo>, INotifyOwnerChanged
	{
		RallyPoint rp;
		readonly HashSet<CPos> pendingExits = new HashSet<CPos>();

		public string Faction { get; private set; }

		public Production(ActorInitializer init, ProductionInfo info)
			: base(info)
		{
			Faction = init.GetValue<FactionInit, string>(init.Self.Owner.Faction.InternalName);
		}

		protected override void Created(Actor self)
		{
			rp = self.TraitOrDefault<RallyPoint>();
			base.Created(self);
		}

		public virtual void DoProduction(Actor self, ActorInfo producee, ExitInfo exitinfo, string productionType, TypeDictionary inits)
		{
			var exit = CPos.Zero;
			var exitLocations = new List<CPos>();

			// Clone the initializer dictionary for the new actor
			var td = new TypeDictionary();
			foreach (var init in inits)
				td.Add(init);

			if (exitinfo != null && self.OccupiesSpace != null && producee.HasTraitInfo<IOccupySpaceInfo>())
			{
				exit = self.Location + exitinfo.ExitCell;
				var spawn = self.CenterPosition + exitinfo.SpawnOffset;
				var to = self.World.Map.CenterOfCell(exit);

				WAngle initialFacing;
				if (!exitinfo.Facing.HasValue)
				{
					var delta = to - spawn;
					if (delta.HorizontalLengthSquared == 0)
					{
						var fi = producee.TraitInfoOrDefault<IFacingInfo>();
						initialFacing = fi != null ? fi.GetInitialFacing() : WAngle.Zero;
					}
					else
						initialFacing = delta.Yaw;
				}
				else
					initialFacing = exitinfo.Facing.Value;

				exitLocations = rp != null && rp.Path.Count > 0 ? rp.Path : new List<CPos> { exit };

				td.Add(new LocationInit(exit));
				td.Add(new CenterPositionInit(spawn));
				td.Add(new FacingInit(initialFacing));
				if (exitinfo != null)
				{
					td.Add(new CreationActivityDelayInit(exitinfo.ExitDelay));
					var mobile = producee.TraitInfoOrDefault<MobileInfo>();
					if (mobile != null && exitinfo.EgressDirection != CVec.Zero)
					{
						var clearance = FindEgressCell(self, mobile, exit, exitinfo.EgressDirection);
						if (clearance.HasValue)
						{
							td.Add(new ProductionEgressInit(clearance.Value));
							if (exitLocations.Count == 1 && exitLocations[0] == exit)
								exitLocations = new List<CPos>();
						}
					}
					td.Add(new RallyPointInit(exitLocations.ToArray()));
				}
			}

			if (exitinfo != null)
				pendingExits.Add(exit);

			self.World.AddFrameEndTask(w =>
			{
				pendingExits.Remove(exit);
				var newUnit = self.World.CreateActor(producee.Name, td);
				if (!self.IsDead)
					foreach (var t in self.TraitsImplementing<INotifyProduction>())
						t.UnitProduced(self, newUnit, exit);

				var notifyOthers = self.World.ActorsWithTrait<INotifyOtherProduction>();
				foreach (var notify in notifyOthers)
					notify.Trait.UnitProducedByOther(notify.Actor, self, newUnit, productionType, td);
			});
		}

		static CPos? FindEgressCell(Actor producer, MobileInfo mobile, CPos exit, CVec preferred)
		{
			var world = producer.World;
			var footprint = producer.Info.TraitInfoOrDefault<BuildingInfo>();
			var locomotor = world.WorldActor.TraitsImplementing<Locomotor>().Single(l => l.Info.Name == mobile.Locomotor);
			var directions = CVec.Directions.Where(direction => direction.LengthSquared == 1)
				.OrderBy(direction => (direction - preferred).LengthSquared).ToArray();

			// Search the passable factory apron before choosing open ground outside it.
			// Cardinal steps cannot cut diagonally through neighboring building corners.
			foreach (var check in new[] { BlockedByActor.All, BlockedByActor.Immovable })
			{
				var visited = new HashSet<CPos> { exit };
				var pending = new Queue<CPos>();
				pending.Enqueue(exit);
				while (pending.Count > 0)
				{
					var current = pending.Dequeue();
					foreach (var direction in directions)
					{
						var cell = current + direction;
						if (!visited.Add(cell) || locomotor.MovementCostToEnterCell(producer, current, cell, check, null) == PathGraph.MovementCostForUnreachableCell)
							continue;

						if (footprint?.Footprint.ContainsKey(cell - producer.Location) != true)
						{
							if (mobile.CanStayInCell(world, cell))
								return cell;
						}
						else
							pending.Enqueue(cell);
					}
				}
			}

			return null;
		}

		protected virtual Exit SelectExit(Actor self, ActorInfo producee, string productionType, Func<Exit, bool> p)
		{
			if (rp == null || rp.Path.Count == 0)
				return self.RandomExitOrDefault(self.World, productionType, p);

			return self.NearestExitOrDefault(self.World.Map.CenterOfCell(rp.Path[0]), productionType, p);
		}

		protected Exit SelectExit(Actor self, ActorInfo producee, string productionType)
		{
			return SelectExit(self, producee, productionType, e => CanUseExit(self, producee, e));
		}

		public virtual bool Produce(Actor self, ActorInfo producee, string productionType, TypeDictionary inits, int refundableValue)
		{
			if (IsTraitDisabled || IsTraitPaused || Reservable.IsReserved(self))
				return false;

			// Pick a spawn/exit point pair
			var exit = SelectExit(self, producee, productionType);
			if (exit != null || self.OccupiesSpace == null || !producee.HasTraitInfo<IOccupySpaceInfo>())
			{
				DoProduction(self, producee, exit?.Info, productionType, inits);
				return true;
			}

			return false;
		}

		bool CanUseExit(Actor self, ActorInfo producee, Exit exit)
		{
			if (producee.HasTraitInfo<AircraftInfo>() && !Reservable.IsSlotAvailableFor(self, null, exit))
				return false;

			var s = exit.Info;
			var mobileInfo = producee.TraitInfoOrDefault<MobileInfo>();

			self.NotifyBlocker(self.Location + s.ExitCell);

			if (mobileInfo == null)
				return true;

			var exitCell = self.Location + s.ExitCell;
			return !pendingExits.Contains(exitCell) && mobileInfo.CanEnterCell(self.World, self, exitCell, ignoreActor: self) &&
				(s.EgressDirection == CVec.Zero || FindEgressCell(self, mobileInfo, exitCell, s.EgressDirection).HasValue);
		}

		void INotifyOwnerChanged.OnOwnerChanged(Actor self, Player oldOwner, Player newOwner)
		{
			if (Info.UpdateFactionOnOwnerChange)
				Faction = self.Owner.Faction.InternalName;
		}
	}

	public sealed class ProductionEgressInit : ValueActorInit<CPos>, ISingleInstanceInit
	{
		public ProductionEgressInit(CPos value)
			: base(value) { }
	}

	public class RallyPointInit : ValueActorInit<CPos[]>, ISingleInstanceInit
	{
		public RallyPointInit(CPos[] value)
			: base(value) { }
	}
}
