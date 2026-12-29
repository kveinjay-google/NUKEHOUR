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

using System.Linq;
using OpenRA.GameRules;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Network;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	public static class FriendlyFirePolicy
	{
		public static bool ProtectAllies(Session session, bool enabledForMod) => session != null && enabledForMod &&
			!MultiplayerCheatPolicy.AllowsCheats(session) && !session.GlobalSettings.OptionOrDefault("friendlyfire", false);

		public static bool BlocksDamage(bool protectedMatch, bool differentOwners, PlayerRelationship relationship, int damage) =>
			protectedMatch && differentOwners && relationship == PlayerRelationship.Ally && damage > 0;

		static bool Protected(Actor attacker, Player victim) => attacker != null && victim != null &&
			attacker.Owner != victim && attacker.Owner.RelationshipWith(victim) == PlayerRelationship.Ally &&
			attacker.World.Type == WorldType.Regular &&
			(attacker.World.WorldActor.TraitOrDefault<MapOptions>()?.ProtectAllies ?? false);

		public static bool BlocksDamage(Actor attacker, Actor victim, int damage) =>
			attacker != null && BlocksDamage(Protected(attacker, victim.Owner), attacker.Owner != victim.Owner,
				attacker.Owner.RelationshipWith(victim.Owner), damage);

		public static bool BlocksWeapon(Actor attacker, Player victim, WeaponInfo weapon)
		{
			if (!Protected(attacker, victim))
				return false;
			// Healing weapons still target teammates. Mixed damage/healing weapons are not exempt.
			var damages = weapon.Warheads.OfType<DamageWarhead>();
			return !damages.Any(w => w.Damage < 0) || damages.Any(w => w.Damage > 0);
		}
	}
}
