using System;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	public enum DiskDrainMode { Power, Cash, Defense }

	[Desc("Selects the original Floating Disc drain effect for this building.")]
	public sealed class DiskDrainTargetInfo : TraitInfo<DiskDrainTarget>
	{
		public readonly DiskDrainMode Mode = DiskDrainMode.Defense;
	}

	public sealed class DiskDrainTarget : ISync
	{
		[Sync] public Actor Drainer;
	}

	[Desc("Maintains a Floating Disc drain only while hovering over its current enemy target.")]
	public sealed class FloatingDiskDrainInfo : PausableConditionalTraitInfo, Requires<AttackAircraftInfo>, Requires<AircraftInfo>
	{
		public readonly WDist Range = new WDist(256);
		[Desc("Additional roof clearance in native map pixels, including the disc body underside.")]
		public readonly int RoofClearancePixels = 32;
		public readonly int CashInterval = 30;
		public readonly int CashAmount = 30;
		[GrantedConditionReference]
		public readonly string DrainingCondition = "draining";
		public override object Create(ActorInitializer init) => new FloatingDiskDrain(init.Self, this);
	}

	public sealed class FloatingDiskDrain : PausableConditionalTrait<FloatingDiskDrainInfo>, ITick,
		INotifyKilled, INotifyRemovedFromWorld, INotifyOwnerChanged, IAircraftCruiseAltitudeModifier, IAircraftAttackCoordinator
	{
		static readonly OpenRA.Primitives.BitSet<TargetableType> DrainTargets = new("DiskDrain", "DiskSteal");
		readonly Actor self;
		AttackAircraft attack;
		Aircraft aircraft;
		[Sync] Actor target;
		[Sync] Player targetOwner;
		PowerManager power;
		int targetToken = Actor.InvalidConditionToken;
		int effectToken = Actor.InvalidConditionToken;
		[Sync] int cashTicks;
		DiskDrainMode mode;

		public FloatingDiskDrain(Actor self, FloatingDiskDrainInfo info) : base(info) { this.self = self; }
		public bool IsDraining => target != null;

		protected override void Created(Actor self)
		{
			attack = self.Trait<AttackAircraft>();
			aircraft = self.Trait<Aircraft>();
			base.Created(self);
		}

		public WDist GetCruiseAltitude(Actor self, WDist altitude)
		{
			if (IsTraitDisabled || IsTraitPaused || attack == null || attack.IsForceAttacking || attack.IsTraitDisabled || attack.IsTraitPaused)
				return altitude;
			var active = attack.RequestedTarget.Type != TargetType.Invalid ? attack.RequestedTarget : attack.OpportunityTarget;
			if (active.Type != TargetType.Actor)
				return altitude;
			var victim = active.Actor;
			if (!victim.IsInWorld || victim.IsDead || victim.Disposed || !victim.CanBeViewedByPlayer(self.Owner)
				|| self.Owner.RelationshipWith(victim.Owner) != PlayerRelationship.Enemy
				|| !victim.Info.HasTraitInfo<DiskDrainTargetInfo>() || !victim.Info.HasTraitInfo<BuildingInfo>()
				|| !victim.GetEnabledTargetTypes().Overlaps(DrainTargets))
				return altitude;
			var selectable = victim.Info.TraitInfoOrDefault<IsometricSelectableInfo>();
			if (selectable == null)
				return altitude;
			var grid = self.World.Map.Grid;
			var pixels = (long)Math.Max(0, selectable.Height) + Math.Max(0, Info.RoofClearancePixels);
			var roofOffset = (pixels * grid.TileScale + grid.TileSize.Height - 1) / Math.Max(1, grid.TileSize.Height);
			var terrainZ = self.CenterPosition.Z - self.World.Map.DistanceAboveTerrain(self.CenterPosition).Length;
			var required = victim.CenterPosition.Z + roofOffset - terrainZ;
			return new WDist((int)Math.Min(int.MaxValue, Math.Max(altitude.Length, required)));
		}

		Target ActiveTarget => attack.RequestedTarget.Type != TargetType.Invalid ? attack.RequestedTarget : attack.OpportunityTarget;

		bool IsCandidate(Actor victim)
		{
			return self.IsInWorld && !self.IsDead && !self.Disposed && !IsTraitDisabled && !IsTraitPaused
				&& attack != null && !attack.IsForceAttacking && !attack.IsTraitDisabled && !attack.IsTraitPaused
				&& !PeaceTime.Blocks(self, victim.Owner)
				&& victim.IsInWorld && !victim.IsDead && !victim.Disposed && victim.CanBeViewedByPlayer(self.Owner)
				&& self.Owner.RelationshipWith(victim.Owner) == PlayerRelationship.Enemy
				&& ActiveTarget.Type == TargetType.Actor && ActiveTarget.Actor == victim;
		}

		public bool IgnoresAttackRepulsion(Actor other)
		{
			if (attack == null || ActiveTarget.Type != TargetType.Actor) return false;
			var victim = ActiveTarget.Actor;
			return IsCandidate(victim) && other.TraitOrDefault<FloatingDiskDrain>() is FloatingDiskDrain disc
				&& disc.IsCandidate(victim) && self.Owner.RelationshipWith(other.Owner) == PlayerRelationship.Ally;
		}

		public bool ShouldWaitForAttack(Actor self, in Target requested)
		{
			if (requested.Type != TargetType.Actor || !IsCandidate(requested.Actor)) return false;
			var victim = requested.Actor;
			var slot = victim.TraitOrDefault<DiskDrainTarget>();
			if (slot == null || !victim.GetEnabledTargetTypes().Overlaps(DrainTargets)) return false;
			var holder = slot.Drainer;
			if (holder != null)
			{
				var drain = holder.TraitOrDefault<FloatingDiskDrain>();
				if (drain != null && drain.target == victim && drain.IsCandidate(victim))
					return holder != self;
				// Stale ownership is released before the next claimant is selected.
				drain?.StopDrain();
				slot.Drainer = null;
			}

			var distance = (self.CenterPosition - victim.CenterPosition).HorizontalLengthSquared;
			foreach (var candidate in self.World.ActorsWithTrait<FloatingDiskDrain>())
			{
				if (candidate.Actor == self || !candidate.Trait.IsCandidate(victim)) continue;
				var otherDistance = (candidate.Actor.CenterPosition - victim.CenterPosition).HorizontalLengthSquared;
				if (otherDistance < distance || (otherDistance == distance && candidate.Actor.ActorID < self.ActorID))
					return true;
			}
			return false;
		}

		bool CanDrain(Actor victim)
		{
			if (victim == null || !victim.IsInWorld || victim.IsDead || victim.Disposed ||
				!victim.CanBeViewedByPlayer(self.Owner) || !self.IsInWorld || self.IsDead || IsTraitDisabled || IsTraitPaused ||
				attack == null || attack.IsForceAttacking || attack.IsTraitDisabled || attack.IsTraitPaused ||
				self.Owner.RelationshipWith(victim.Owner) != PlayerRelationship.Enemy ||
				aircraft.CurrentMovementTypes.HasMovementType(MovementType.Horizontal))
				return false;

			var active = attack.RequestedTarget.Type != TargetType.Invalid ? attack.RequestedTarget : attack.OpportunityTarget;
			return active.Type == TargetType.Actor && active.Actor == victim &&
				self.World.Map.DistanceAboveTerrain(self.CenterPosition).Length >= aircraft.Info.MinAirborneAltitude &&
				(self.CenterPosition - victim.CenterPosition).HorizontalLengthSquared <= (long)Info.Range.Length * Info.Range.Length;
		}

		public void BeginDrain(Actor victim)
		{
			var targetInfo = victim?.Info.TraitInfoOrDefault<DiskDrainTargetInfo>();
			if (targetInfo == null || !CanDrain(victim) || ShouldWaitForAttack(self, Target.FromActor(victim)))
				return;
			if (victim == target && targetOwner == victim.Owner)
				return;

			StopDrain();
			victim.Trait<DiskDrainTarget>().Drainer = self;
			target = victim;
			targetOwner = victim.Owner;
			mode = targetInfo.Mode;
			cashTicks = Math.Max(1, Info.CashInterval);
			if (mode != DiskDrainMode.Cash)
				targetToken = victim.GrantCondition("diskdrain");
			if (mode == DiskDrainMode.Power)
			{
				power = targetOwner.PlayerActor.TraitOrDefault<PowerManager>();
				power?.SetPowerDrain(this, true);
			}
			if (!string.IsNullOrEmpty(Info.DrainingCondition))
				effectToken = self.GrantCondition(Info.DrainingCondition);
		}

		void ITick.Tick(Actor self)
		{
			if (target == null) return;
			if (target.Owner != targetOwner || !CanDrain(target))
			{
				StopDrain();
				return;
			}

			if (mode != DiskDrainMode.Cash || --cashTicks > 0) return;
			cashTicks = Math.Max(1, Info.CashInterval);
			var victim = targetOwner.PlayerActor.TraitOrDefault<PlayerResources>();
			var receiver = self.Owner.PlayerActor.TraitOrDefault<PlayerResources>();
			if (victim == null || receiver == null) return;
			var amount = Math.Min(Math.Max(0, Info.CashAmount), victim.GetCashAndResources());
			if (amount > 0 && victim.TakeCash(amount)) receiver.GiveCash(amount);
		}

		void StopDrain()
		{
			// A target may have been disposed at the previous frame end. Its traits
			// are already removed, but the disc must still release its own effects/power drain.
			var slot = target != null && !target.Disposed ? target.TraitOrDefault<DiskDrainTarget>() : null;
			if (slot != null && slot.Drainer == self) slot.Drainer = null;
			power?.SetPowerDrain(this, false);
			power = null;
			if (target != null && !target.Disposed && targetToken != Actor.InvalidConditionToken && target.TokenValid(targetToken))
				target.RevokeCondition(targetToken);
			targetToken = Actor.InvalidConditionToken;
			target = null;
			targetOwner = null;
			if (effectToken != Actor.InvalidConditionToken && self.TokenValid(effectToken))
				self.RevokeCondition(effectToken);
			effectToken = Actor.InvalidConditionToken;
		}

		protected override void TraitDisabled(Actor self) => StopDrain();
		void INotifyKilled.Killed(Actor self, AttackInfo info) => StopDrain();
		void INotifyRemovedFromWorld.RemovedFromWorld(Actor self) => StopDrain();
		void INotifyOwnerChanged.OnOwnerChanged(Actor self, Player oldOwner, Player newOwner) => StopDrain();
	}
}
