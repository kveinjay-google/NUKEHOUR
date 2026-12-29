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
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Activities;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Can be bound to a spawner.")]
	public class CarrierChildInfo : BaseSpawnerChildInfo
	{
		[Desc("Move this close to the spawner, before entering it.")]
		public readonly WDist LandingDistance = new(5 * 1024);

		[GrantedConditionReference]
		[Desc("Condition granted while this aircraft is parked on a visible carrier deck.")]
		public readonly string DeckParkedCondition = null;

		[GrantedConditionReference]
		[Desc("Condition granted when the aircraft is within one cell horizontally and two cells vertically of its assigned deck slot.")]
		public readonly string NearDeckCondition = null;

		[Desc("Use a dedicated terrain order to launch from a visible deck and land at the destination.")]
		public readonly bool DeckTransport = false;

		public override object Create(ActorInitializer init) { return new CarrierChild(this); }
	}

	public class CarrierChild : BaseSpawnerChild, INotifyIdle, IIssueOrder, IResolveOrder, INotifyPassengerEntered, INotifyPassengerExited, ITick
	{
		public readonly CarrierChildInfo Info;

		CarrierParent spawnerParent;
		Actor actor;
		bool returnAfterUnload;
		int nearDeckToken = Actor.InvalidConditionToken;

		public CarrierChild(CarrierChildInfo info)
			: base(info)
		{
			Info = info;
		}

		protected override void Created(Actor self)
		{
			base.Created(self);
			actor = self;
		}

		void ITick.Tick(Actor self)
		{
			if (string.IsNullOrEmpty(Info.NearDeckCondition))
				return;

			const int horizontalClearance = 1024;
			const int verticalClearance = 2048;
			var nearDeck = false;
			if (Parent != null && !Parent.IsDead && Parent.IsInWorld &&
				spawnerParent.TryGetDeckPosition(Parent, self, out var deckPosition))
			{
				var delta = self.CenterPosition - deckPosition;
				nearDeck = delta.HorizontalLength <= horizontalClearance && Math.Abs(delta.Z) <= verticalClearance;
			}

			if (nearDeck && nearDeckToken == Actor.InvalidConditionToken)
				nearDeckToken = self.GrantCondition(Info.NearDeckCondition);
			else if (!nearDeck && nearDeckToken != Actor.InvalidConditionToken)
				nearDeckToken = self.RevokeCondition(nearDeckToken);
		}

		public void EnterSpawner(Actor self)
		{
			if (Parent == null || Parent.IsDead || !Parent.IsInWorld || spawnerParent.IsParked(self))
				return;

			// Proceed with enter, if already at it.
			if (self.CurrentActivity is EnterCarrierParent || self.CurrentActivity is RecoverToCarrierDeck)
				return;

			// Cancel whatever else self was doing and return.
			if (spawnerParent.TryGetDeckPosition(Parent, self, out _))
				self.QueueActivity(false, new RecoverToCarrierDeck(self, Parent, spawnerParent, Info.DeckTransport));
			else
				self.QueueActivity(false, new EnterCarrierParent(self, Parent, spawnerParent));
		}

		public override void LinkParent(Actor self, Actor parent, BaseSpawnerParent spawnerParent)
		{
			base.LinkParent(self, parent, spawnerParent);
			this.spawnerParent = spawnerParent as CarrierParent;
		}

		const string DeckTransportOrder = "DeckTransportLand";

		sealed class DeckTransportTargeter : Aircraft.AircraftMoveOrderTargeter, IOrderTargeter
		{
			int IOrderTargeter.OrderPriority => 5;

			readonly Aircraft aircraft;
			readonly CarrierChild carrierChild;

			public DeckTransportTargeter(Aircraft aircraft, CarrierChild carrierChild)
				: base(aircraft)
			{
				this.aircraft = aircraft;
				this.carrierChild = carrierChild;
				OrderID = DeckTransportOrder;
			}

			public override bool CanTarget(Actor self, in Target target, ref TargetModifiers modifiers, ref string cursor)
			{
				var accepted = base.CanTarget(self, target, ref modifiers, ref cursor);
				OrderID = DeckTransportOrder;
				if (accepted && (!CanLandAt(self, aircraft, target) ||
					!carrierChild.spawnerParent.CanLaunchDeckChild(carrierChild.Parent, self)))
					cursor = aircraft.Info.BlockedCursor;

				return accepted;
			}
		}

		IEnumerable<IOrderTargeter> IIssueOrder.Orders
		{
			get
			{
				if (Info.DeckTransport && Parent != null && spawnerParent.IsParked(actor))
					yield return new DeckTransportTargeter(actor.Trait<Aircraft>(), this);
			}
		}

		Order IIssueOrder.IssueOrder(Actor self, IOrderTargeter order, in Target target, bool queued)
		{
			return order.OrderID == DeckTransportOrder ? new Order(DeckTransportOrder, self, target, false) : null;
		}

		void IResolveOrder.ResolveOrder(Actor self, Order order)
		{
			if (!Info.DeckTransport || Parent == null)
				return;

			if (order.OrderString == "Stop" && !spawnerParent.IsParked(self))
			{
				self.World.AddFrameEndTask(_ =>
				{
					if (self.IsInWorld && !self.IsDead && !self.WillDispose)
						EnterSpawner(self);
				});
				return;
			}

			if (order.OrderString != DeckTransportOrder || order.Target.Type != TargetType.Terrain)
				return;

			var aircraft = self.Trait<Aircraft>();
			if (!CanLandAt(self, aircraft, order.Target) || !spawnerParent.TryLaunchDeckChild(Parent, self))
				return;

			self.QueueActivity(false, new TakeOff(self));
			aircraft.ResolveOrder(self, new Order("Land", self, order.Target, true));
		}

		static bool CanLandAt(Actor self, Aircraft aircraft, in Target target)
		{
			var cell = self.World.Map.CellContaining(target.CenterPosition);
			return !aircraft.IsTraitDisabled && !aircraft.IsTraitPaused && self.World.Map.Contains(cell) &&
				(aircraft.Info.MoveIntoShroud || self.Owner.Shroud.IsExplored(cell)) &&
				aircraft.CanLand(cell, blockedByMobile: false);
		}

		void INotifyPassengerEntered.OnPassengerEntered(Actor self, Actor passenger)
		{
			returnAfterUnload = false;
		}

		void INotifyPassengerExited.OnPassengerExited(Actor self, Actor passenger)
		{
			if (Info.DeckTransport && self.Trait<Cargo>().IsEmpty())
				returnAfterUnload = true;
		}

		void INotifyIdle.TickIdle(Actor self)
		{
			if (!Info.DeckTransport || returnAfterUnload)
			{
				returnAfterUnload = false;
				EnterSpawner(self);
			}
		}

		public override void Stop(Actor self)
		{
			base.Stop(self);
			EnterSpawner(self);
		}
	}
}
