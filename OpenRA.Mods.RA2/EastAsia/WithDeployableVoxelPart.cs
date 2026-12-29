using System;
using OpenRA.Graphics;

using OpenRA.Mods.Cnc.Traits.Render;
using OpenRA.Mods.Common.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.EastAsia.Traits
{
    public class WithDeployableVoxelPartInfo : ConditionalTraitInfo,
        Requires<RenderVoxelsInfo>, Requires<DeployableVoxelMotionInfo>, Requires<BodyOrientationInfo>
    {
        public readonly string Sequence = "hatch";
        public readonly bool ShowShadow = true;
        public override object Create(ActorInitializer init) { return new WithDeployableVoxelPart(init.Self, this); }
    }

    // HVA stores the original part's hinge and rigid rotation. No runtime geometry changes.
    public class WithDeployableVoxelPart : ConditionalTrait<WithDeployableVoxelPartInfo>
    {
        public WithDeployableVoxelPart(Actor self, WithDeployableVoxelPartInfo info) : base(info)
        {
            var renderer = self.Trait<RenderVoxels>();
            var orientation = self.Trait<BodyOrientation>();
            var motion = self.Trait<DeployableVoxelMotion>();
            var model = renderer.Renderer.ModelCache.GetModelSequence(renderer.Image, info.Sequence);
            if (model.Frames < 2 || model.Frames > 256)
                throw new ArgumentOutOfRangeException(nameof(info.Sequence), "Deployment requires 2..256 HVA frames.");
            renderer.Add(new ModelAnimation(model, () => WVec.Zero,
                () => orientation.QuantizeOrientation(self.Orientation),
                () => IsTraitDisabled,
                () => (uint)((long)motion.Position * (model.Frames - 1) / 1024), info.ShowShadow));
        }
    }
}
