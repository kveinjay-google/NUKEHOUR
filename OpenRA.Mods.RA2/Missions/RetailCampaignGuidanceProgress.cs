using System;

namespace OpenRA.Mods.RA2.Missions
{
	// Presentation only. Retail timed subtitles can arrive after the player
	// has already completed their objectives; never rewind the task panel.
	public sealed class RetailCampaignGuidanceProgress
	{
		int stage;
		bool romanovCaptured;

		public bool ShowsHollywoodGrinderProgress(string mission)
			=> stage == 1 && string.Equals(mission, "yr-allied-02", StringComparison.OrdinalIgnoreCase);

		// null: ordinary subtitle; empty: known objective already superseded.
		public string Observe(string mission, string cue)
		{
			if (string.Equals(mission, "yr-allied-01", StringComparison.OrdinalIgnoreCase))
				return ObserveExpansionFirstMission(cue);
			if (string.Equals(mission, "yr-allied-02", StringComparison.OrdinalIgnoreCase))
				return ObserveHollywoodAndVain(cue);
			if (string.Equals(mission, "yr-allied-03", StringComparison.OrdinalIgnoreCase))
				return ObservePowerPlay(cue);
			if (string.Equals(mission, "yr-allied-04", StringComparison.OrdinalIgnoreCase))
				return ObserveTombRaided(cue);
			if (string.Equals(mission, "yr-allied-05", StringComparison.OrdinalIgnoreCase))
				return ObserveCloningFacility(cue);
			if (string.Equals(mission, "yr-allied-06", StringComparison.OrdinalIgnoreCase))
				return ObserveTrickOrTreaty(cue);
			if (string.Equals(mission, "yr-allied-07", StringComparison.OrdinalIgnoreCase))
				return ObserveAntarctica(cue);
			if (string.Equals(mission, "yr-soviet-01", StringComparison.OrdinalIgnoreCase))
				return ObserveExpansionSovietFirstMission(cue);
			if (string.Equals(mission, "yr-soviet-02", StringComparison.OrdinalIgnoreCase))
				return ObserveDejaVu(cue);
			if (string.Equals(mission, "yr-soviet-03", StringComparison.OrdinalIgnoreCase))
				return ObserveBrainWash(cue);
			if (string.Equals(mission, "yr-soviet-04", StringComparison.OrdinalIgnoreCase))
				return ObserveRomanov(cue);
			if (string.Equals(mission, "yr-soviet-05", StringComparison.OrdinalIgnoreCase))
				return ObserveEscapeVelocity(cue);
			if (string.Equals(mission, "yr-soviet-06", StringComparison.OrdinalIgnoreCase))
				return ObserveLunarLanding(cue);
			if (!string.Equals(mission, "allied-01", StringComparison.OrdinalIgnoreCase))
				return null;

			var next = cue?.Trim().ToUpperInvariant() switch
			{
				"MISSION:ALL01A" => 1,
				"MISSION:ALL01B" or "MISSION:OBJECTIVE1" or "MIS_A1_EVAREACHFORT" => 2,
				"MISSION:ALL01H" or "MIS_A1_EVACONTROLFORT" => 3,
				_ => 0
			};
			if (next == 0) return null;
			if (next <= stage) return "";
			stage = next;
			return next == 1 ? "MISSION:ALL01A" : next == 2 ? "MISSION:ALL01B" : "MISSION:ALL01H";
		}
		string ObserveExpansionFirstMission(string cue)
		{
			var next = cue?.Trim().ToUpperInvariant() switch
			{
				"MISSION:GETPOWER" or "MIS_XA1_EVAMOREPOWER" => 1,
				"MISSION:OBJECTIVE1" => 2,
				"TRIGGER:0A8E0E9C" => 3,
				"TRIGGER:087C0D5C" or "TRIGGER:087C0E4C" or "TRIGGER:087C0F3C" => 4,
				"MISSION:ALCATRAZ" or "MIS_XA1_TANYASWIMHINT" => 5,
				"TRIGGER:089B82BC" => 6,
				_ => 0
			};
			if (next == 0) return null;
			if (next <= stage) return "";
			stage = next;
			return next switch
			{
				1 => "MISSION:GetPower",
				2 => "MISSION:YRTimeTravel",
				3 => "MISSION:YRDefendTimeMachine",
				4 => "MISSION:YRDefendTimeMachineArmor",
				5 => "MISSION:Alcatraz",
				_ => "MISSION:YRCarrierBackup"
			};
		}

