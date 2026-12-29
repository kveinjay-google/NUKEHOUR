using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Mods.EastAsia.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.LayerSync.Traits
{
    public class ConstructionLayersInfo : TraitInfo
    {
        public override object Create(ActorInitializer init) => new ConstructionLayers();
    }

    // Placement can begin after the sprite tick. Sample mapped layers once
    // before drawing the first pose, without advancing simulation time.
    public class ConstructionLayers : ITickRender
    {
        bool sampled;
        void ITickRender.TickRender(WorldRenderer wr, Actor self)
        {
            if (sampled)
                return;
            var body = self.TraitsImplementing<WithSpriteBody>().Single(b => b.Info.Name == "body");
            if (body.DefaultAnimation.CurrentSequence == null)
                return;
            sampled = true;
            if (RenderSprites.UnnormalizeSequence(body.DefaultAnimation.CurrentSequence.Name) != "make")
                return;
            foreach (var layer in self.TraitsImplementing<WithSynchronizedSpriteBody>())
                if (!layer.IsTraitDisabled)
                    layer.Synchronize(body);
        }
    }
}
