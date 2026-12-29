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
using OpenRA.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Saves;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Activities
{
	/* non-turreted attack */
	public class Attack : Activity, IActivityNotifyStanceChanged
	{
		[Flags]
		protected enum AttackStatus { UnableToAttack, NeedsToTurn, NeedsToMove, Attacking }

		readonly IEnumerable<AttackFrontal> attackTraits;
		readonly RevealsShroud[] revealsShroud;
		readonly IMove move;
		readonly Mobile mobile;
		readonly IFacing facing;
		readonly IPositionable positionable;
		readonly bool forceAttack;
		readonly Color? targetLineColor;
		readonly MoveCooldownHelper moveCooldownHelper;

		protected Target target;
		Target lastVisibleTarget;
		WDist lastVisibleMaximumRange;
		BitSet<TargetableType> lastVisibleTargetTypes;
		Player lastVisibleOwner;
		bool useLastVisibleTarget;

		WDist minRange;
		WDist maxRange;
		AttackStatus attackStatus = AttackStatus.UnableToAttack;

		public Attack(Actor self, in Target target, bool allowMovement, bool forceAttack, Color? targetLineColor = null)
		{
			this.target = target;
			this.targetLineColor = targetLineColor;
			this.forceAttack = forceAttack;

			attackTraits = SnapshotQuery.Where(self.TraitsImplementing<AttackFrontal>().ToArray(), t => !t.IsTraitDisabled);
			revealsShroud = self.TraitsImplementing<RevealsShroud>().ToArray();
			facing = self.Trait<IFacing>();
			positionable = self.Trait<IPositionable>();

			var iMove = self.TraitOrDefault<IMove>();
			mobile = iMove as Mobile;
			move = allowMovement ? iMove : null;

			moveCooldownHelper = new MoveCooldownHelper(self.World, mobile);

			// The target may become hidden between the initial order request and the first tick (e.g. if queued)
			// Moving to any position (even if quite stale) is still better than immediately giving up
			if ((target.Type == TargetType.Actor && target.Actor.CanBeViewedByPlayer(self.Owner))
				|| target.Type == TargetType.FrozenActor || target.Type == TargetType.Terrain)
			{
				lastVisibleTarget = Target.FromPos(target.CenterPosition);

				// Lambdas can't use 'in' variables, so capture a copy for later
				var rangeTarget = target;
				lastVisibleMaximumRange = attackTraits.Min(x => x.GetMaximumRangeVersusTarget(rangeTarget));

				if (target.Type == TargetType.Actor)
				{
					lastVisibleOwner = target.Actor.Owner;
					lastVisibleTargetTypes = target.Actor.GetEnabledTargetTypes();
				}
				else if (target.Type == TargetType.FrozenActor)
				{
					lastVisibleOwner = target.FrozenActor.Owner;
					lastVisibleTargetTypes = target.FrozenActor.TargetTypes;
				}
			}
		}

		protected virtual Target RecalculateTarget(Actor self, out bool targetIsHiddenActor)
		{
			return target.Recalculate(self.Owner, out targetIsHiddenActor);
		}

		public override bool Tick(Actor self)
		{
			if (IsCanceling)
				return true;

			// Re-evaluate trait state separately at each phase. Range checks, target
			// changes and nested attacks may enable or disable later traits.
			var local = SnapshotQuery.TryOpenFilter(attackTraits, out var traits);
			var probe = traits;
			if (!(local ? probe.TryNext(out _) : attackTraits.Any()))
			{
				Cancel(self);
				return false;
			}

			target = RecalculateTarget(self, out var targetIsHiddenActor);

			if (!targetIsHiddenActor && target.Type == TargetType.Actor)
			{
				lastVisibleTarget = Target.RefreshTargetPositions(target, lastVisibleTarget);
				// Keep the original selector for snapshots and non-array queries.
				lastVisibleMaximumRange = local
					? MinimumAttackRange(traits)
					: attackTraits.Min(x => x.GetMaximumRangeVersusTarget(target));

				lastVisibleOwner = target.Actor.Owner;
				lastVisibleTargetTypes = target.Actor.GetEnabledTargetTypes();
			}

			useLastVisibleTarget = targetIsHiddenActor || !target.IsValidFor(self);

			var result = moveCooldownHelper.Tick(targetIsHiddenActor);
			if (result != null)
				return result.Value;

			// Target is hidden or dead, and we don't have a fallback position to move towards
			if (useLastVisibleTarget && !lastVisibleTarget.IsValidFor(self))
				return true;

			var pos = self.CenterPosition;
			var checkTarget = useLastVisibleTarget ? lastVisibleTarget : target;

			// We don't know where the target actually is, so move to where we last saw it
			if (useLastVisibleTarget)
			{
				// We've reached the assumed position but it is not there or we can't move any further - give up
				if (checkTarget.IsInRange(pos, lastVisibleMaximumRange) || move == null || lastVisibleMaximumRange == WDist.Zero)
					return true;

				// Move towards the last known position
				moveCooldownHelper.NotifyMoveQueued();
				QueueChild(move.MoveWithinRange(target, WDist.Zero, lastVisibleMaximumRange, checkTarget.CenterPosition, Color.Red));
				return false;
			}

			attackStatus = AttackStatus.UnableToAttack;

			if (local)
			{
				while (traits.TryNext(out var attack))
					TickAndUpdateAim(self, attack);
			}
			else
				foreach (var attack in attackTraits)
					TickAndUpdateAim(self, attack);

			if (attackStatus >= AttackStatus.NeedsToTurn)
				return false;

			return true;
		}

		protected override void OnLastRun(Actor self)
		{
			foreach (var attack in attackTraits)
				attack.IsAiming = false;
		}

		protected virtual AttackStatus TickAttack(Actor self, AttackFrontal attack)
		{
			if (!target.IsValidFor(self))
				return AttackStatus.UnableToAttack;

			if (attack.Info.AttackRequiresEnteringCell && !positionable.CanEnterCell(target.Actor.Location, null, BlockedByActor.None))
				return AttackStatus.UnableToAttack;

			if (!attack.Info.TargetFrozenActors && !forceAttack && target.Type == TargetType.FrozenActor)
			{
				// Try to move within range, drop the target otherwise
				if (move == null)
					return AttackStatus.UnableToAttack;

				var rs = revealsShroud
					.Where(t => !t.IsTraitDisabled)
					.MaxByOrDefault(s => s.Range);

				// Default to 2 cells if there are no active traits
				var sightRange = rs != null ? rs.Range : WDist.FromCells(2);

				attackStatus |= AttackStatus.NeedsToMove;
				moveCooldownHelper.NotifyMoveQueued();
				QueueChild(move.MoveWithinRange(target, sightRange, target.CenterPosition, Color.Red));
				return AttackStatus.NeedsToMove;
			}

			// Overrides may retain the supplied list. Only the base implementation
			// can safely reuse a temporary selection. Keep the original callbacks
			// and fresh lists for derived activities.
			if (GetType() == typeof(Attack))
				return TickSelectedWeapons(self, attack);

			// Drop the target once none of the weapons are effective against it
			var armaments = attack.ChooseArmamentsForTarget(target, forceAttack).ToList();
			if (armaments.Count == 0)
				return AttackStatus.UnableToAttack;

			// Update ranges. Exclude paused armaments except when ALL weapons are paused
			// (e.g. out of ammo), in which case use the paused, valid weapon with highest range.
			var activeArmaments = armaments.Where(x => !x.IsTraitPaused).ToList();
			if (activeArmaments.Count != 0)
			{
				minRange = activeArmaments.Max(a => a.Weapon.MinRange);
				maxRange = activeArmaments.Min(a => a.MaxRange());
			}
			else
			{
				minRange = WDist.Zero;
				maxRange = armaments.Max(a => a.MaxRange());
			}

			return Engage(self, attack, armaments);
		}

		protected virtual void DoAttack(Actor self, AttackFrontal attack, IEnumerable<Armament> armaments)
		{
			if (attack.IsTraitPaused)
				return;

			if (armaments is List<Armament> selected)
			{
				foreach (var a in selected)
					a.CheckFire(self, facing, target);
			}
			else
				foreach (var a in armaments)
					a.CheckFire(self, facing, target);
		}

		void IActivityNotifyStanceChanged.StanceChanged(Actor self, AutoTarget autoTarget, UnitStance oldStance, UnitStance newStance)
		{
			// Cancel non-forced targets when switching to a more restrictive stance if they are no longer valid for auto-targeting
			if (newStance > oldStance || forceAttack)
				return;

			// If lastVisibleTarget is invalid we could never view the target in the first place, so we just drop it here too
			if (!lastVisibleTarget.IsValidFor(self) || !autoTarget.HasValidTargetPriority(self, lastVisibleOwner, lastVisibleTargetTypes))
				target = Target.Invalid;
		}

		public override IEnumerable<Target> GetTargets(Actor self)
		{
			yield return useLastVisibleTarget ? lastVisibleTarget : target;
		}

		public override IEnumerable<TargetLineNode> TargetLineNodes(Actor self)
		{
			if (targetLineColor != null)
				yield return new TargetLineNode(useLastVisibleTarget ? lastVisibleTarget : target, targetLineColor.Value);
		}

		sealed class WeaponSelection
		{
			public readonly List<Armament> Selected = new(4);
			public readonly List<Armament> Active = new(4);
		}

		[ThreadStatic]
		static WeaponSelection available;

		AttackStatus TickSelectedWeapons(Actor self, AttackFrontal attack)
		{
			var selection = available ?? new WeaponSelection();
			// Nested attacks during selection, range evaluation or firing need their own lists.
			available = null;
			var selected = selection.Selected;
			var active = selection.Active;
			try
			{
				attack.CollectArmaments(target, forceAttack, selected);
				if (selected.Count == 0)
					return AttackStatus.UnableToAttack;

				// Snapshot pause state before calling virtual MaxRange. Still pass every
				// eligible weapon to DoAttack, in its original order.
				foreach (var arm in selected)
					if (!arm.IsTraitPaused)
						active.Add(arm);

				if (active.Count != 0)
				{
					minRange = active[0].Weapon.MinRange;
					for (var i = 1; i < active.Count; i++)
						if (active[i].Weapon.MinRange > minRange)
							minRange = active[i].Weapon.MinRange;

					maxRange = active[0].MaxRange();
					for (var i = 1; i < active.Count; i++)
					{
						var range = active[i].MaxRange();
						if (range < maxRange)
							maxRange = range;
					}
				}
				else
				{
					minRange = WDist.Zero;
					maxRange = selected[0].MaxRange();
					for (var i = 1; i < selected.Count; i++)
					{
						var range = selected[i].MaxRange();
						if (range > maxRange)
							maxRange = range;
					}
				}

				return Engage(self, attack, selected);
			}
			finally
			{
				selected.Clear();
				active.Clear();
				if (selected.Capacity <= 64)
					available = selection;
			}
		}

		AttackStatus Engage(Actor self, AttackFrontal attack, List<Armament> armaments)
		{
			var pos = self.CenterPosition;
			if (!target.IsInRange(pos, maxRange)
				|| (minRange.Length != 0 && target.IsInRange(pos, minRange))
				|| (mobile != null && !mobile.CanInteractWithGroundLayer(self)))
			{
				// Try to move within range, drop the target otherwise
				if (move == null)
					return AttackStatus.UnableToAttack;

				attackStatus |= AttackStatus.NeedsToMove;
				moveCooldownHelper.NotifyMoveQueued();
				var checkTarget = useLastVisibleTarget ? lastVisibleTarget : target;
				QueueChild(move.MoveWithinRange(target, minRange, maxRange, checkTarget.CenterPosition, Color.Red));
				return AttackStatus.NeedsToMove;
			}

			if (!attack.TargetInFiringArc(self, target, attack.Info.FacingTolerance))
			{
				// Mirror Turn activity checks.
				if (mobile == null || (!mobile.IsTraitDisabled && !mobile.IsTraitPaused))
				{
					// Don't queue a Turn activity: Executing a child takes an additional tick during which the target may have moved again.
					var previousFacing = facing.Facing;
					facing.Facing = Util.TickFacing(facing.Facing, (attack.GetTargetPosition(pos, target) - pos).Yaw, facing.TurnSpeed);
					var facingChanged = previousFacing != facing.Facing;

					// Check again if we turned enough and directly continue attacking if we did.
					if (!attack.TargetInFiringArc(self, target, attack.Info.FacingTolerance))
					{
						attackStatus |= AttackStatus.NeedsToTurn;
						return AttackStatus.NeedsToTurn;
					}

					// Some sprites need one rendered simulation frame at the final facing before their attack sequence begins.
					// Without this opt-in delay the projectile and firing animation start in the same tick that the actor turns,
					// which can make directional infantry visibly shoot backwards.
					if (attack.Info.WaitForFacingBeforeAttack && facingChanged)
					{
						attackStatus |= AttackStatus.NeedsToTurn;
						return AttackStatus.NeedsToTurn;
					}
				}
				else
				{
					attackStatus |= AttackStatus.NeedsToTurn;
					return AttackStatus.NeedsToTurn;
				}
			}

			attackStatus |= AttackStatus.Attacking;
			DoAttack(self, attack, armaments);

			return AttackStatus.Attacking;
		}

		WDist MinimumAttackRange(SnapshotQuery.FilterCursor<AttackFrontal> traits)
		{
			// As with Min, preserve the exception when a freshly evaluated
			// predicate no longer matches any item.
			if (!traits.TryNext(out var attack))
				throw new InvalidOperationException("Sequence contains no elements");

			var minimum = attack.GetMaximumRangeVersusTarget(target);
			while (traits.TryNext(out attack))
			{
				var range = attack.GetMaximumRangeVersusTarget(target);
				if (range < minimum)
					minimum = range;
			}

			return minimum;
		}

		void TickAndUpdateAim(Actor self, AttackFrontal attack)
		{
			var status = TickAttack(self, attack);
			attack.IsAiming = status == AttackStatus.Attacking || status == AttackStatus.NeedsToTurn;
		}
	}
}