		string ObserveHollywoodAndVain(string cue)
		{
			var (next, objective) = cue?.Trim().ToUpperInvariant() switch
			{
				"TRIGGER:043842DC" or "MISSION:GRINDERS" => (1, "MISSION:Grinders"),
				"MIS_XA2_EVAGRINDERSGONE" or "MISSION:YURIBASE" => (2, "MISSION:YuriBase"),
				_ => (0, null)
			};
			if (next == 0) return null;
			if (next <= stage) return "";
			stage = next;
			return objective;
		}

		string ObserveRomanov(string cue)
		{
			var key = cue?.Trim().ToUpperInvariant();
			switch (key)
			{
				case "TRIGGER:09135C9C":
					if (romanovCaptured) return "";
					romanovCaptured = true;
					return "MISSION:RecoverRomanov";
				case "TRIGGER:091357DC":
					if (!romanovCaptured) return "";
					romanovCaptured = false;
					stage = Math.Max(stage, 2);
					return stage == 3 ? "MISSION:TakeRomanov" : "MISSION:DestroyYuri04S";
				case "MISSION:RECOVERROMANOV":
					return "";
			}

			var next = key switch
			{
				"MISSION:FINDROMANOV" => (1, "MISSION:FindRomanov"),
				"MISSION:DESTROYYURI04S" => (2, "MISSION:DestroyYuri04S"),
				"TRIGGER:0682762C" or "MISSION:TAKEROMANOV" => (3, "MISSION:TakeRomanov"),
				_ => (0, null)
			};
			var objective = Advance(next);
			return romanovCaptured && objective != null ? "" : objective;
		}

		string ObservePowerPlay(string cue)
			=> Advance(cue?.Trim().ToUpperInvariant() switch
			{
				"MISSION:KILLNUKE" or "MIS_XA3_EVADESTROYNUKE" => (1, "MISSION:KillNuke"),
				_ => (0, null)
			});

		string ObserveTombRaided(string cue)
			=> Advance(cue?.Trim().ToUpperInvariant() switch
			{
				"MISSION:RESCUEEINSTEIN" => (1, "MISSION:RescueEinstein"),
				"TRIGGER:08A2A46C" or "TRIGGER:09EFDF3C" or "MISSION:DESTROYYURI04A" => (2, "MISSION:DestroyYuri04A"),
				_ => (0, null)
			});

		string ObserveCloningFacility(string cue)
			=> Advance(cue?.Trim().ToUpperInvariant() switch
			{
				"MISSION:DESTROYCLONING" => (1, "MISSION:DestroyCloning"),
				"MISSION:DESTROYYURI05A" => (2, "MISSION:DestroyYuri05A"),
				_ => (0, null)
			});

		string ObserveAntarctica(string cue)
			=> Advance(cue?.Trim().ToUpperInvariant() switch
			{
				"MISSION:RADAR" => (1, "MISSION:Radar"),
				"MISSION:KILLPD" => (2, "MISSION:KillPD"),
				"MISSION:STOPYURI" => (3, "MISSION:StopYuri"),
				_ => (0, null)
			});

		string Advance((int Stage, string Objective) next)
		{
			if (next.Stage == 0) return null;
			if (next.Stage <= stage) return "";
			stage = next.Stage;
			return next.Objective;
		}

