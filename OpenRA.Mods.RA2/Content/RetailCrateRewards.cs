using System;
using System.Globalization;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.RA2.Traits;

namespace OpenRA.Mods.RA2.Content
{
	internal static class RetailCrateRewards
	{
		public static string FromId(byte rewardId)
		{
			return rewardId switch
			{
				0 or 6 => "cash",
				1 => "unit",
				2 => "heal",
				3 => Ra2ScriptedCrateActionInfo.Cloak,
				4 => Ra2ScriptedCrateActionInfo.Explosion,
				5 => Ra2ScriptedCrateActionInfo.Napalm,
				7 => Ra2ScriptedCrateActionInfo.Darkness,
				8 => "reveal",
				9 => "armor",
				10 => "speed",
				11 => "firepower",
				12 => Ra2ScriptedCrateActionInfo.Icbm,
				13 => Ra2ScriptedCrateActionInfo.Invulnerability,
				14 => "veteran",
				15 => Ra2ScriptedCrateActionInfo.IonStorm,
				16 => Ra2ScriptedCrateActionInfo.Gas,
				17 => Ra2ScriptedCrateActionInfo.Ore,
				18 => Ra2ScriptedCrateActionInfo.Pod,
				_ => null,
			};
		}

		static readonly string[] RewardNames =
		{
			"Money", "Unit", "HealBase", "Cloak", "Explosion", "Napalm", "Squad", "Darkness", "Reveal",
			"Armor", "Speed", "Firepower", "ICBM", "Invulnerability", "Veteran", "IonStorm", "Gas", "Tiberium", "Pod",
		};

		static string Rule(IniFile map, IniFile retail, string key, string fallback)
		{
			var original = retail?.GetSection("CrateRules", true).GetValue(key, fallback) ?? fallback;
			return map.GetSection("CrateRules", true).GetValue(key, original).Split(';', 2)[0].Trim();
		}

		public static int CampaignCash(IniFile map, IniFile retail) =>
			int.TryParse(Rule(map, retail, "SoloCrateMoney", "5000"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var amount) ? amount : 5000;

		public static string CampaignSpawnReward(IniFile map, IniFile retail, bool water)
		{
			var overlay = water ? Rule(map, retail, "WaterCrateImg", "WCRATE") : Rule(map, retail, "WoodCrateImg", "CRATE");
			return CampaignOverlayReward(map, retail, overlay, 0);
		}

		public static string CampaignOverlayReward(IniFile map, IniFile retail, string overlay, byte rewardId)
		{
			if (rewardId != 0)
				return FromId(rewardId);

			var reward = "Money";
			if (overlay.Equals(Rule(map, retail, "CrateImg", "CRATE"), StringComparison.OrdinalIgnoreCase))
				reward = Rule(map, retail, "SilverCrate", "HealBase");
			if (overlay.Equals(Rule(map, retail, "WoodCrateImg", "CRATE"), StringComparison.OrdinalIgnoreCase))
				reward = Rule(map, retail, "WoodCrate", "Money");
			if (overlay.Equals(Rule(map, retail, "WaterCrateImg", "WCRATE"), StringComparison.OrdinalIgnoreCase))
				reward = Rule(map, retail, "WaterCrate", "Money");

			var id = Array.FindIndex(RewardNames, name => name.Equals(reward, StringComparison.OrdinalIgnoreCase));
			return FromId(id < 0 ? (byte)0 : (byte)id);
		}
	}
}
