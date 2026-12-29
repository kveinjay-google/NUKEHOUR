using OpenRA.GameRules;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Warheads
{
	[Desc("Starts the Floating Disc's maintained drain connection without damaging the building.")]
	public sealed class FloatingDiskDrainWarhead : Warhead
	{
		public override void DoImpact(in Target target, WarheadArgs args)
		{
			if (args.SourceActor == null || args.SourceActor.IsDead || args.SourceActor.Disposed || !args.SourceActor.IsInWorld || target.Type != TargetType.Actor || !IsValidAgainst(target.Actor, args.SourceActor))
				return;
			args.SourceActor.TraitOrDefault<FloatingDiskDrain>()?.BeginDrain(target.Actor);
		}
	}
}
