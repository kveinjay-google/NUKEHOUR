using OpenRA.GameRules;
using OpenRA.Mods.Common.Projectiles;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Projectiles
{
	[Desc("Applies a Republic AreaFire weapon around the firing actor's ground position.")]
	public sealed class RepublicAreaFireInfo : IProjectileInfo
	{
		public IProjectile Create(ProjectileArgs args)
		{
			args.PassiveTarget = args.SourceActor.CenterPosition;
			args.GuidedTarget = Target.FromPos(args.PassiveTarget);
			return new InstantHit(new InstantHitInfo(), args);
		}
	}
}
