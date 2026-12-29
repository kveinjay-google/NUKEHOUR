using System;

namespace OpenRA.Mods.EastAsia
{
    // Fixed-point rigid-part pose. Completion is emitted once, including skipped animations.
    public sealed class DeploymentMotion
    {
        readonly int openingTicks, closingTicks;
        int start, target, duration, elapsed;
        bool active;
        public int Position { get; private set; }

        public DeploymentMotion(int openingTicks, int closingTicks) : this(openingTicks, closingTicks, false) { }

        public DeploymentMotion(int openingTicks, int closingTicks, bool initiallyDeployed)
        {
            Validate(openingTicks);
            Validate(closingTicks);
            this.openingTicks = openingTicks;
            this.closingTicks = closingTicks;
            Position = initiallyDeployed ? 1024 : 0;
        }

        static void Validate(int ticks)
        {
            if (ticks < 1 || ticks > 3600)
                throw new ArgumentOutOfRangeException(nameof(ticks));
        }

        public void Start(bool opening, bool skipAnimation)
        {
            start = Position;
            target = opening ? 1024 : 0;
            duration = skipAnimation ? 0 : opening ? openingTicks : closingTicks;
            elapsed = 0;
            active = true;
            if (skipAnimation)
                Position = target;
        }

        public bool Tick()
        {
            if (!active)
                return false;
            ++elapsed;
            Position = duration == 0 ? target : start + (target - start) * Math.Min(elapsed, duration) / duration;
            if (elapsed < duration)
                return false;
            active = false;
            return true;
        }
    }
}