		string ObserveTrickOrTreaty(string cue)
		{
			var (next, objective) = cue?.Trim().ToUpperInvariant() switch
			{
				"MISSION:ALL6OBJ1" => (1, "MISSION:All6Obj1"),
				"MISSION:ALL6OBJ2" or "MISSION:KILLYURI" => (2, "MISSION:YRParliamentCounterattack"),
				_ => (0, null)
			};
			if (next == 0) return null;
			if (next <= stage) return "";
			stage = next;
			return objective;
		}

		string ObserveExpansionSovietFirstMission(string cue)
		{
			var (next, objective) = cue?.Trim().ToUpperInvariant() switch
			{
				"MISSION:SOV1OBJ1" or "MIS_XS1_ZOFIANAVALATTACK" => (1, "MISSION:Sov1Obj1"),
				"TRIGGER:0B752F3C" or "MISSION:SOV1OBJ2" or "MISSION:SOV1OBJ2A" or "MIS_XS1_ZOFIACAPTIMEMACHINE" => (2, "MISSION:Sov1Obj2"),
				"MISSION:SOV1OBJ3" or "MIS_XS1_ZOFIAENGINEERSFORPOWER" => (3, "MISSION:Sov1Obj3"),
				"TRIGGER:0BDE024C" or "MISSION:SOV1OBJ5" => (4, "MISSION:Sov1Obj5"),
				"MISSION:SOV1OBJ4" or "MISSION:SOV1OBJ6" or "MIS_XS1_ZOFIASOVIETBASE" => (5, "MISSION:Sov1Obj4"),
				"MISSION:SOV1OBJ7" => (6, "MISSION:Sov1Obj7"),
				_ => (0, null)
			};
			if (next == 0) return null;
			if (next <= stage) return "";
			stage = next;
			return objective;
		}

		string ObserveDejaVu(string cue)
		{
			var (next, objective) = cue?.Trim().ToUpperInvariant() switch
			{
				"MISSION:SOV2OBJ1" => (1, "MISSION:Sov2Obj1"),
				"MISSION:SOV2OBJ2" => (2, "MISSION:Sov2Obj2"),
				_ => (0, null)
			};
			if (next == 0) return null;
			if (next <= stage) return "";
			stage = next;
			return objective;
		}

		string ObserveBrainWash(string cue)
		{
			var (next, objective) = cue?.Trim().ToUpperInvariant() switch
			{
				"MISSION:SOV3OBJ1" => (1, "MISSION:Sov3Obj1"),
				"MISSION:SOV3OBJ2" => (2, "MISSION:Sov3Obj2"),
				"MISSION:SOV3OBJ3" => (3, "MISSION:Sov3Obj3"),
				_ => (0, null)
			};
			if (next == 0) return null;
			if (next <= stage) return "";
			stage = next;
			return objective;
		}

		string ObserveEscapeVelocity(string cue)
			=> Advance(cue?.Trim().ToUpperInvariant() switch
			{
				"MISSION:SOV5OBJ1" => (1, "MISSION:Sov5Obj1"),
				"MISSION:SOV5OBJ2" => (2, "MISSION:Sov5Obj2"),
				"MISSION:SOV5OBJ3" => (3, "MISSION:Sov5Obj3"),
				_ => (0, null)
			});

		string ObserveLunarLanding(string cue)
		{
			var (next, objective) = cue?.Trim().ToUpperInvariant() switch
			{
				"MISSION:BUILDBASE" => (1, "MISSION:BuildBase"),
				"MIS_XS6_ZOFIAGOTOTHEEAST" => (2, "MISSION:YRLunarEast"),
				"MISSION:DESTROYLUNARCOMMAND" => (3, "MISSION:DestroyLunarCommand"),
				"MISSION:DESTROYYURI06S" => (4, "MISSION:DestroyYuri06S"),
				_ => (0, null)
			};
			if (next == 0) return null;
			if (next <= stage) return "";
			stage = next;
			return objective;
		}
	}
}
