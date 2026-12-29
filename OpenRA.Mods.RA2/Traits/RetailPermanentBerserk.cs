#region Copyright & License Information
/*
 * Copyright 2015- OpenRA.Mods.AS Developers (see AUTHORS)
 * This file is a part of a third-party plugin for OpenRA, which is
 * free software. It is made available to you under the terms of the
 * GNU General Public License as published by the Free Software
 * Foundation. For more information, see COPYING.
 */
#endregion

using System.Linq;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Allows retail scenario triggers to permanently change infantry targeting.")]
	public sealed class RetailPermanentBerserkInfo : TraitInfo
	{
		public override object Create(ActorInitializer init) => new RetailPermanentBerserk();
	}

	public sealed class RetailPermanentBerserk : INotifyIdle, ISync
	{
		[Sync(IosHashMethod = nameof(HashActive))]
		bool active;

		public void Activate() => active = true;

		void INotifyIdle.TickIdle(Actor self)
		{
			if (!active || !self.IsIdle)
				return;

			foreach (var attack in self.TraitsImplementing<AttackBase>())
			{
				if (attack.IsTraitDisabled || attack.IsTraitPaused)
					continue;

				foreach (var candidate in self.World.FindActorsInCircle(self.CenterPosition, attack.GetMaximumRange())
					.Where(actor => actor != self && actor.IsTargetableBy(self) && actor.CanBeViewedByPlayer(self.Owner))
					.OrderBy(actor => (actor.CenterPosition - self.CenterPosition).LengthSquared)
					.ThenBy(actor => actor.ActorID))
				{
					var target = Target.FromActor(candidate);
					if (!attack.ChooseArmamentsForTarget(target, true).Any(armament =>
						!armament.IsTraitPaused && target.IsInRange(self.CenterPosition, armament.MaxRange()) &&
						!target.IsInRange(self.CenterPosition, armament.Weapon.MinRange)))
						continue;

					attack.AttackTarget(target, AttackSource.AutoTarget, false, false, forceAttack: true);
					return;
				}
			}
		}

		static int HashActive(object trait) => Sync.HashBool(((RetailPermanentBerserk)trait).active);
	}
}
