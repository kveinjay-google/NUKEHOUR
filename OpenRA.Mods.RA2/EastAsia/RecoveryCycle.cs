using System;

namespace OpenRA.Mods.EastAsia
{
    public enum RecoveryPhase { Stowed, Deploying, Repairing, Retracting }

    // Deterministic tick state shared by the repair action and its animation.
    // A true return authorizes one repair pulse; this class never changes health.
    public sealed class RecoveryCycle
    {
        readonly int deployTicks, retractTicks, interval;
        int elapsed;
        int retractFrom;
        // Fixed-point pose, independent of the repair pulse timer.
        public int Deployment { get; private set; }
        public RecoveryPhase Phase { get; private set; }
        public int TargetId { get; private set; }
        public int PhaseTicks => elapsed;

        public RecoveryCycle(int deployTicks, int retractTicks, int interval)
        {
            Validate(deployTicks);
            Validate(retractTicks);
            Validate(interval);
            this.deployTicks = deployTicks;
            this.retractTicks = retractTicks;
            this.interval = interval;
        }

        static void Validate(int value)
        {
            if (value < 1 || value > 3600)
                throw new ArgumentOutOfRangeException(nameof(value));
        }

        public bool Tick(int targetId, bool stationary, bool aligned)
        {
            bool valid = targetId > 0 && stationary && aligned;
            if (Phase != RecoveryPhase.Stowed && Phase != RecoveryPhase.Retracting
                && (!valid || targetId != TargetId))
            {
                retractFrom = Deployment;
                Phase = RecoveryPhase.Retracting;
                elapsed = 0;
            }

            if (Phase == RecoveryPhase.Retracting)
            {
                ++elapsed;
                Deployment = retractFrom * Math.Max(0, retractTicks - elapsed) / retractTicks;
                if (elapsed >= retractTicks)
                {
                    Phase = RecoveryPhase.Stowed;
                    TargetId = 0;
                    elapsed = 0;
                }
                return false;
            }

            if (Phase == RecoveryPhase.Stowed)
            {
                if (!valid)
                    return false;
                TargetId = targetId;
                Phase = RecoveryPhase.Deploying;
                elapsed = 0;
            }

            if (Phase == RecoveryPhase.Deploying)
            {
                ++elapsed;
                Deployment = Math.Min(1024, elapsed * 1024 / deployTicks);
                if (elapsed >= deployTicks)
                {
                    Phase = RecoveryPhase.Repairing;
                    elapsed = 0;
                }
                return false;
            }

            if (++elapsed < interval)
                return false;
            elapsed = 0;
            return true;
        }
    }
}
