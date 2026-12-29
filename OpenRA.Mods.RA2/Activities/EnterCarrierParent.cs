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
using System.Linq;
using OpenRA.Activities;
using OpenRA.Mods.Common;

using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Activities
{
	sealed class EnterCarrierParent : Enter
	{
		readonly Actor parent;
		readonly CarrierParent spawnerParent;

		public EnterCarrierParent(Actor self, Actor parent, CarrierParent spawnerParent)
			: base(self, Target.FromActor(parent))
		{
			this.parent = parent;
			this.spawnerParent = spawnerParent;
		}

		protected override void OnEnterComplete(Actor self, Actor targetActor)
		{
			CompleteRecovery(self, parent, spawnerParent);
		}

		internal static void CompleteRecovery(Actor self, Actor parent, CarrierParent spawnerParent)
		{
			self.World.AddFrameEndTask(w =>
			{
				if (self.IsDead || !self.IsInWorld || parent.IsDead || !parent.IsInWorld)
					return;

				if (!spawnerParent.PickupChild(parent, self))
					w.Remove(self);

				// Delayed launching is handled at spawner.
				var ammoPools = self.TraitsImplementing<AmmoPool>().ToArray();
				if (ammoPools != null)
					foreach (var pool in ammoPools)
						pool.GiveAmmo(self, pool.Info.Ammo);
			});
		}
	}

	sealed class RecoverToCarrierDeck : Activity
	{
		static readonly WDist ApproachRange = new(2304);
		static readonly WVec DeckApproachOffset = new(0, 0, 512);
		readonly Actor carrier;
		readonly CarrierParent spawner;
		readonly Aircraft aircraft;
		readonly bool verticalApproach;
		bool descending;

		public RecoverToCarrierDeck(Actor self, Actor carrier, CarrierParent spawner, bool verticalApproach)
		{
			this.carrier = carrier;
			this.spawner = spawner;
			this.verticalApproach = verticalApproach;
			aircraft = self.Trait<Aircraft>();
		}

		protected override void OnFirstRun(Actor self)
		{
			if (verticalApproach)
				QueueChild(new TakeOff(self));
		}

		public override bool Tick(Actor self)
		{
			if (IsCanceling || carrier.IsDead || !carrier.IsInWorld ||
				!spawner.TryGetDeckPosition(carrier, self, out var deckPosition))
				return true;

			var delta = deckPosition - aircraft.CenterPosition;
			var distance = delta.HorizontalLength;
			if (distance > ApproachRange.Length)
			{
				descending = false;
				QueueChild(new Fly(self, Target.FromActor(carrier), WDist.Zero, new WDist(1024), carrier.CenterPosition));
				return false;
			}

			var speed = aircraft.MovementSpeed;
			var approachPosition = deckPosition;
			if (verticalApproach && !descending)
				approachPosition += DeckApproachOffset;

			delta = approachPosition - aircraft.CenterPosition;
			var facing = distance > speed ? delta.Yaw : carrier.Trait<IFacing>().Facing;
			aircraft.Facing = Util.TickFacing(aircraft.Facing, facing, aircraft.GetTurnSpeed(false));
			var horizontal = distance > speed ? new WVec(delta.X, delta.Y, 0) * speed / distance : new WVec(delta.X, delta.Y, 0);
			var verticalLimit = aircraft.Info.AltitudeVelocity.Length;
			var vertical = Math.Clamp(delta.Z, -verticalLimit, verticalLimit);
			aircraft.SetCenterPosition(self, aircraft.CenterPosition + horizontal + new WVec(0, 0, vertical));

			if (aircraft.CenterPosition != approachPosition || aircraft.Facing != facing || distance > speed)
				return false;

			if (verticalApproach && !descending)
			{
				descending = true;
				return false;
			}

			EnterCarrierParent.CompleteRecovery(self, carrier, spawner);
			return true;
		}
	}

}
