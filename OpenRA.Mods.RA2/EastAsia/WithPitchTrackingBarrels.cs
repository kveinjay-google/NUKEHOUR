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
	public sealed class WithPitchTrackingBarrelsInfo : ConditionalTraitInfo, IRenderActorPreviewVoxelsInfo,
		Requires<RenderVoxelsInfo>, Requires<TurretedInfo>, Requires<BodyOrientationInfo>
	{
		public readonly WVec MountOffset = new WVec(60, 0, 253);
		public readonly int AuthoredElevation = 92;
		public readonly int MaximumDelta = 96;
		public readonly int PitchStep = 6;

		public override object Create(ActorInitializer init) => new WithPitchTrackingBarrels(init.Self, this);

		public IEnumerable<ModelAnimation> RenderPreviewVoxels(IModelCache cache, ActorPreviewInitializer init,
			RenderVoxelsInfo renderInfo, string image, Func<WRot> orientation, int facings, PaletteReference palette)
		{
			if (!EnabledByDefault)
				yield break;

			var turret = init.Actor.TraitInfos<TurretedInfo>().Single(t => t.Turret == "primary");
			var body = init.Actor.TraitInfo<BodyOrientationInfo>();
			var position = turret.PreviewPosition(init, orientation);
			var facing = turret.PreviewOrientation(init, orientation, facings);
			yield return new ModelAnimation(cache.GetModelSequence(image, "barrel"),
				() => position() + body.LocalToWorld(MountOffset.Rotate(facing())), facing,
				() => false, () => 0, true);
		}
	}

	public sealed class WithPitchTrackingBarrels : ConditionalTrait<WithPitchTrackingBarrelsInfo>, ITick
	{
		readonly BodyOrientation body;
		readonly Turreted turret;
		AttackTurreted attack;
		int pitch;

		public WithPitchTrackingBarrels(Actor self, WithPitchTrackingBarrelsInfo info) : base(info)
		{
			if (info.MaximumDelta < 0 || info.MaximumDelta > 256 || info.PitchStep < 1 || info.PitchStep > 256)
				throw new ArgumentException("Invalid barrel pitch limits.");

			body = self.Trait<BodyOrientation>();
			turret = self.TraitsImplementing<Turreted>().Single(t => t.Name == "primary");
			var renderer = self.Trait<RenderVoxels>();
			renderer.Add(new ModelAnimation(renderer.Renderer.ModelCache.GetModelSequence(renderer.Image, "barrel"),
				() => Position(self, WVec.Zero), () => Rotation,
				() => IsTraitDisabled, () => 0, true));
		}

		protected override void Created(Actor self)
		{
			base.Created(self);
			attack = self.Trait<AttackTurreted>();
		}

		WRot LocalPitch => new WRot(WAngle.Zero, new WAngle(pitch), WAngle.Zero);
		public WRot Rotation => LocalPitch.Rotate(turret.WorldOrientation);

		public WVec Position(Actor self, WVec hingeLocal) => turret.Position(self) +
			body.LocalToWorld(Info.MountOffset.Rotate(turret.WorldOrientation) + hingeLocal.Rotate(Rotation));

		int DesiredPitch(Actor self, in Target target)
		{
			var hinge = self.CenterPosition + Position(self, WVec.Zero);
			var delta = attack.GetTargetPosition(hinge, target) - hinge;
			var elevation = WAngle.ArcTan(delta.Z, Math.Max(1, delta.HorizontalLength)).Angle;
			if (elevation > 512)
				elevation -= 1024;

			return Math.Clamp(elevation - Info.AuthoredElevation, -Info.MaximumDelta, Info.MaximumDelta);
		}

		internal bool IsAligned(Actor self, in Target target) =>
			!IsTraitDisabled && Math.Abs(DesiredPitch(self, target) - pitch) <= Info.PitchStep;

		void ITick.Tick(Actor self)
		{
			var target = attack.RequestedTarget.IsValidFor(self) ? attack.RequestedTarget : attack.OpportunityTarget;
			var desired = !IsTraitDisabled && attack.IsAiming && target.IsValidFor(self) ? DesiredPitch(self, target) : 0;
			pitch += Math.Clamp(desired - pitch, -Info.PitchStep, Info.PitchStep);
		}
	}

	public sealed class PitchTrackingArmamentInfo : ArmamentInfo, Requires<WithPitchTrackingBarrelsInfo>
	{
		public override object Create(ActorInitializer init) => new PitchTrackingArmament(init.Self, this);
	}

	public sealed class PitchTrackingArmament : Armament
	{
		readonly WithPitchTrackingBarrels assembly;

		public PitchTrackingArmament(Actor self, ArmamentInfo info) : base(self, info)
		{
			assembly = self.Trait<WithPitchTrackingBarrels>();
		}

		protected override bool CanFire(Actor self, in Target target) =>
			base.CanFire(self, target) && assembly.IsAligned(self, target);

		protected override WVec CalculateMuzzleOffset(Actor self, Barrel barrel) =>
			assembly.Position(self, barrel.Offset);

		protected override WRot CalculateMuzzleOrientation(Actor self, Barrel barrel) =>
			WRot.FromYaw(barrel.Yaw).Rotate(assembly.Rotation);
	}
}
