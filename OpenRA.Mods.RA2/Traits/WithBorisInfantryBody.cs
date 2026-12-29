// Copyright (c) The OpenRA Developers and Contributors. GPL-3.0-or-later.
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Keeps Boris in his retail laser-designator pose while guiding aircraft.")]
	public sealed class WithBorisInfantryBodyInfo : WithInfantryBodyInfo, Requires<BorisAirstrikeInfo>
	{
		public override object Create(ActorInitializer init) => new WithBorisInfantryBody(init, this);
	}
	public sealed class WithBorisInfantryBody : WithInfantryBody
	{
		readonly BorisAirstrike guidance;
		bool wasGuiding;
		public WithBorisInfantryBody(ActorInitializer init, WithBorisInfantryBodyInfo info) : base(init, info)
		{ guidance = init.Self.Trait<BorisAirstrike>(); }
		protected override void Tick(Actor self)
		{
			if (guidance.IsGuiding)
			{
				if (!wasGuiding)
					DefaultAnimation.PlayRepeating(NormalizeInfantrySequence(self, "shoot-flare"));
				state = AnimationState.Attacking;
				wasGuiding = true;
				return;
			}
			if (wasGuiding) PlayStandAnimation(self);
			wasGuiding = false;
			base.Tick(self);
		}
		protected override void Attacking(Actor self, Armament a, Barrel barrel)
		{
			if (a.Info.Name != "secondary" || !guidance.IsGuiding) base.Attacking(self, a, barrel);
		}
		protected override bool AllowIdleAnimation(Actor self) => !guidance.IsGuiding && base.AllowIdleAnimation(self);
	}
}
