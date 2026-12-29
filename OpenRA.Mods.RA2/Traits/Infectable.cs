#region Copyright & License Information
/*
 * Copyright 2007-2020 The OpenRA Developers (see AUTHORS)
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using System.Collections.Generic;
using OpenRA.Graphics;
using OpenRA.Mods.Cnc.Graphics;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;
using Util = OpenRA.Mods.Common.Util;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Handle infection by infector units.")]
	public class InfectableInfo : ConditionalTraitInfo, Requires<HealthInfo>
	{
		[Desc("Damage types that removes the infector.")]
		public readonly BitSet<DamageType> RemoveInfectorDamageTypes = default;

		[Desc("Damage types that kills the infector.")]
		public readonly BitSet<DamageType> KillInfectorDamageTypes = default;

		[GrantedConditionReference]
		[Desc("The condition to grant to self while infected by any actor.")]
		public readonly string InfectedCondition = null;

		[GrantedConditionReference]
		[Desc("Condition granted when being infected by another actor.")]
		public readonly string BeingInfectedCondition = null;

		[Desc("Conditions to grant when infected by specified actors.",
			"A dictionary of [actor id]: [condition].")]
		public readonly Dictionary<string, string> InfectedByConditions = new();

		[GrantedConditionReference]
		public IEnumerable<string> LinterConditions { get { return InfectedByConditions.Values; } }

		public override object Create(ActorInitializer init) { return new Infectable(init.Self, this); }
	}

	public class Infectable : ConditionalTrait<InfectableInfo>, ISync, ITick, INotifyCreated, INotifyDamage, INotifyKilled, IRemoveInfector, IRenderModifier
	{
		readonly Health health;

		public Actor Infector;
		public AttackInfect AttackInfect;

		public int[] FirepowerMultipliers = Array.Empty<int>();

		[Sync(IosHashMethod = nameof(HashTicks))]
		public int Ticks;

		int beingInfectedToken = Actor.InvalidConditionToken;
		Actor enteringInfector;
		int infectedToken = Actor.InvalidConditionToken;
		int infectedByToken = Actor.InvalidConditionToken;

		public Infectable(Actor self, InfectableInfo info)
			: base(info)
		{
			health = self.Trait<Health>();
		}

		public bool TryStartInfecting(Actor self, Actor infector)
		{
			if (infector != null && enteringInfector == infector)
				return true;

			if (infector != null && enteringInfector == null)
			{
				enteringInfector = infector;

				if (beingInfectedToken == Actor.InvalidConditionToken && !string.IsNullOrEmpty(Info.BeingInfectedCondition))
					beingInfectedToken = self.GrantCondition(Info.BeingInfectedCondition);

				return true;
			}

			return false;
		}

		public void GrantCondition(Actor self)
		{
			if (infectedToken == Actor.InvalidConditionToken && !string.IsNullOrEmpty(Info.InfectedCondition))
				infectedToken = self.GrantCondition(Info.InfectedCondition);

			if (Info.InfectedByConditions.TryGetValue(Infector.Info.Name, out var infectedByCondition))
				infectedByToken = self.GrantCondition(infectedByCondition);
		}

		public void RevokeCondition(Actor self, Actor infector = null)
		{
			if (infector != null)
			{
				if (enteringInfector == infector)
				{
					enteringInfector = null;

					if (beingInfectedToken != Actor.InvalidConditionToken)
						beingInfectedToken = self.RevokeCondition(beingInfectedToken);
				}
			}
			else
			{
				if (infectedToken != Actor.InvalidConditionToken)
					infectedToken = self.RevokeCondition(infectedToken);

				if (infectedByToken != Actor.InvalidConditionToken)
					infectedByToken = self.RevokeCondition(infectedByToken);
			}
		}

		void ClearInfector(Actor self)
		{
			RevokeCondition(self);
			Infector = null;
			AttackInfect = null;
			Ticks = 0;
			FirepowerMultipliers = Array.Empty<int>();
		}

		void RemoveInfector(Actor self, bool kill, AttackInfo info)
		{
			// Detach immediately: multiple repair hits in one frame must not queue
			// the same drone twice, or leave one last damage/render tick behind.
			var infector = Infector;
			ClearInfector(self);
			if (infector == null || infector.IsDead || infector.Disposed)
				return;

			var positionable = infector.TraitOrDefault<IPositionable>();
			positionable?.SetPosition(infector, self.CenterPosition);

			self.World.AddFrameEndTask(w =>
			{
				if (infector.IsDead || infector.Disposed)
					return;

				if (!infector.IsInWorld)
					w.Add(infector);

				if (kill)
				{
					if (info != null)
						infector.Kill(info.Attacker, info.Damage.DamageTypes);
					else
						infector.Kill(self);
				}
				else
					infector.QueueActivity(false, new Nudge(infector));
			});
		}

		void INotifyDamage.Damaged(Actor self, AttackInfo e)
		{
			if (Infector != null)
			{
				if (e.Damage.DamageTypes.Overlaps(Info.KillInfectorDamageTypes))
					RemoveInfector(self, true, e);
				else if (e.Damage.DamageTypes.Overlaps(Info.RemoveInfectorDamageTypes))
					RemoveInfector(self, false, e);
			}
		}

		void INotifyKilled.Killed(Actor self, AttackInfo e)
		{
			if (Infector != null)
			{
				var info = AttackInfect.InfectInfo;
				var kill = !info.SurviveHostDamageTypes.Overlaps(e.Damage.DamageTypes);
				RemoveInfector(self, kill, e);
			}
		}

		void ITick.Tick(Actor self)
		{
			if (Infector != null && (Infector.IsDead || Infector.Disposed))
				ClearInfector(self);

			if (!self.IsDead && !IsTraitDisabled && Infector != null && --Ticks < 0)
			{
				var info = AttackInfect.InfectInfo;
				var damage = Util.ApplyPercentageModifiers(info.Damage, FirepowerMultipliers);
				health.InflictDamage(self, Infector, new Damage(damage, info.DamageTypes), false);

				Ticks = Infector != null ? info.DamageInterval : 0;
			}
		}

		IEnumerable<IRenderable> IRenderModifier.ModifyRender(Actor self, WorldRenderer wr, IEnumerable<IRenderable> renderables)
		{
			if (IsTraitDisabled || self.IsDead || Infector == null || Infector.IsDead || Infector.Disposed)
				return renderables;

			// Retail Parasite has Rocker=yes. Derive a small visual roll/pitch from
			// the existing damage clock: no RNG, cached state or gameplay orientation.
			var phase = new WAngle((Ticks % 8) * 128);
			var rotation = new WRot(new WAngle(16 * phase.Sin() / 1024),
				new WAngle(8 * phase.Cos() / 1024), WAngle.Zero);
			return RockModels(renderables, rotation);
		}

		static IEnumerable<IRenderable> RockModels(IEnumerable<IRenderable> renderables, WRot rotation)
		{
			foreach (var renderable in renderables)
				yield return renderable is ModelRenderable model ? model.WithRotation(rotation) : renderable;
		}

		IEnumerable<Rectangle> IRenderModifier.ModifyScreenBounds(Actor self, WorldRenderer wr, IEnumerable<Rectangle> bounds)
		{
			return bounds;
		}

		void IRemoveInfector.RemoveInfector(Actor self, bool kill, AttackInfo e)
		{
			RemoveInfector(self, kill, e);
		}

		static int HashTicks(object trait) => ((Infectable)trait).Ticks;
	}
}
