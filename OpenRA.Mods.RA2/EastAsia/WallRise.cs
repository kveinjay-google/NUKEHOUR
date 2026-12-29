using System.Linq;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Traits;

namespace OpenRA.Mods.WallRise.Traits
{
    public sealed class WallRiseInfo : TraitInfo, Requires<WithSpriteBodyInfo>
    {
        public override object Create(ActorInitializer init) => new WallRise(init,this);
    }

    // ReplaceAnim keeps the wall's native neighbour-index callback active.
    public sealed class WallRise : INotifyCreated, ITick
    {
        readonly bool skip;
        WithSpriteBody body;
        int elapsed;
        int refreshAfter = 2;
        int token = Actor.InvalidConditionToken;
        public WallRise(ActorInitializer init, WallRiseInfo info)
        {
            skip = init.Contains<SkipMakeAnimsInit>(info);
        }
        void INotifyCreated.Created(Actor self)
        {
            if (skip) return;
            body=self.TraitsImplementing<WithSpriteBody>().Single(b=>b.Info.Sequence=="idle");
            token=self.GrantCondition("build-incomplete");
            self.World.AddFrameEndTask(_=>{
                if (!self.Disposed && token!=Actor.InvalidConditionToken)
                    body.DefaultAnimation.ReplaceAnim("rise0");
            });
        }
        void ITick.Tick(Actor self)
        {
            // WorldLoaded walls may tick before their neighbours enter ActorMap.
            // Refresh once after registration, including walls that skip construction.
            if (refreshAfter > 0 && --refreshAfter == 0)
                foreach (var connector in self.TraitsImplementing<IWallConnector>())
                    connector.SetDirty();

            if(token==Actor.InvalidConditionToken) return;
            if(++elapsed>=16)
            {
                body.DefaultAnimation.ReplaceAnim(body.NormalizeSequence(self,body.Info.Sequence));
                token=self.RevokeCondition(token);
                return;
            }
            var stage="rise"+elapsed/2;
            if(body.DefaultAnimation.CurrentSequence?.Name!=stage)
                body.DefaultAnimation.ReplaceAnim(stage);
        }
    }
}
