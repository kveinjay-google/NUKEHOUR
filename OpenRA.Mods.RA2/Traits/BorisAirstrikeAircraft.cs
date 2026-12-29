// Copyright (c) The OpenRA Developers and Contributors. GPL-3.0-or-later.
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	// Fire only after this tick's guidance/abort state has been applied.
	public sealed class BorisAttackBomberInfo : AttackBomberInfo, Requires<BorisAirstrikeAircraftInfo> { }

	[Desc("Keeps a scripted MiG tied to its living laser designator until it leaves.")]
	public sealed class BorisAirstrikeAircraftInfo : TraitInfo, Requires<AircraftInfo>
	{
		[GrantedConditionReference] public readonly string GuidanceCondition = "airstrike-guided";
		public override object Create(ActorInitializer init) => new BorisAirstrikeAircraft(this);
	}
	public sealed class BorisAirstrikeAircraft : ITick, INotifyKilled, INotifyRemovedFromWorld
	{
		readonly BorisAirstrikeAircraftInfo info;
		BorisAirstrike controller;
		Actor assignedTarget;
		WPos exit;
		int condition = Actor.InvalidConditionToken;
		bool leaving, reported;
		public BorisAirstrikeAircraft(BorisAirstrikeAircraftInfo info) { this.info = info; }
		public void Bind(BorisAirstrike controller, WPos exit) { this.controller = controller; this.exit = exit; }
		void ITick.Tick(Actor self)
		{
			if (controller == null || self.IsDead) return;
			var target = controller.GuidedTarget;
			var canAttack = target.Type == TargetType.Actor && self.Trait<AmmoPool>().HasAmmo;
			if (!canAttack)
			{
				if (condition != Actor.InvalidConditionToken) condition = self.RevokeCondition(condition);
				if (!leaving)
				{
					self.CancelActivity();
					self.QueueActivity(new Fly(self, Target.FromPos(exit)));
					self.QueueActivity(new RemoveSelf());
					leaving = true; assignedTarget = null;
				}
				return;
			}
			if (condition == Actor.InvalidConditionToken) condition = self.GrantCondition(info.GuidanceCondition);
			if (assignedTarget != target.Actor || leaving)
			{
				assignedTarget = target.Actor; leaving = false;
				self.Trait<AttackBomber>().SetTarget(target.CenterPosition);
				self.CancelActivity();
				var altitude = self.Info.TraitInfo<AircraftInfo>().CruiseAltitude.Length;
				self.QueueActivity(new Fly(self, Target.FromPos(target.CenterPosition + new WVec(0, 0, altitude))));
				self.QueueActivity(new Fly(self, Target.FromPos(exit)));
				self.QueueActivity(new RemoveSelf());
			}
		}
		void Departed()
		{
			if (reported) return;
			reported = true; controller?.AircraftLeft();
		}
		void INotifyKilled.Killed(Actor self, AttackInfo e) => Departed();
		void INotifyRemovedFromWorld.RemovedFromWorld(Actor self) => Departed();
	}
}
