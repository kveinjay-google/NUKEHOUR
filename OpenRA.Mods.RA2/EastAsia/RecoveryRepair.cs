using System;
using System.Linq;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.EastAsia.Traits
{
    public class RecoveryRepairInfo : ConditionalTraitInfo, Requires<TurretedInfo>, Requires<IMoveInfo>
    {
        public readonly WDist Range = new WDist(1792);
        public readonly int DeployTicks = 30;
        public readonly int RetractTicks = 20;
        public readonly int Interval = 20;
        public readonly int HpPerStep = 8;
        public readonly int RotationStep = 16;
        public readonly bool Audit = false;
        public override object Create(ActorInitializer init) { return new RecoveryRepair(init.Self, this); }
    }

    // This is a service operation, not an attack or a negative-damage weapon.
    public class RecoveryRepair : ConditionalTrait<RecoveryRepairInfo>, ITick, ISync
    {
        readonly RecoveryCycle cycle;
        readonly IMove movement;
        readonly Turreted crane;
        Actor target;
        [Sync] public int Phase => (int)cycle.Phase;
        [Sync] public int PhaseTicks => cycle.PhaseTicks;
        [Sync] public int Deployment => cycle.Deployment;
        [Sync] public int TargetId => target == null ? 0 : checked((int)target.ActorID);

        public RecoveryRepair(Actor self, RecoveryRepairInfo info) : base(info)
        {
            if (info.Range.Length < 1 || info.Range.Length > 5120
                || info.HpPerStep < 1 || info.HpPerStep > 1000
                || info.RotationStep < 1 || info.RotationStep > 64)
                throw new ArgumentOutOfRangeException(nameof(info));
            cycle = new RecoveryCycle(info.DeployTicks, info.RetractTicks, info.Interval);
            movement = self.Trait<IMove>();
            crane = self.Trait<Turreted>();
        }

        bool Eligible(Actor self, Actor candidate)
        {
            if (candidate == null || candidate == self || candidate.IsDead || !candidate.IsInWorld
                || !self.Owner.IsAlliedWith(candidate.Owner)
                || candidate.TraitOrDefault<Mobile>() == null)
                return false;
            var hp = candidate.TraitOrDefault<Health>();
            var move = candidate.TraitOrDefault<IMove>();
            return hp != null && hp.HP < hp.MaxHP && hp.HP > 0
                && move != null && move.CurrentMovementTypes == MovementType.None
                && (candidate.CenterPosition - self.CenterPosition).HorizontalLengthSquared
                    <= (long)Info.Range.Length * Info.Range.Length;
        }

        void ITick.Tick(Actor self)
        {
            bool stationary = !IsTraitDisabled && self.IsIdle
                && movement.CurrentMovementTypes == MovementType.None;
            if (!Eligible(self, target))
                target = null;

            if (target == null && stationary && cycle.Phase == RecoveryPhase.Stowed)
            {
                var claimed = self.World.ActorsWithTrait<RecoveryRepair>()
                    .Where(p => p.Actor != self && !p.Actor.IsDead && p.Actor.IsInWorld)
                    .Select(p => p.Trait.target).Where(a => a != null).ToHashSet();
                target = self.World.ActorsWithTrait<Health>().Select(p => p.Actor)
                    .Where(a => Eligible(self, a) && !claimed.Contains(a))
                    .OrderBy(a => (a.CenterPosition - self.CenterPosition).HorizontalLengthSquared)
                    .ThenBy(a => a.ActorID).FirstOrDefault();
            }

            bool aligned = false;
            if (target != null && stationary && cycle.Phase != RecoveryPhase.Retracting)
            {
                // The source crane folds toward the rear (-X), opposite the chassis front.
                var desired = (target.CenterPosition - self.CenterPosition - crane.Position(self)).Yaw.Angle + 512;
                int delta = ((desired - crane.WorldOrientation.Yaw.Angle + 1536) & 1023) - 512;
                crane.Rotate(new WAngle(Math.Clamp(delta, -Info.RotationStep, Info.RotationStep)));
                aligned = Math.Abs(delta) <= Info.RotationStep;
            }

            var before = cycle.Phase;
            bool heal = cycle.Tick(target == null ? 0 : checked((int)target.ActorID), stationary, aligned);
            if (heal && Eligible(self, target))
            {
                var hp = target.Trait<Health>();
                int old = hp.HP;
                hp.InflictDamage(target, self, new Damage(-Info.HpPerStep), true);
                if (Info.Audit)
                    Console.WriteLine($"RECOVERY_HEAL tick={self.World.WorldTick} unit={self.ActorID} target={target.ActorID} before={old} after={hp.HP}");
            }

            if (before == RecoveryPhase.Retracting && cycle.Phase == RecoveryPhase.Stowed)
                target = null;
            if (Info.Audit && before != cycle.Phase)
                Console.WriteLine($"RECOVERY_PHASE tick={self.World.WorldTick} unit={self.ActorID} phase={cycle.Phase} target={TargetId}");
        }
    }
}
