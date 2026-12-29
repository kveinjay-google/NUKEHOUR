using OpenRA.GameRules;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Warheads
{
	public sealed class NuclearResourceDamageWarhead : DestroyResourceWarhead
	{
		public override void DoImpact(in Target target, WarheadArgs args)
		{
			if (args.SourceActor.World.LobbyInfo.GlobalSettings.OptionOrDefault(NuclearEffectsOptionsInfo.NuclearOreDamage, true))
				base.DoImpact(target, args);
		}
	}
}
