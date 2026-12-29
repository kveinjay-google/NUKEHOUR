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
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("This actor can spawn actors.")]
	public class CarrierParentInfo : BaseSpawnerParentInfo
	{
		[Desc("Spawn rearm delay, in ticks")]
		public readonly int RearmTicks = 150;

		[GrantedConditionReference]
		[Desc("The condition to grant to self right after launching a spawned unit.")]
		public readonly string LaunchingCondition = null;

		[Desc("After this many ticks, we remove the condition.")]
		public readonly int LaunchingTicks = 15;

		[Desc("Instantly repair children when they return?")]
		public readonly bool InstantRepair = true;

		[Desc("Recall launched children when the parent becomes idle.")]
		public readonly bool RecallOnIdle = true;

		[GrantedConditionReference]
		[Desc("The condition to grant to self while spawned units are loaded.",
			"Condition can stack with multiple spawns.")]
		public readonly string LoadedCondition = null;

		[Desc("Optional ship-local parking positions in child entry order.")]
		public readonly WVec[] DeckSlots = Array.Empty<WVec>();

		public override void RulesetLoaded(Ruleset rules, ActorInfo ai)
		{
			base.RulesetLoaded(rules, ai);
			if (DeckSlots.Length != 0 && DeckSlots.Length != Actors.Length)
				throw new YamlException($"{ai.Name}: CarrierParent requires one DeckSlots position per spawned aircraft.");
		}

		public override object Create(ActorInitializer init) { return new CarrierParent(init, this); }
	}

	public class CarrierParent : BaseSpawnerParent, ITick, INotifyAttack, INotifyBecomingIdle
	{
		sealed class CarrierChildEntry : BaseSpawnerChildEntry
		{
			public int RearmTicks = 0;
			public bool IsLaunched = false;
			public new CarrierChild SpawnerChild;
			public int DeckConditionToken = Actor.InvalidConditionToken;
		}

		readonly Dictionary<string, Stack<int>> spawnContainTokens = new();
		readonly CarrierParentInfo info;
		readonly Stack<int> loadedTokens = new();

		CarrierChildEntry[] childEntries;

		int respawnTicks = 0;

		int launchCondition = Actor.InvalidConditionToken;
		int launchConditionTicks;

		public CarrierParent(ActorInitializer init, CarrierParentInfo info)
			: base(init, info)
		{
			this.info = info;
		}

		protected override void Created(Actor self)
		{
			base.Created(self);

			var burst = Info.InitialActorCount == -1 ? Info.Actors.Length : Info.InitialActorCount;
			for (var i = 0; i < burst; i++)
				Replenish(self, ChildEntries);
		}

		public override BaseSpawnerChildEntry[] CreateChildEntries(BaseSpawnerParentInfo info)
		{
			childEntries = new CarrierChildEntry[info.Actors.Length];

			for (var i = 0; i < childEntries.Length; i++)
				childEntries[i] = new CarrierChildEntry();

			return childEntries;
		}

		public override void InitializeChildEntry(Actor child, BaseSpawnerChildEntry entry)
		{
			var carrierChildEntry = entry as CarrierChildEntry;
			base.InitializeChildEntry(child, carrierChildEntry);

			carrierChildEntry.DeckConditionToken = Actor.InvalidConditionToken;
			carrierChildEntry.RearmTicks = 0;
			carrierChildEntry.IsLaunched = false;
			carrierChildEntry.SpawnerChild = child.Trait<CarrierChild>();
		}

		internal bool IsParked(Actor child)
		{
			return info.DeckSlots.Length != 0 && childEntries.Any(entry => entry.Actor == child && !entry.IsLaunched);
		}

		public int GetChildrenInsideCount()
		{
			return childEntries.Count(x => x.IsValid && !x.IsLaunched);
		}

		void INotifyAttack.PreparingAttack(Actor self, in Target target, Armament a, Barrel barrel) { }

		void INotifyAttack.Attacking(Actor self, in Target target, Armament a, Barrel barrel)
		{
			if (IsTraitDisabled)
				return;

			if (!Info.ArmamentNames.Contains(a.Info.Name))
				return;

			// Issue retarget order for already launched ones
			foreach (var child in childEntries)
				if (child.IsLaunched && child.IsValid)
					child.SpawnerChild.Attack(child.Actor, target);

			var carrierChildEntry = GetLaunchable();
			if (carrierChildEntry == null)
				return;

			ReleaseChild(self, carrierChildEntry);
			var launchedChild = carrierChildEntry.Actor;
			var launchedController = carrierChildEntry.SpawnerChild;
			var localTarget = target;
			self.World.AddFrameEndTask(w =>
			{
				if (!ReferenceEquals(carrierChildEntry.Actor, launchedChild) ||
					launchedChild.IsDead || launchedChild.WillDispose || !launchedChild.IsInWorld)
					return;

				// The actor might had been trying to do something before entering the carrier.
				// Cancel whatever it was trying to do.
				launchedController.Stop(launchedChild);

				launchedController.Attack(launchedChild, localTarget);
			});
		}

		public bool CanLaunchDeckChild(Actor self, Actor child) => GetLaunchableDeckChild(self, child) != null;

		public bool TryLaunchDeckChild(Actor self, Actor child)
		{
			var entry = GetLaunchableDeckChild(self, child);
			if (entry == null)
				return false;

			ReleaseChild(self, entry);
			return true;
		}

		CarrierChildEntry GetLaunchableDeckChild(Actor self, Actor child)
		{
			if (IsTraitDisabled || !self.IsInWorld || self.IsDead || self.WillDispose || info.DeckSlots.Length == 0 ||
				child == null || !child.IsInWorld || child.IsDead || child.WillDispose)
				return null;

			foreach (var entry in childEntries)
				if (entry.Actor == child && !entry.IsLaunched && entry.RearmTicks <= 0)
					return entry;

			return null;
		}

		void ReleaseChild(Actor self, CarrierChildEntry carrierChildEntry)
		{
			carrierChildEntry.IsLaunched = true;

			if (info.LaunchingCondition != null)
			{
				if (launchCondition == Actor.InvalidConditionToken)
					launchCondition = self.GrantCondition(info.LaunchingCondition);

				launchConditionTicks = info.LaunchingTicks;
			}

			var launchedChild = carrierChildEntry.Actor;
			if (info.DeckSlots.Length == 0)
				SpawnIntoWorld(self, launchedChild, self.CenterPosition);
			else if (carrierChildEntry.DeckConditionToken != Actor.InvalidConditionToken)
				carrierChildEntry.DeckConditionToken = launchedChild.RevokeCondition(carrierChildEntry.DeckConditionToken);

			if (spawnContainTokens.TryGetValue(launchedChild.Info.Name, out var spawnContainToken) && spawnContainToken.Count != 0)
				self.RevokeCondition(spawnContainToken.Pop());

			if (loadedTokens.Count != 0)
				self.RevokeCondition(loadedTokens.Pop());
		}

		void INotifyBecomingIdle.OnBecomingIdle(Actor self)
		{
			if (info.RecallOnIdle)
				Recall();
		}

		void Recall()
		{
			foreach (var carrierChildEntry in childEntries)
				if (carrierChildEntry.IsLaunched && carrierChildEntry.IsValid)
					carrierChildEntry.SpawnerChild.EnterSpawner(carrierChildEntry.Actor);
		}

		public override void OnChildKilled(Actor self, Actor child)
		{
			// Set clock so that regeneration happens.
			if (respawnTicks <= 0)
				respawnTicks = Info.RespawnTicks;
		}

		CarrierChildEntry GetLaunchable()
		{
			foreach (var carrierChildEntry in childEntries)
				if (carrierChildEntry.RearmTicks <= 0 && !carrierChildEntry.IsLaunched && carrierChildEntry.IsValid &&
					(info.DeckSlots.Length == 0 || carrierChildEntry.Actor.IsInWorld))
					return carrierChildEntry;

			return null;
		}

		public bool PickupChild(Actor self, Actor child)
		{
			if (info.InstantRepair)
			{
				var health = child.Trait<Health>();
				child.InflictDamage(child, new Damage(-health.MaxHP));
			}

			CarrierChildEntry childEntry = null;
			foreach (var carrierChildEntry in childEntries)
			{
				if (carrierChildEntry.Actor == child)
				{
					childEntry = carrierChildEntry;
					break;
				}
			}

			if (childEntry == null)
				throw new InvalidOperationException("An actor that isn't my child entered me?");

			childEntry.IsLaunched = false;

			childEntry.RearmTicks = Util.ApplyPercentageModifiers(info.RearmTicks, reloadModifiers.Select(rm => rm.GetReloadModifier()));

			if (!string.IsNullOrEmpty(info.LoadedCondition))
				loadedTokens.Push(self.GrantCondition(info.LoadedCondition));

			if (info.DeckSlots.Length == 0)
				return false;

			ParkChild(self, childEntry, Array.IndexOf(childEntries, childEntry));
			return true;
		}

		WPos DeckPosition(Actor carrier, int index, WAngle facing)
		{
			return carrier.CenterPosition + info.DeckSlots[index].Rotate(WRot.FromYaw(facing));
		}

		internal bool TryGetDeckPosition(Actor carrier, Actor child, out WPos position)
		{
			position = default;
			if (info.DeckSlots.Length == 0)
				return false;

			for (var i = 0; i < childEntries.Length; i++)
			{
				if (childEntries[i].Actor != child)
					continue;

				position = DeckPosition(carrier, i, carrier.Trait<IFacing>().Facing);
				return true;
			}

			return false;
		}

		void ParkChild(Actor self, CarrierChildEntry entry, int index)
		{
			var child = entry.Actor;
			var aircraft = child.Trait<Aircraft>();
			var facing = self.Trait<IFacing>().Facing;
			var position = DeckPosition(self, index, facing);

			aircraft.Facing = facing;
			aircraft.Pitch = WAngle.Zero;
			aircraft.Roll = WAngle.Zero;
			if (aircraft.CenterPosition != position)
				aircraft.SetCenterPosition(child, position);

			var condition = entry.SpawnerChild.Info.DeckParkedCondition;
			if (!string.IsNullOrEmpty(condition) && entry.DeckConditionToken == Actor.InvalidConditionToken)
				entry.DeckConditionToken = child.GrantCondition(condition);
		}

		public override void Replenish(Actor self, BaseSpawnerChildEntry entry)
		{
			base.Replenish(self, entry);
			if (!entry.IsValid)
				return;

			if (!string.IsNullOrEmpty(info.LoadedCondition))
				loadedTokens.Push(self.GrantCondition(info.LoadedCondition));
		}

		void ITick.Tick(Actor self)
		{
			if (launchCondition != Actor.InvalidConditionToken && --launchConditionTicks < 0)
				launchCondition = self.RevokeCondition(launchCondition);

			if (respawnTicks > 0)
			{
				respawnTicks--;

				if (respawnTicks <= 0)
				{
					Replenish(self, childEntries);

					// If there's something left to spawn, restart the timer.
					if (SelectEntryToSpawn(childEntries) != null)
						respawnTicks = Util.ApplyPercentageModifiers(Info.RespawnTicks, reloadModifiers.Select(rm => rm.GetReloadModifier()));
				}
			}

			for (var i = 0; i < childEntries.Length; i++)
			{
				var entry = childEntries[i];
				if (entry.RearmTicks > 0)
					entry.RearmTicks--;

				if (info.DeckSlots.Length == 0 || !entry.IsValid || entry.IsLaunched)
					continue;

				if (entry.Actor.IsInWorld)
				{
					ParkChild(self, entry, i);
					continue;
				}

				var child = entry.Actor;
				var index = i;
				self.World.AddFrameEndTask(w =>
				{
					if (!self.IsInWorld || self.IsDead || !entry.IsValid || entry.Actor != child || child.IsInWorld)
						return;

					ParkChild(self, entry, index);
					w.Add(child);
				});
			}
		}
	}
}
