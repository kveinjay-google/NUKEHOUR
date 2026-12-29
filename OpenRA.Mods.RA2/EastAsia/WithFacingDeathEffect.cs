using OpenRA.Mods.Common.Effects;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.EastAsia
{
	public sealed class WithFacingDeathEffectInfo : TraitInfo, Requires<IFacingInfo>
	{
		[FieldLoader.Require]
		public readonly string Image = null;

		[SequenceReference]
		public readonly string Sequence = "die";

		[FieldLoader.Require]
		public readonly string PlayerPalette = null;

		public override object Create(ActorInitializer init) => new WithFacingDeathEffect(this);
	}

	public sealed class WithFacingDeathEffect : INotifyKilled
	{
		readonly WithFacingDeathEffectInfo info;

		public WithFacingDeathEffect(WithFacingDeathEffectInfo info)
		{
			this.info = info;
		}

		void INotifyKilled.Killed(Actor self, AttackInfo attack)
		{
			var position = self.CenterPosition;
			var facing = self.Trait<IFacing>().Facing;
			var palette = info.PlayerPalette + self.Owner.InternalName;
			self.World.AddFrameEndTask(world =>
				world.Add(new SpriteEffect(position, facing, world, info.Image, info.Sequence, palette)));
		}
	}
}
