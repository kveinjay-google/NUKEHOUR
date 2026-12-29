using System.Linq;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;
namespace OpenRA.Mods.LayerSync.Traits
{
    public sealed class FactoryApronInfo : TraitInfo
    {
        [GrantedConditionReference] public readonly string Condition = "apron-blocked";
        public readonly CVec Offset = CVec.Zero;
        public override object Create(ActorInitializer init) => new FactoryApron(this);
    }

    public sealed class FactoryApron : ITick
    {
        readonly FactoryApronInfo info;
        int token = Actor.InvalidConditionToken;
        public FactoryApron(FactoryApronInfo info) { this.info = info; }
        void ITick.Tick(Actor self)
        {
            var blocked = self.World.ActorMap.GetActorsAt(self.Location + info.Offset)
                .Any(a => a != self && a.IsInWorld && !a.IsDead && a.Info.HasTraitInfo<BuildingInfo>());
            if (blocked && token == Actor.InvalidConditionToken)
                token = self.GrantCondition(info.Condition);
            else if (!blocked && token != Actor.InvalidConditionToken)
                token = self.RevokeCondition(token);
        }
    }
}
