using System.Linq;
using OpenRA.Network;

namespace OpenRA
{
	public static class SkirmishHeroUnlockPolicy
	{
		public const string OptionId = "skirmish-heroes";
		public const string EliteProductionOptionId = "elite-production";
		public static bool IsLocalSkirmishOption(string id) => id == OptionId || id == EliteProductionOptionId;
		public const string Prerequisite = "skirmish-heroes-enabled";

		public static bool Enabled(Session.Global settings) => settings != null &&
			settings.Skirmish && !settings.Multiplayer && !settings.Dedicated &&
			settings.OptionOrDefault(OptionId, "False") == "True";

		// Earlier saves and replays use a permanent grant. Only a newly started
		// local match opts into seeding the existing per-player switch instead.
		const string ElitePresetId = "skirmish-elite-preset-v1";

		public static bool EliteProductionSelected(Session.Global settings) => settings != null &&
			settings.Skirmish && !settings.Multiplayer && !settings.Dedicated &&
			settings.OptionOrDefault(EliteProductionOptionId, false);

		public static bool EliteProductionEnabled(Session.Global settings) =>
			EliteProductionSelected(settings) && !settings.OptionOrDefault(ElitePresetId, false);

		public static bool HasElitePreset(Session.Global settings) =>
			EliteProductionSelected(settings) && settings.OptionOrDefault(ElitePresetId, false);

		public static void PrepareElitePreset(Session lobby)
		{
			if (!MultiplayerCheatPolicy.AllowsCheats(lobby) || !EliteProductionSelected(lobby.GlobalSettings) ||
				lobby.NonBotPlayers.Count() != 1)
				return;

			lobby.GlobalSettings.LobbyOptions[ElitePresetId] =
				new Session.LobbyOptionState { Value = "True", PreferredValue = "True", IsLocked = true };
		}

		public static void NormalizeScope(Session.Global settings, bool skirmish)
		{
			settings.Skirmish = skirmish;
			foreach (var id in new[] { OptionId, EliteProductionOptionId })
				if (!skirmish && settings.LobbyOptions.TryGetValue(id, out var state))
					Configure(state, false, false, false);
		}

		public static void Configure(Session.LobbyOptionState state, bool skirmish, bool savedDefault, bool firstMap)
		{
			if (!skirmish)
			{
				state.Value = state.PreferredValue = "False";
				state.IsLocked = true;
			}
			else if (firstMap && !state.IsLocked)
				state.Value = state.PreferredValue = savedDefault ? "True" : "False";
		}
	}
}
