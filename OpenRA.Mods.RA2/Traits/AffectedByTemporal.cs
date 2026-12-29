#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Activities;
using OpenRA.GameRules;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Allows this actor to be frozen and erased by temporal weapons.")]
	public sealed class AffectedByTemporalInfo : ConditionalTraitInfo, Requires<IHealthInfo>
	{
		[GrantedConditionReference]
		[Desc("Condition granted while temporal erasure is in progress.")]
		public readonly string Condition = null;

		[Desc("Fixed temporal damage required to erase the actor. Use -1 to derive it from maximum health.")]
		public readonly int EraseDamage = -1;

		[Desc("Percentage of maximum health required when EraseDamage is -1.")]
		public readonly int EraseDamageMultiplier = 1000;

		[Desc("Damage types used for kill attribution, objectives, and death-effect filtering.")]
		public readonly BitSet<DamageType> EraseDamageTypes = new("Temporal");

		[Desc("Sounds played when temporal erasure completes.")]
		public readonly string[] EraseSounds = Array.Empty<string>();

		[Desc("Allow the erase sound through shroud and fog.")]
		public readonly bool AudibleThroughFog = false;

		[Desc("Erase sound volume.")]
		public readonly float SoundVolume = 1f;

		[Desc("Display temporal erasure progress in the selection bars.")]
		public readonly bool ShowSelectionBar = true;

		[Desc("Color of the temporal erasure selection bar.")]
		public readonly Color SelectionBarColor = Color.White;

		public override object Create(ActorInitializer init) { return new AffectedByTemporal(init, this); }
	}

	public sealed class AffectedByTemporal : ConditionalTrait<AffectedByTemporalInfo>, ITick, ISelectionBar, IAttackDisabled
	{
		readonly Actor self;
		readonly int requiredDamage;

		[Sync(IosHashMethod = nameof(HashTemporalDamage))]
		int temporalDamage;

		readonly Dictionary<Actor, Channel> channels = new();
		int nextChannelToken;
		int conditionToken = Actor.InvalidConditionToken;
		Actor lastDamager;
		BitSet<DamageType> eraseDamageTypes;

		sealed class Channel
		{
			public Actor Source;
			public Actor Controller;
			public Armament Armament;
			public Player SourceOwner;
			public Player Owner;
			public Player TargetOwner;
			public WPos Origin;
			public int Generation;
			public int Damage;
			public int Token;
			public Activity Activity;
			public WeaponInfo Weapon;
			public BitSet<DamageType> DamageTypes;
		}

		public bool IsFrozen => !IsTraitDisabled && !self.IsDead && channels.Count > 0;
		bool IAttackDisabled.AttackDisabled => IsFrozen;

		public AffectedByTemporal(ActorInitializer init, AffectedByTemporalInfo info)
			: base(info)
		{
			self = init.Self;
			var health = self.Info.TraitInfo<IHealthInfo>();
			var healthScaledDamage = (long)health.MaxHP * Math.Max(0, info.EraseDamageMultiplier) / 100;
			requiredDamage = info.EraseDamage >= 0 ? Math.Max(1, info.EraseDamage) :
				(int)Math.Clamp(healthScaledDamage, 1, int.MaxValue);
		}

		// Temporal Damage is a per-tick channel strength, not a conventional hit.
		public void AddDamage(int damage, Actor damager, BitSet<DamageType> damageTypes, WeaponInfo weapon = null)
		{
			if (IsTraitDisabled || damage <= 0 || self.IsDead || self.Disposed || damager == null || damager.IsDead)
				return;

			// Interrupt outgoing channels immediately, including simultaneous temporal attacks.
			self.CancelActivity();
			var armament = weapon == null ? null : damager.TraitsImplementing<Armament>().FirstOrDefault(a => a.Weapon == weapon);
			var controller = armament?.AttackController ?? damager;
			nextChannelToken = nextChannelToken == int.MaxValue ? 1 : nextChannelToken + 1;
			channels[damager] = new Channel
			{
				Source = damager, SourceOwner = damager.Owner, Controller = controller, Armament = armament,
				Owner = controller.Owner, TargetOwner = self.Owner, Origin = controller.CenterPosition,
				Generation = controller.Generation, Damage = damage, Token = nextChannelToken,
				Activity = controller.CurrentActivity?.ActivitiesImplementing<Attack>()
					.FirstOrDefault(a => a.State == ActivityState.Active || a.State == ActivityState.Queued) ?? controller.CurrentActivity,
				Weapon = weapon,
				DamageTypes = damageTypes.IsEmpty ? Info.EraseDamageTypes : damageTypes,
			};

			if (conditionToken == Actor.InvalidConditionToken && !string.IsNullOrEmpty(Info.Condition))
				conditionToken = self.GrantCondition(Info.Condition);
		}

		bool ChannelIsActive(Channel channel)
		{
			var source = channel.Controller;
			if (channel.Source.IsDead || channel.Source.Owner != channel.SourceOwner ||
				(channel.Armament?.AttackController ?? channel.Source) != source ||
				channel.Source.TraitsImplementing<IAttackDisabled>().Any(t => t.AttackDisabled))
				return false;

			if (source.IsDead || !source.IsInWorld || source.Owner != channel.Owner || self.Owner != channel.TargetOwner ||
				source.Generation != channel.Generation || source.CenterPosition != channel.Origin ||
				source.TraitsImplementing<IAttackDisabled>().Any(t => t.AttackDisabled))
				return false;

			var target = Target.FromActor(self);
			if (channel.Weapon != null && !channel.Source.TraitsImplementing<Armament>().Any(a =>
				!a.IsTraitDisabled && !a.IsTraitPaused && a.Weapon == channel.Weapon &&
				target.IsInRange(source.CenterPosition, a.MaxRange()) &&
				(a.Weapon.MinRange == WDist.Zero || !target.IsInRange(source.CenterPosition, a.Weapon.MinRange))))
				return false;

			if (channel.Activity != null && channel.Activity.State != ActivityState.Active && channel.Activity.State != ActivityState.Queued)
				return false;

			if (channel.Activity is Attack)
				return channel.Activity.GetTargets(source).Any(t => t.Type == TargetType.Actor && t.Actor == self);

			// Turrets may fire opportunistically without an activity.
			return source.TraitsImplementing<AttackFollow>().Any(a =>
			{
				if (a.IsTraitDisabled || a.IsTraitPaused)
					return false;

				var effectiveTarget = a.RequestedTarget.IsValidFor(source) ? a.RequestedTarget : a.OpportunityTarget;
				return effectiveTarget.Type == TargetType.Actor && effectiveTarget.Actor == self;
			});
		}

		public int ChannelTokenFor(Actor source)
			=> source != null && channels.TryGetValue(source, out var channel) ? channel.Token : 0;

		public bool ChannelActive(Actor source, int token)
			=> IsFrozen && source != null && channels.TryGetValue(source, out var channel) &&
				channel.Token == token && ChannelIsActive(channel);

		void ITick.Tick(Actor self)
		{
			if (self.IsDead || channels.Count == 0)
				return;

			long damage = 0;
			foreach (var channel in channels.Values.ToArray())
			{
				if (!ChannelIsActive(channel))
				{
					channels.Remove(channel.Source);
					continue;
				}

				damage += channel.Damage;
				lastDamager = channel.Source;
				eraseDamageTypes = channel.DamageTypes;
			}

			if (channels.Count == 0)
			{
				// LetGo in the retail game discards all erasure progress and restores
				// the target's normal behavior immediately, without changing its HP.
				temporalDamage = 0;
				lastDamager = null;
				RevokeCondition();
				return;
			}

			self.CancelActivity();
			temporalDamage = (int)Math.Min(requiredDamage, temporalDamage + damage);
			if (temporalDamage < requiredDamage)
				return;

			// Preserve statistics/objective attribution without conventional death effects.
			self.Kill(lastDamager, eraseDamageTypes);
			PlayEraseSound();
		}

		void PlayEraseSound()
		{
			if (Info.EraseSounds.Length == 0)
				return;

			var position = self.CenterPosition;
			if (!Info.AudibleThroughFog && (self.World.ShroudObscures(position) || self.World.FogObscures(position)))
				return;

			Game.Sound.Play(SoundType.World, Info.EraseSounds.Random(self.World.LocalRandom), position, Info.SoundVolume);
		}

		void RevokeCondition()
		{
			if (conditionToken != Actor.InvalidConditionToken)
				conditionToken = self.RevokeCondition(conditionToken);
		}

		float ISelectionBar.GetValue()
		{
			if (!Info.ShowSelectionBar || temporalDamage <= 0)
				return 0;

			return Math.Clamp((float)temporalDamage / requiredDamage, 0f, 1f);
		}

		bool ISelectionBar.DisplayWhenEmpty => false;

		Color ISelectionBar.GetColor() { return Info.SelectionBarColor; }

		protected override void TraitDisabled(Actor self)
		{
			temporalDamage = 0;
			channels.Clear();
			lastDamager = null;
			RevokeCondition();
		}

		static int HashTemporalDamage(object trait) => ((AffectedByTemporal)trait).temporalDamage;
	}
}
