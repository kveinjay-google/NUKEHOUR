using System.Linq;
using OpenRA.Mods.EastAsia.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.LayerSync.Traits
{
    public sealed class DockLayerTransitionInfo : TraitInfo, Requires<WithClearDockBodyInfo>
    {
        public override object Create(ActorInitializer init) => new DockLayerTransition();
    }

    // The dock may change sequences after the regular sprite update.
    public sealed class DockLayerTransition : ITick, INotifyCreated
    {
        WithClearDockBody body;
        WithSynchronizedSpriteBody shadow;
        string last;

        void INotifyCreated.Created(Actor self)
        {
            body = self.Trait<WithClearDockBody>();
            shadow = self.TraitsImplementing<WithSynchronizedSpriteBody>()
                .Single(layer => layer.Info.Name == "trial-shadow");
        }

        void ITick.Tick(Actor self)
        {
            var current = body.DefaultAnimation.CurrentSequence?.Name;
            if (current == null || current == last || shadow.IsTraitDisabled)
                return;
            shadow.Synchronize(body);
            last = current;
        }
    }
}
