#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version.
 */
#endregion

using System;
using System.Collections.Generic;

namespace OpenRA.Mods.RA2.Missions
{
	/// <summary>Localized subtitles for retail campaign speech cues that otherwise play without text.</summary>
	public static class RetailCampaignSpeechText
	{
		static readonly IReadOnlyDictionary<string, string> AlliedFirstMissionSubtitles =
			new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
			{
				["EVA_NewObjectiveReceived"] = "retail-speech-allied-01-new-objective",
				["Mis_A1_EvaProtectStatue"] = "retail-speech-allied-01-protect-statue",
				["Mis_A1_EvaReachFort"] = "retail-speech-allied-01-reach-fort",
				["Mis_A1_EvaControlFort"] = "retail-speech-allied-01-control-fort",
				["EVA_EstablishBattlefieldControl"] = "retail-speech-allied-01-establish-control",
				["EVA_BattlefieldControlOnline"] = "retail-speech-allied-01-control-online",
				["EVA_ReinforcementsHaveArrived"] = "retail-speech-allied-01-reinforcements",
				["EVA_PrimaryObjectiveAchieved"] = "retail-speech-allied-01-objective-achieved",
				["EVA_CriticalStrucureLost"] = "retail-speech-allied-01-critical-structure-lost",
				["Mis_A1_EvaTanyaDeath"] = "retail-speech-allied-01-tanya-lost",
				["Mis_A1_EvaBridgeDestroyed"] = "retail-speech-allied-01-bridge-destroyed",
				["Mis_A1_EvaRepairBridge"] = "retail-speech-allied-01-repair-bridge",
				["Mis_A1_EvaUrbanWarning"] = "retail-speech-allied-01-urban-warning",
				["Mis_A1_EvaBarrelWarning"] = "retail-speech-allied-01-barrel-warning",
				["Mis_A5_AllSoldier3"] = "retail-speech-allied-01-hidden-infantry",
				["Unit_Eva_Engineer"] = "retail-speech-allied-01-engineer-ready",
			};

		static readonly IReadOnlyDictionary<string, string> SovietFirstMissionSubtitles =
			new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
			{
				["Mis_S1_SofiaRepairBridge"] = "retail-mission-sov1b",
				["Mis_S1_SofiaUrbanHint"] = "retail-mission-sov1c",
				["Mis_S1_SofiaBuildPower"] = "retail-mission-sov1e",
				["Mis_S1_SofiaDestroyPentagon"] = "retail-mission-sov01a",
				["Mis_S1_SofiaCrushPentagon"] = "retail-mission-sov01a",
				["Mis_S1_SofiaAirportHint1"] = "retail-mission-sov1g",
				["Mis_S1_SofiaAirportHint2"] = "retail-mission-sov1g",
				["Mis_S1_SofiaReinforcements"] = "campaign-guidance-reinforcements",
			};

