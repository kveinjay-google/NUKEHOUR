// Copyright (c) The OpenRA Developers and Contributors. GPL-3.0-or-later.
using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Activities;
using OpenRA.Graphics;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Warheads;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Owns Boris's guided MiG flight, its targeting presentation and recharge.")]
	public sealed class BorisAirstrikeInfo : TraitInfo
	{
		public readonly string TargetCondition = "boris-designated";
		public override object Create(ActorInitializer init) => new BorisAirstrike(init.Self, this);
	}
	public sealed class BorisAirstrike : ITick, IRender, INotifyKilled, INotifyRemovedFromWorld, INotifyOwnerChanged, ISync
	{
		readonly Actor self;
		readonly Player originalOwner;
		readonly BorisAirstrikeInfo info;
		readonly BorisAirstrikeState state = new();
		[Sync] Target target;
		[Sync] public int AircraftCount => state.Aircraft;
		[Sync] public int RechargeTicks => state.Cooldown;
		Activity activity;
		int lastGuidanceTick = int.MinValue;
		Actor tinted;
		ExternalCondition tintCondition;
		int tintToken = Actor.InvalidConditionToken;
		[Sync] bool guiding;
		public BorisAirstrike(Actor self, BorisAirstrikeInfo info)
		{ this.self = self; this.info = info; originalOwner = self.Owner; }
		public Target GuidedTarget => IsGuiding ? target : Target.Invalid;
		public bool IsGuiding => guiding && !self.IsDead && self.IsInWorld && self.Owner == originalOwner &&
			activity != null && activity.State == ActivityState.Active && self.World.WorldTick - lastGuidanceTick <= 1 &&
			target.Type == TargetType.Actor && target.IsValidFor(self) &&
			self.Owner.RelationshipWith(target.Actor.Owner) == PlayerRelationship.Enemy;
		public void Guide(in Target newTarget, Activity currentActivity, SendAirstrikeWarhead strike)
		{
			if (newTarget.Type != TargetType.Actor || !strike.IsValidAgainst(newTarget.Actor, self))
				return;
			var changed = !guiding || target.Type != TargetType.Actor || target.Actor != newTarget.Actor;
			if (changed) ClearTint();
			target = newTarget; activity = currentActivity; lastGuidanceTick = self.World.WorldTick; guiding = true;
			if (changed)
			{
				tinted = target.Actor;
				tintCondition = tinted.TraitsImplementing<ExternalCondition>().FirstOrDefault(c => c.Info.Condition == info.TargetCondition);
				tintToken = tintCondition?.GrantCondition(tinted, self) ?? Actor.InvalidConditionToken;
			}
			var experience = self.TraitOrDefault<GainsExperience>();
			var elite = experience != null && experience.Level == experience.MaxLevel;
			var count = state.TryLaunch(elite);
			if (count > 0)
			{
				strike.SpawnFlight(self, target, this, count);
				self.PlayVoice("AirstrikeIncoming");
			}
		}
		public void AircraftLeft() => state.AircraftLeft();
		void ITick.Tick(Actor actor)
		{
			state.Tick();
			if (guiding && !IsGuiding) Abort();
		}
		void ClearTint()
		{
			if (tinted != null && !tinted.Disposed && tintToken != Actor.InvalidConditionToken)
				tintCondition?.TryRevokeCondition(tinted, self, tintToken);
			tinted = null; tintCondition = null; tintToken = Actor.InvalidConditionToken;
		}
		void Abort()
		{
			if (guiding && state.Aircraft > 0) self.PlayVoice("AirstrikeAbort");
			guiding = false; activity = null; target = Target.Invalid; ClearTint();
		}
		void INotifyKilled.Killed(Actor actor, AttackInfo e) => Abort();
		void INotifyRemovedFromWorld.RemovedFromWorld(Actor actor) => Abort();
		void INotifyOwnerChanged.OnOwnerChanged(Actor actor, Player oldOwner, Player newOwner) => Abort();
		IEnumerable<Rectangle> IRender.ScreenBounds(Actor actor, WorldRenderer wr)
		{
			if (!IsGuiding) yield break;
			var a = wr.ScreenPxPosition(self.CenterPosition + new WVec(0, 0, 768));
			var b = wr.ScreenPxPosition(target.CenterPosition);
			yield return Rectangle.FromLTRB(Math.Min(a.X, b.X) - 4, Math.Min(a.Y, b.Y) - 4,
				Math.Max(a.X, b.X) + 4, Math.Max(a.Y, b.Y) + 4);
		}
		IEnumerable<IRenderable> IRender.Render(Actor actor, WorldRenderer wr)
		{
			if (!IsGuiding || wr.World.FogObscures(self.CenterPosition) || wr.World.FogObscures(target.CenterPosition)) yield break;
			var source = self.CenterPosition + new WVec(0, 0, 768);
			var end = target.CenterPosition;
			var pulse = 190 + (self.World.WorldTick % 32 < 16 ? self.World.WorldTick % 16 : 15 - self.World.WorldTick % 16) * 4;
			var color = Color.FromArgb(255, pulse, 0, 0);
			yield return new BeamRenderable(source, 2047, end - source, BeamRenderableShape.Cylindrical, new WDist(12), color);
			yield return new BeamRenderable(end - new WVec(0, 0, 20), 2048, new WVec(0, 0, 40), BeamRenderableShape.Cylindrical, new WDist(44), color);
		}
	}
}
