using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Mods.Common.Traits;
using OpenRA.Network;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[TraitLocation(SystemActors.World)]
	public sealed class Ra2CrateRulesInfo : TraitInfo, ILobbyOptions
	{
		public readonly bool Locked = false;
		public readonly bool Visible = true;

		IEnumerable<LobbyOption> ILobbyOptions.LobbyOptions(MapPreview map)
		{
			yield return new LobbyBooleanOption(map, "crate-purchase", "crate-purchase-option.label",
				"crate-purchase-option.description", Visible, 29, true, Locked);
			yield return new LobbyOption(map, "crate-rate", "crate-rate.label", "crate-rate.description", Visible, 32,
				new Dictionary<string, string>
				{
					["off"] = "crate-rate.off", ["slow"] = "crate-rate.slow", ["normal"] = "crate-rate.normal",
					["fast"] = "crate-rate.fast", ["very-fast"] = "crate-rate.very-fast"
				}, "normal", Locked);
			for (var i = 0; i < Ra2CrateRules.RewardTypes.Length; i++)
			{
				var type = Ra2CrateRules.RewardTypes[i];
				yield return new LobbyBooleanOption(map, "crate-reward-" + type,
					"crate-rewards." + type, "crate-rewards.description", Visible, 31 + i, true, Locked);
			}
		}

		public override object Create(ActorInitializer init) => new Ra2CrateRules(init.World.LobbyInfo.GlobalSettings);
	}

	// Only serialized match options affect simulation; no client settings or asset checks.
	public sealed class Ra2CrateRules : ICrateRuleModifier
	{
		public static readonly string[] RewardTypes = { "cash", "unit", "veteran", "firepower", "armor", "speed", "heal", "reveal", "superweapon" };
		readonly HashSet<string> rewards;
		readonly string rate;
		public readonly bool Enabled;
		readonly bool purchaseEnabled;
		public bool CanPurchase => purchaseEnabled && Enabled && rewards.Count > 0;

		public Ra2CrateRules(Session.Global settings)
		{
			purchaseEnabled = settings.OptionOrDefault("crate-purchase", true);
			rate = settings.OptionOrDefault("crate-rate", "normal");
			Enabled = settings.OptionOrDefault("crates", true);
			rewards = new HashSet<string>(RewardTypes.Where(t => settings.OptionOrDefault("crate-reward-" + t, true)));
		}

		public static int Interval(int original, string speed)
		{
			var ticks = Math.Max(1, original);
			return speed switch
			{
				"off" => 0,
				"slow" => (int)Math.Min(int.MaxValue, (long)ticks * 2),
				"fast" => Math.Max(1, ticks / 2),
				"very-fast" => Math.Max(1, ticks / 4),
				_ => ticks
			};
		}

		public int ModifySpawnInterval(int original) => Enabled && rewards.Count > 0 ? Interval(original, rate) : 0;
		public bool AllowsReward(string type) => string.IsNullOrEmpty(type) ||
			type is Ra2ScriptedCrateActionInfo.Cloak or Ra2ScriptedCrateActionInfo.Explosion or Ra2ScriptedCrateActionInfo.Napalm or Ra2ScriptedCrateActionInfo.Gas or Ra2ScriptedCrateActionInfo.Darkness or Ra2ScriptedCrateActionInfo.Invulnerability or Ra2ScriptedCrateActionInfo.IonStorm or Ra2ScriptedCrateActionInfo.Pod or Ra2ScriptedCrateActionInfo.Ore or Ra2ScriptedCrateActionInfo.Icbm ||
			rewards.Contains(type);
	}
}