		// These are actionable guidance summaries, not verbatim dialogue transcripts.
		// Keys are scoped to the actual mission so a reused retail voice cue cannot
		// inject another mission's instructions. Real map text owns persistent goals.
		static readonly IReadOnlyDictionary<string, string> ExpansionGuidance =
			new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
			{
				["yr-allied-01|Mis_xA1_TanyaSwimHint"] = "retail-mission-alcatraz",
				["yr-allied-03|Mis_xA3_EvaNeedPower"] = "campaign-guidance-restore-power",
				["yr-allied-03|Mis_xA3_EvaSnipersComing"] = "retail-mission-warnsnpe",
				["yr-allied-04|Mis_xA4_EvaDestroyYuriBase"] = "retail-mission-destroyyuri04a",
				["yr-allied-04|Mis_xA4_EvaCaptureDerricks"] = "retail-mission-derrickhint",
				["yr-allied-05|Mis_xA5_EvaAirportHint"] = "retail-mission-lax",
				["yr-allied-06|Mis_xA6_CarvilleBuildDefense"] = "retail-mission-all6obj1",
				["yr-soviet-01|Mis_xS1_ZofiaNavalAttack"] = "retail-mission-sov1obj1",
				["yr-soviet-01|Mis_xS1_ZofiaCapTimeMachine"] = "retail-mission-sov1obj2",
				["yr-soviet-01|Mis_xS1_ZofiaSaveTimeMach"] = "retail-mission-sov1obj5",
				["yr-soviet-01|Mis_xS1_ZofiaDoNotKillPower"] = "retail-mission-attack3",
				["yr-soviet-01|Mis_xS1_ZofiaSovietBase"] = "retail-mission-sov1obj6",
				["yr-soviet-02|Mis_xS2_ZofiaChronosphere"] = "retail-mission-sov2obj2",
				["yr-soviet-03|Mis_xS3_ZofiaAmbushBeReady"] = "retail-mission-wrnambsh",
				["yr-soviet-03|Mis_xS3_ZofiaLookOutForSniper"] = "retail-mission-warnsnpe",
				["yr-soviet-04|Mis_xS4_ZofiaRomanovCaptured"] = "retail-mission-recoverromanov",
				["yr-soviet-04|Mis_xS4_ZofiaSafeToEvac"] = "retail-mission-takeromanov",
				["yr-allied-01|Mis_xA1_EvaMorePower"] = "retail-mission-getpower",
				["yr-allied-02|Mis_xA2_EvaGrindersGone"] = "retail-mission-yuribase",
				["yr-allied-03|Mis_xA3_EvaDestroyNuke"] = "retail-mission-killnuke",
				["yr-allied-04|Mis_xA4_EvaRescueEinstein"] = "retail-mission-rescueeinstein",
				["yr-allied-05|Mis_xA5_EvaGarrison"] = "campaign-guidance-garrison",
				["yr-allied-06|Mis_xA6_CarvilleProtectParl"] = "retail-mission-all6obj1",
				["yr-allied-07|Mis_xA7_EvaBuildUpQuickly"] = "mission-yr-allied-07-initial-task",
				["yr-soviet-01|Mis_xS1_ZofiaEngineersForPower"] = "retail-mission-hintpowr",
				["yr-soviet-02|Mis_xS2_ZofiaBriefing01"] = "mission-yr-soviet-02-initial-task",
				["yr-soviet-03|Mis_xS3_ZofiaBriefing01"] = "mission-yr-soviet-03-initial-task",
				["yr-soviet-04|Mis_xS4_ZofiaGetRomanovToAirport"] = "retail-mission-takeromanov",
				["yr-soviet-05|Mis_xS5_ZofiaBriefing01"] = "mission-yr-soviet-05-initial-task",
				["yr-soviet-06|Mis_xS6_ZofiaGoToTheEast"] = "campaign-guidance-lunar-east",
				["yr-soviet-07|Mis_xS7_ZofiaAllianceWarning"] = "retail-mission-combowarn02",
				["yr-soviet-07|Mis_xS7_ZofiaBackDoorNotice"] = "retail-mission-yrfortressbackdoor",
			};

		// Subtitles include warnings, status announcements and acknowledgements.
		// Only explicit instructions may replace the persistent objective panel.
		public static string CurrentTaskAfterSpeech(string mission, string cue, string current, string subtitle)
		{
			if (string.IsNullOrWhiteSpace(subtitle) || string.IsNullOrWhiteSpace(cue))
				return current;

			var instruction = mission?.Equals("allied-01", StringComparison.OrdinalIgnoreCase) == true
				? cue.Trim().Equals("Mis_A1_EvaReachFort", StringComparison.OrdinalIgnoreCase) ||
					cue.Trim().Equals("Mis_A1_EvaRepairBridge", StringComparison.OrdinalIgnoreCase)
				: mission?.Equals("soviet-01", StringComparison.OrdinalIgnoreCase) == true &&
					(cue.Trim().Equals("Mis_S1_SofiaRepairBridge", StringComparison.OrdinalIgnoreCase) ||
					cue.Trim().Equals("Mis_S1_SofiaBuildPower", StringComparison.OrdinalIgnoreCase) ||
					cue.Trim().Equals("Mis_S1_SofiaDestroyPentagon", StringComparison.OrdinalIgnoreCase) ||
					cue.Trim().Equals("Mis_S1_SofiaCrushPentagon", StringComparison.OrdinalIgnoreCase));
			return instruction ? subtitle : current;
		}

		public static string MessageId(string mission, string cue)
		{
			if (string.IsNullOrWhiteSpace(cue))
				return null;
			if ((mission?.StartsWith("yr-allied-", StringComparison.OrdinalIgnoreCase) == true ||
				mission?.StartsWith("yr-soviet-", StringComparison.OrdinalIgnoreCase) == true) &&
				cue.Trim().Equals("EVA_ReinforcementsHaveArrived", StringComparison.OrdinalIgnoreCase))
				return "campaign-reinforcements-arrived";
			if (ExpansionGuidance.TryGetValue(mission + "|" + cue.Trim(), out var guidance))
				return guidance;
			var subtitles = mission?.Equals("allied-01", StringComparison.OrdinalIgnoreCase) == true
				? AlliedFirstMissionSubtitles : mission?.Equals("soviet-01", StringComparison.OrdinalIgnoreCase) == true
					? SovietFirstMissionSubtitles : null;
			return subtitles != null && subtitles.TryGetValue(cue.Trim(), out var messageId) ? messageId : null;
		}
	}
}
