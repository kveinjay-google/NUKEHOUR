using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.EastAsia.Traits
{
    public class AttackRailTurretedInfo : AttackTurretedInfo
    {
        [GrantedConditionReference]
        public readonly string AirTargetCondition = "rail-air";

        public override object Create(ActorInitializer init)
        {
            return new AttackRailTurreted(init.Self, this);
        }
    }

    // Choose the elevation before Armament calculates the shot's source position.
    // The two poses and armaments use independent, mesh-derived muzzle anchors.
    public class AttackRailTurreted : AttackTurreted
    {
        readonly AttackRailTurretedInfo railInfo;
        int airToken = Actor.InvalidConditionToken;

        public AttackRailTurreted(Actor self, AttackRailTurretedInfo info)
            : base(self, info)
        {
            railInfo = info;
        }

        protected override void Created(Actor self)
        {
            base.Created(self);
            airToken = self.GrantCondition(railInfo.AirTargetCondition);
        }

        protected override bool CanAttack(Actor self, in Target target)
        {
            var airborne = target.Type == TargetType.Actor
                ? target.Actor.GetEnabledTargetTypes().Contains("Air")
                : target.Type == TargetType.FrozenActor
                    && target.FrozenActor.TargetTypes.Contains("Air");

            if (airborne && airToken == Actor.InvalidConditionToken)
                airToken = self.GrantCondition(railInfo.AirTargetCondition);
            else if (!airborne && airToken != Actor.InvalidConditionToken)
                airToken = self.RevokeCondition(airToken);

            return base.CanAttack(self, target);
        }
    }
}
