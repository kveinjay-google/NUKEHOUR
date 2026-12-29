using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Cnc.Traits.Render;
using OpenRA.Mods.Common.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.EastAsia.Traits
{
	public sealed class WithMountedVoxelTurretInfo : ConditionalTraitInfo, IRenderActorPreviewVoxelsInfo,
		Requires<RenderVoxelsInfo>, Requires<TurretedInfo>, Requires<BodyOrientationInfo>
	{
		public readonly string Sequence = "radar";
		public readonly string ParentTurret = "primary";
		public readonly string Turret = "radar";
		public readonly WVec MountOffset = WVec.Zero;
		public readonly bool ShowShadow = true;

		public override object Create(ActorInitializer init) => new WithMountedVoxelTurret(init.Self, this);

		public IEnumerable<ModelAnimation> RenderPreviewVoxels(IModelCache cache, ActorPreviewInitializer init,
			RenderVoxelsInfo renderInfo, string image, Func<WRot> orientation, int facings, PaletteReference palette)
		{
			if (!EnabledByDefault)
				yield break;

			var turrets = init.Actor.TraitInfos<TurretedInfo>();
			var parent = turrets.Single(t => t.Turret == ParentTurret);
			var child = turrets.Single(t => t.Turret == Turret);
			var body = init.Actor.TraitInfo<BodyOrientationInfo>();
			var parentPosition = parent.PreviewPosition(init, orientation);
			var parentOrientation = parent.PreviewOrientation(init, orientation, facings);
			var childFacing = child.LocalFacingFromInit(init);
			yield return new ModelAnimation(cache.GetModelSequence(image, Sequence),
				() => parentPosition() + body.LocalToWorld(MountOffset.Rotate(parentOrientation())),
				() => WRot.FromYaw(childFacing()).Rotate(parentOrientation()),
				() => false, () => 0, ShowShadow);
		}
	}

	public sealed class WithMountedVoxelTurret : ConditionalTrait<WithMountedVoxelTurretInfo>
	{
		public WithMountedVoxelTurret(Actor self, WithMountedVoxelTurretInfo info) : base(info)
		{
			var turrets = self.TraitsImplementing<Turreted>();
			var parent = turrets.Single(t => t.Name == info.ParentTurret);
			var child = turrets.Single(t => t.Name == info.Turret);
			var renderer = self.Trait<RenderVoxels>();
			var body = self.Trait<BodyOrientation>();
			var model = renderer.Renderer.ModelCache.GetModelSequence(renderer.Image, info.Sequence);
			renderer.Add(new ModelAnimation(model,
				() => parent.Position(self) + body.LocalToWorld(info.MountOffset.Rotate(parent.WorldOrientation)),
				() => child.LocalOrientation.Rotate(parent.WorldOrientation),
				() => IsTraitDisabled, () => 0, info.ShowShadow));
		}
	}
}
