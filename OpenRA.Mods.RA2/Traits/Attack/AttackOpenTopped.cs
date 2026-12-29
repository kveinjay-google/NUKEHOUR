#region Copyright & License Information
/*
 * Copyright 2015- OpenRA.Mods.RA2 Developers (see AUTHORS)
 * This file is a part of a third-party plugin for OpenRA, which is
 * free software. It is made available to you under the terms of the
 * GNU General Public License as published by the Free Software
 * Foundation. For more information, see COPYING.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Activities;
using OpenRA.Graphics;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Implements the YR OpenTopped logic where transported actors used separate firing offsets, ignoring facing."
		+ "Compatible with both `Cargo`/`Passengers` or `Garrionable`/`Garrisoners` logic.")]
	public class AttackOpenToppedInfo : AttackFollowInfo, IRulesetLoaded
	{
		[FieldLoader.Require]
		[Desc("Fire port offsets in local coordinates.")]
		public readonly WVec[] PortOffsets = null;

		[Desc("Weapons to use only when a passenger has no dedicated armament matching Armaments.")]
		public readonly string[] FallbackArmaments = Array.Empty<string>();

		[Desc("Advance until all eligible passenger weapons are in range, and crush eligible ground targets.")]
		public readonly bool AdvanceWithPassengers = false;

		public override object Create(ActorInitializer init) { return new AttackOpenTopped(init.Self, this); }
		public override void RulesetLoaded(Ruleset rules, ActorInfo ai)
		{
			if (PortOffsets.Length == 0)
				throw new YamlException("PortOffsets must have at least one entry.");

			base.RulesetLoaded(rules, ai);
		}
	}

	public class AttackOpenTopped : AttackFollow, INotifyGarrisonerEntered, INotifyGarrisonerExited, IRender, INotifyPassengerEntered, INotifyPassengerExited
	{
		public new readonly AttackOpenToppedInfo Info;
		readonly Lazy<BodyOrientation> coords;
		readonly List<Actor> actors;
		readonly List<Armament> armaments;
		readonly HashSet<(AnimationWithOffset Animation, string Sequence)> muzzles;
		readonly Dictionary<Actor, IFacing> paxFacing;
		readonly Dictionary<Actor, Turreted[]> paxTurrets;
		readonly Dictionary<Actor, IPositionable> paxPos;
		readonly Dictionary<Actor, RenderSprites> paxRender;

		public AttackOpenTopped(Actor self, AttackOpenToppedInfo info)
			: base(self, info)
		{
			Info = info;
			coords = Exts.Lazy(() => self.Trait<BodyOrientation>());
			actors = new List<Actor>();
			armaments = new List<Armament>();
			muzzles = new HashSet<(AnimationWithOffset Animation, string Sequence)>();
			paxFacing = new Dictionary<Actor, IFacing>();
			paxTurrets = new Dictionary<Actor, Turreted[]>();
			paxPos = new Dictionary<Actor, IPositionable>();
			paxRender = new Dictionary<Actor, RenderSprites>();
		}

		protected override Func<IEnumerable<Armament>> InitializeGetArmaments(Actor self)
		{
			return () => armaments;
		}

		void OnActorEntered(Actor self, Actor enterer)
		{
			actors.Add(enterer);
			paxFacing.Add(enterer, enterer.Trait<IFacing>());
			paxTurrets.Add(enterer, enterer.TraitsImplementing<Turreted>().ToArray());
			paxPos.Add(enterer, enterer.Trait<IPositionable>());
			paxRender.Add(enterer, enterer.Trait<RenderSprites>());
			var passengerArmaments = enterer.TraitsImplementing<Armament>().ToArray();
			var names = passengerArmaments.Any(a => Info.Armaments.Contains(a.Info.Name)) ? Info.Armaments : Info.FallbackArmaments;
			foreach (var armament in passengerArmaments.Where(a =>
				names.Contains(a.Info.Name) &&
				(!enterer.Info.HasTraitInfo<BorisAirstrikeInfo>() || a.Info.Name == "primary")))
			{
				armament.AttackController = self;
				armaments.Add(armament);
			}
		}

		void OnActorExited(Actor self, Actor exiter)
		{
			actors.Remove(exiter);
			paxFacing.Remove(exiter);
			paxTurrets.Remove(exiter);
			paxPos.Remove(exiter);
			paxRender.Remove(exiter);
			foreach (var armament in armaments.Where(a => a.Actor == exiter && a.AttackController == self))
				armament.AttackController = null;
			armaments.RemoveAll(a => a.Actor == exiter);
		}

		void INotifyGarrisonerEntered.OnGarrisonerEntered(Actor self, Actor garrisoner)
		{
			OnActorEntered(self, garrisoner);
		}

		void INotifyGarrisonerExited.OnGarrisonerExited(Actor self, Actor garrisoner)
		{
			OnActorExited(self, garrisoner);
		}

		void INotifyPassengerEntered.OnPassengerEntered(Actor self, Actor passenger)
		{
			OnActorEntered(self, passenger);
		}

		void INotifyPassengerExited.OnPassengerExited(Actor self, Actor passenger)
		{
			OnActorExited(self, passenger);
		}

		WVec SelectFirePort(Actor firer)
		{
			var passengerIndex = actors.IndexOf(firer);
			if (passengerIndex == -1)
				return new WVec(0, 0, 0);

			var portIndex = passengerIndex % Info.PortOffsets.Length;

			return Info.PortOffsets[portIndex];
		}

		WVec PortOffset(Actor self, WVec offset)
		{
			var bodyOrientation = coords.Value.QuantizeOrientation(self.Orientation);
			return coords.Value.LocalToWorld(offset.Rotate(bodyOrientation));
		}

		public override WDist GetApproachRange(in Target target)
		{
			if (!Info.AdvanceWithPassengers || IsTraitDisabled)
				return base.GetApproachRange(target);

			var range = WDist.MaxValue;
			foreach (var armament in Armaments)
			{
				if (armament.IsTraitDisabled || armament.IsTraitPaused ||
					!armament.Weapon.IsValidAgainst(target, armament.Actor.World, armament.Actor))
					continue;

				// Rear/side ports must also be in range regardless of the hull's facing.
				var clearance = SelectFirePort(armament.Actor).HorizontalLength;
				var usable = new WDist(Math.Max(1, armament.MaxRange().Length - clearance));
				if (usable < range)
					range = usable;
			}

			return range == WDist.MaxValue ? base.GetApproachRange(target) : range;
		}

		bool ShouldCrushTarget(Actor self, in Target target)
		{
			if (!Info.AdvanceWithPassengers || IsTraitDisabled || IsTraitPaused || target.Type != TargetType.Actor ||
				!target.Actor.IsAtGroundLevel() || self.Owner.IsAlliedWith(target.Actor.Owner))
				return false;

			var victim = target.Actor;
			var mobile = self.TraitOrDefault<Mobile>();
			return mobile != null && mobile.CanInteractWithGroundLayer(self) &&
				victim.TraitsImplementing<ICrushable>().Any(c =>
					c.CrushableBy(victim, self, mobile.Info.LocomotorInfo.Crushes));
		}

		protected override Activity GetCrushApproach(Actor self, in Target target) =>
			ShouldCrushTarget(self, target) ? new CrushApproach(self, target, this) : null;

		// Follow a live target instead of driving to a stale cell after it dies, moves or disappears.
		sealed class CrushApproach : MoveAdjacentTo
		{
			readonly AttackOpenTopped attack;

			public CrushApproach(Actor self, in Target target, AttackOpenTopped attack)
				: base(self, target)
			{
				this.attack = attack;
			}

			protected override bool ShouldStop(Actor self) => !attack.ShouldCrushTarget(self, Target);

			protected override (bool AlreadyAtDestination, List<CPos> Path) CalculatePathToTarget(Actor self, BlockedByActor check)
			{
				if (!attack.ShouldCrushTarget(self, Target))
					return (true, PathFinder.NoPath);

				var cell = Target.Actor.Location;
				if (self.Location == cell)
					return (true, PathFinder.NoPath);

				return (false, Mobile.PathFinder.FindPathToTargetCells(self, self.Location, new[] { cell }, check));
			}
		}

		public override void DoAttack(Actor self, in Target target)
		{
			if (!CanAttack(self, target))
				return;

			var pos = self.CenterPosition;
			var targetedPosition = GetTargetPosition(pos, target);
			var targetYaw = (targetedPosition - pos).Yaw;

			foreach (var a in Armaments)
			{
				if (a.IsTraitDisabled)
					continue;

				var port = SelectFirePort(a.Actor);

				paxPos[a.Actor].SetCenterPosition(a.Actor, pos + PortOffset(self, port));

				var muzzleFacing = targetYaw;
				var turret = paxTurrets[a.Actor].FirstOrDefault(t => t.Name == a.Info.Turret);
				if (turret != null)
					turret.FaceTarget(a.Actor, target);
				else
					paxFacing[a.Actor].Facing = muzzleFacing;

				if (!a.CheckFire(a.Actor, facing, target))
					continue;

				if (a.Info.MuzzleSequence != null)
				{
					// Muzzle facing is fixed once the firing starts
					var muzzleAnim = new Animation(self.World, paxRender[a.Actor].GetImage(a.Actor), () => targetYaw);
					var sequence = a.Info.MuzzleSequence;
					var palette = a.Info.MuzzlePalette;

					var muzzleFlash = new AnimationWithOffset(muzzleAnim,
						() => PortOffset(self, port),
						() => false,
						p => RenderUtils.ZOffsetFromCenter(self, p, 1024));

					var pair = (muzzleFlash, palette);
					muzzles.Add(pair);
					muzzleAnim.PlayThen(sequence, () => muzzles.Remove(pair));
				}

				foreach (var npa in self.TraitsImplementing<INotifyAttack>())
					npa.Attacking(self, target, a, null);
			}
		}

		IEnumerable<IRenderable> IRender.Render(Actor self, WorldRenderer wr)
		{
			// Display muzzle flashes
			foreach (var m in muzzles)
				foreach (var r in m.Animation.Render(self, wr.Palette(m.Sequence)))
					yield return r;
		}

		IEnumerable<Rectangle> IRender.ScreenBounds(Actor self, WorldRenderer wr)
		{
			// Muzzle flashes don't contribute to actor bounds
			yield break;
		}

		protected override void Tick(Actor self)
		{
			base.Tick(self);

			// Cargo actors are removed from the world and therefore do not receive
			// their normal trait ticks. Keep their weapons reloading while installed.
			foreach (var a in armaments)
				if (!a.Actor.IsInWorld)
					((ITick)a).Tick(a.Actor);

			// Take a copy so that Tick() can remove animations
			foreach (var m in muzzles.ToArray())
				m.Animation.Animation.Tick();
		}
	}
}
