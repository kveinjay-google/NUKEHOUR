using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenRA.GameRules;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[TraitLocation(SystemActors.World)]
	public sealed class PeaceTimeInfo : TraitInfo<PeaceTime>, ILobbyOptions
	{
		IEnumerable<LobbyOption> ILobbyOptions.LobbyOptions(MapPreview map)
		{
			if (map.Visibility.HasFlag(MapVisibility.MissionSelector))
				yield break;

			var values = Enumerable.Range(0, 61).ToDictionary(m => m.ToStringInvariant(),
				m => m == 0 ? FluentProvider.GetMessage("match-options-off") :
					FluentProvider.GetMessage("match-options-minutes", "minutes", m));
			yield return new LobbyOption(map, PeaceTime.OptionId, "match-options-peace", null,
				true, 2, values, "0", false);
		}
	}

	// No mutable timer state. Saved simulation ticks and lobby settings fully determine peace.
	public sealed class PeaceTime : ITick
	{
		public const string OptionId = "peace-time";
		public static bool ValidCustomMinutes(string value) =>
			int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var minutes) && minutes >= 1 && minutes <= 60;

		public static int DurationTicks(string value, int timestep) =>
			ValidCustomMinutes(value) && timestep > 0 ? int.Parse(value, CultureInfo.InvariantCulture) * 60000 / timestep : 0;

		public static int Remaining(World world) => world.Type != WorldType.Regular ||
			world.WorldActor.TraitOrDefault<PeaceTime>() == null ? 0 :
			Math.Max(0, DurationTicks(world.LobbyInfo.GlobalSettings.OptionOrDefault(OptionId, "0"), world.Timestep) - world.WorldTick);

		public static bool Blocks(Actor attacker, Player victim) => attacker != null && victim != null &&
			attacker.Owner != victim && !attacker.Owner.NonCombatant && !victim.NonCombatant && Remaining(attacker.World) > 0;

		public static bool BlocksDamage(Actor attacker, Actor victim, int damage) => damage > 0 && Blocks(attacker, victim.Owner);

		public static bool BlocksWeapon(Actor attacker, Player victim, WeaponInfo weapon)
		{
			if (!Blocks(attacker, victim))
				return false;
			var damage = weapon.Warheads.OfType<DamageWarhead>();
			return !damage.Any(w => w.Damage < 0) || damage.Any(w => w.Damage > 0);
		}

		void ITick.Tick(Actor self)
		{
			var duration = DurationTicks(self.World.LobbyInfo.GlobalSettings.OptionOrDefault(OptionId, "0"), self.World.Timestep);
			if (duration <= 0 || self.World.WorldTick != duration || self.World.IsLoadingGameSave)
				return;
			TextNotificationsManager.AddSystemLine(FluentProvider.GetMessage("match-options-peace-ended"));
			Game.Sound.PlayNotification(self.World.Map.Rules, self.World.LocalPlayer, "Sounds", "ChatLine", null);
		}
	}
}
