// Copyright (c) The OpenRA Developers and Contributors. GPL-3.0-or-later.
using System.Collections.Generic;
using System.Linq;
using OpenRA.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Warheads;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Frontal attack with continuous Boris airstrike guidance.")]
	public sealed class AttackBorisInfo : AttackFrontalInfo, Requires<BorisAirstrikeInfo>
	{
		public override object Create(ActorInitializer init) => new AttackBoris(init.Self, this);
	}
	public sealed class AttackBoris : AttackFrontal, IOrderVoice
	{
		public AttackBoris(Actor self, AttackBorisInfo info) : base(self, info) { }
		string IOrderVoice.VoicePhraseForOrder(Actor self, Order order)
		{
			if (order.OrderString != "Attack" && order.OrderString != "ForceAttack") return null;
			return Armaments.Any(a => a.Info.Name == "secondary" && a.Weapon.IsValidAgainst(order.Target, self.World, self))
				? "Airstrike" : Info.Voice;
		}
		public override Activity GetAttackActivity(Actor self, AttackSource source, in Target target,
			bool allowMove, bool forceAttack, Color? targetLineColor = null) =>
			new BorisAttackActivity(self, target, allowMove, forceAttack, targetLineColor);
	}
	sealed class BorisAttackActivity : Common.Activities.Attack
	{
		readonly BorisAirstrike guidance;
		public BorisAttackActivity(Actor self, in Target target, bool move, bool force, Color? color)
			: base(self, target, move, force, color) { guidance = self.Trait<BorisAirstrike>(); }
		protected override void DoAttack(Actor self, AttackFrontal attack, IEnumerable<Armament> armaments)
		{
			if (!attack.IsTraitPaused && !attack.IsTraitDisabled)
			{
				var flare = armaments.FirstOrDefault(a => a.Info.Name == "secondary" && !a.IsTraitDisabled && !a.IsTraitPaused);
				var strike = flare?.Weapon.Warheads.OfType<SendAirstrikeWarhead>().FirstOrDefault();
				if (strike != null)
				{
					guidance.Guide(target, this, strike);
					base.DoAttack(self, attack, new[] { flare });
					return;
				}
			}
			base.DoAttack(self, attack, armaments);
		}
	}
}
