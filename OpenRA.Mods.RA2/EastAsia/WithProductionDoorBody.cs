using System.Collections.Generic;
using System.Linq;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Traits;

namespace OpenRA.Mods.EastAsia.Traits
{
    public class WithProductionDoorBodyInfo : WithSpriteBodyInfo
    {
        [Desc("Cell distance from the exit that an outgoing unit must clear before closing.")]
        public readonly int ClearanceCells = 3;

        [Desc("Operating phases per door pose. One uses the original door-only sequence.")]
        public readonly int OperatingPhases = 1;

        [Desc("Simulation ticks per combined door/operating animation step.")]
        public readonly int TicksPerPhase = 2;

        [GrantedConditionReference]
        public readonly string DepartingCondition = null;

        public override object Create(ActorInitializer init)
        {
            return new WithProductionDoorBody(init, this);
        }
    }

    // The sequence contains continuous closed-to-open poses. Production's ExitDelay
    // must cover the complete opening time before the produced unit starts moving.
    public class WithProductionDoorBody : WithSpriteBody, INotifyProduction, ITick
    {
        readonly Dictionary<Actor, CPos> departing = new();
        readonly int clearanceSquared;
        readonly int operatingPhases;
        readonly int ticksPerPhase;
        readonly string departingCondition;
        int departingToken = -1;
        int desiredFrame;
        int doorFrame;
        int operatingFrame;
        int phaseTicks;

        public WithProductionDoorBody(ActorInitializer init, WithProductionDoorBodyInfo info)
            : base(init, info)
        {
            if (info.ClearanceCells < 1 || info.ClearanceCells > 8)
                throw new System.ArgumentOutOfRangeException(nameof(info.ClearanceCells), "Expected 1 to 8 cells.");
            if (info.OperatingPhases < 1 || info.OperatingPhases > 48)
                throw new System.ArgumentOutOfRangeException(nameof(info.OperatingPhases), "Expected 1 to 48 phases.");
            if (info.TicksPerPhase < 1 || info.TicksPerPhase > 25)
                throw new System.ArgumentOutOfRangeException(nameof(info.TicksPerPhase), "Expected 1 to 25 ticks.");

            clearanceSquared = info.ClearanceCells * info.ClearanceCells;
            operatingPhases = info.OperatingPhases;
            ticksPerPhase = info.TicksPerPhase;
            departingCondition = info.DepartingCondition;
        }

        protected override void TraitEnabled(Actor self)
        {
            CancelCustomAnimation(self);
        }

        public override void CancelCustomAnimation(Actor self)
        {
            var sequence = NormalizeSequence(self, Info.Sequence);
            if (operatingPhases == 1)
                DefaultAnimation.PlayFetchDirection(sequence,
                    () => desiredFrame - DefaultAnimation.CurrentFrame);
            else
            {
                DefaultAnimation.PlayFetchIndex(sequence,
                    () => doorFrame * operatingPhases + operatingFrame);
                if (DefaultAnimation.CurrentSequence.Length % operatingPhases != 0)
                    throw new System.InvalidOperationException("Door sequence length must be divisible by OperatingPhases.");
            }
        }

        void INotifyProduction.UnitProduced(Actor self, Actor other, CPos exit)
        {
            departing[other] = exit;
            if (departingToken == -1 && !string.IsNullOrEmpty(departingCondition))
                departingToken = self.GrantCondition(departingCondition);
            desiredFrame = DefaultAnimation.CurrentSequence.Length / operatingPhases - 1;
        }

        void ITick.Tick(Actor self)
        {
            foreach (var actor in departing.Keys.ToArray())
            {
                var exit = departing[actor];
                if (!actor.IsInWorld || actor.IsDead || (actor.Location - exit).LengthSquared > clearanceSquared)
                    departing.Remove(actor);
            }

            if (departing.Count == 0 && departingToken != -1)
                departingToken = self.RevokeCondition(departingToken);

            desiredFrame = departing.Count > 0 ? DefaultAnimation.CurrentSequence.Length / operatingPhases - 1 : 0;

            if (operatingPhases == 1 || IsTraitDisabled || IsTraitPaused)
                return;

            if (++phaseTicks < ticksPerPhase)
                return;

            phaseTicks = 0;
            operatingFrame = (operatingFrame + 1) % operatingPhases;
            doorFrame += System.Math.Sign(desiredFrame - doorFrame);
        }
    }
}
