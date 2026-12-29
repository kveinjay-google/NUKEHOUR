#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is
 * made available under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version.
 */
#endregion

using System;
using System.IO;
using System.Linq;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common;
using OpenRA.Network;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	public sealed partial class RetailCampaignRuntime
	{
		// Explicit local test fixture. It supplies objective actions and accelerates
		// defense timers; it is not evidence of an unassisted combat playthrough.
		readonly bool sovietFlowAuditRequested = Environment.GetEnvironmentVariable("OPENRA_RA2_SOVIET_FLOW_AUDIT") == "true";
		int sovietFlowStage;
		int sovietFlowStarted;
		Actor sovietTowerWitness;
		Actor sovietTowerCharger;
		int sovietTowerWitnessHealth;
		int sovietTowerTestStarted;
		bool sovietTowerHit;
		static bool SovietFlowAuditAllowed(string mission, bool requested, bool replay, Session session)
			=> requested && mission.StartsWith("soviet-", StringComparison.Ordinal) && !replay &&
				MultiplayerCheatPolicy.AllowsCheats(session) && session.NonBotClients.Count() == 1;
		bool SovietFlowAudit => world != null && SovietFlowAuditAllowed(info.Mission, sovietFlowAuditRequested, world.IsReplay, world.LobbyInfo);

		void TickSovietFlowAudit()
		{
			if (!SovietFlowAudit || inputLocked || ticks < 50 || resolved)
				return;
			if (sovietFlowStarted == 0)
			{
				sovietFlowStarted = ticks;
				foreach (var bot in world.Players.Where(p => p != player).SelectMany(p => p.PlayerActor.TraitsImplementing<ModularBot>()))
					bot.IsEnabled = false;
				Log.Write("debug", $"Soviet objective-chain fixture started: {info.Mission}; control=available; combat=controlled; timers=accelerated.");
			}

			if (ticks % 250 == 0)
				Log.Write("debug", $"Soviet flow waiting: {info.Mission}; stage={sovietFlowStage}; tick={ticks}; timer={globalTimerTicks}; plans={baseConstruction.Count}.");
			if (info.Mission == "soviet-09" && sovietFlowStage > 0 && ticks % 250 == 0)
			{
				var capture = triggers["0873BB5C"];
				Log.Write("debug", $"Soviet mind-control wait: enabled={capture.Enabled}; destroyed={capture.Destroyed}; " +
					string.Join(",", capture.Actors.Select(a => $"{a.Info.Name}/{a.Owner.InternalName}/live={IsLive(a)}/master={(a.Disposed ? "disposed" : a.TraitOrDefault<MindControllable>()?.Master?.Owner.InternalName)}")));
			}
			if (ticks % 25 != 0)
				return;
			// Preserve buildings and objective actors while removing ordinary attack waves.
			if (info.Mission is "soviet-03" or "soviet-04" or "soviet-07")
				foreach (var actor in world.Actors.Where(a => HasLocation(a) && !IsBuilding(a) &&
					player.RelationshipWith(a.Owner) == PlayerRelationship.Enemy &&
					(a.Info.HasTraitInfo<MobileInfo>() || a.Info.HasTraitInfo<AircraftInfo>())).ToArray())
					actor.Kill(actor);

			switch (info.Mission)
			{
				case "soviet-01" when sovietFlowStage == 0:
					for (var i = 131; i <= 134; i++) AuditDestroyType("BuildingTypes", i);
					sovietFlowStage++;
					break;
				case "soviet-02":
					AuditDestroyHouse("0"); AuditDestroyHouse("3"); sovietFlowStage = 1;
					break;
				case "soviet-03":
					if (sovietFlowStage == 0) { AuditCapture("09AC9C20"); sovietFlowStage++; }
					else if (sovietFlowStage == 1 && globalTimerRunning && globalTimerTicks > 0)
					{
						if (!world.Actors.Any(a => IsLive(a) && a.Owner == player && a.Info.Name == "napsis"))
							break;
						Log.Write("debug", "Soviet flow checkpoint: soviet-03; beacon constructed and handed to player; defense timer started.");
						globalTimerTicks = 1; sovietFlowStage++;
					}
					break;
				case "soviet-04":
					ticks += SecondsToTicks(30);
					if (globalTimerRunning) globalTimerTicks = Math.Max(0, globalTimerTicks - SecondsToTicks(30));
					AuditDestroyHouse("15"); sovietFlowStage = 1;
					break;
				case "soviet-05":
					if (sovietFlowStage == 0)
					{
						var state = triggers["0897D490"];
						var mover = world.Actors.FirstOrDefault(a => IsLive(a) && a.Owner == ResolvePlayer("20") && a.TraitOrDefault<Mobile>() != null);
						if (mover == null || state.Cells.Count == 0) throw new InvalidDataException("Soviet 05 has no provided unit/cell for the tower approach.");
						mover.Trait<Mobile>().SetPosition(mover, state.Cells.First());
						sovietFlowStage++;
					}
					else if (sovietFlowStage == 1 && firedTriggers.Contains("0AD6A15C"))
						StartTowerWeaponAudit();
					else if (sovietFlowStage == 2)
					{
						var tower = AuditAttachedActor("0AD6A15C");
						Log.Write("debug", $"Soviet tower diagnostic: tower={tower.Owner.InternalName}/{tower.CurrentActivity?.GetType().Name}; " +
							$"paused={tower.Trait<AttackOmni>().IsTraitPaused}; relation={tower.Owner.RelationshipWith(sovietTowerWitness.Owner)}; " +
							$"witness={sovietTowerWitness.Info.Name}@{sovietTowerWitness.Location}/dead={sovietTowerWitness.IsDead}; " +
							$"charger={sovietTowerCharger.Location}/{sovietTowerCharger.CurrentActivity?.GetType().Name}/dead={sovietTowerCharger.IsDead}.");
						if (sovietTowerHit && (sovietTowerWitness.IsDead || sovietTowerWitness.Trait<IHealth>().HP < sovietTowerWitnessHealth))
						{
							Log.Write("debug", "Soviet flow checkpoint: soviet-05; energized tower damaged a live enemy.");
							sovietFlowStage = 3;
						}
						else if (ticks - sovietTowerTestStarted > 250)
							throw new InvalidDataException("Energized Eiffel Tower did not attack its in-range enemy.");
					}
					if (sovietFlowStage == 3) AuditDestroyHouse("14", unitsOnly: true);
					break;
				case "soviet-06":
					AuditDestroyHouse("14", navalOnly: true); AuditDestroyHouse("15", navalOnly: true); sovietFlowStage = 1;
					break;
				case "soviet-07":
					ticks += SecondsToTicks(30);
					if (globalTimerRunning) globalTimerTicks = Math.Max(0, globalTimerTicks - SecondsToTicks(30));
					AuditDestroyHouse("14", unitsOnly: true); sovietFlowStage = 1;
					break;
				case "soviet-08" when sovietFlowStage == 0:
					AuditCapture("0C214B00"); sovietFlowStage++;
					break;
				case "soviet-09" when sovietFlowStage == 0:
					AuditCapture("08FD2CDC");
					AuditCapture("09C480C0");
					sovietFlowStage++;
					break;
				case "soviet-09" when sovietFlowStage == 1:
					if (!firedTriggers.Contains("08FD2CDC") || !firedTriggers.Contains("09C480C0"))
						break;
					if (new[] { "08FD2CDC", "09C480C0", "07F3773C" }.Any(key => AuditAttachedActor(key).Owner != player))
						throw new InvalidDataException("Soviet 09 did not hand over the captured buildings and radar.");
					Log.Write("debug", "Soviet flow checkpoint: soviet-09; captured barracks, laboratory and radar under player control.");
					var president = AuditAttachedActor("0873BB5C");
					var yuri = world.Actors.FirstOrDefault(a => IsLive(a) && a.Owner == player && a.TraitOrDefault<MindController>() != null);
					if (yuri == null || president.TraitOrDefault<MindControllable>() == null)
						throw new InvalidDataException("Soviet 09 does not provide a working mind-control objective.");
					president.Trait<MindControllable>().LinkMaster(president, yuri); sovietFlowStage++;
					Log.Write("debug", $"Soviet mind-control checkpoint: actor={president.Info.Name}/{president.Owner.InternalName}; master={president.Trait<MindControllable>().Master?.Owner.InternalName}; expected={ResolvePlayer("5")?.InternalName}.");
					break;
				case "soviet-10":
					if (sovietFlowStage == 0) { AuditCapture("07C0419C"); sovietFlowStage++; }
					else if (firedTriggers.Contains("07C0419C") && sovietFlowStage == 1 && globalTimerTicks > 0)
					{
						var weather = AuditAttachedActor("09AB4D30");
						if (!world.Map.Contains(weather.Location))
							throw new InvalidDataException("Soviet 10 weather objective remains outside the playable area.");
						Log.Write("debug", "Soviet flow checkpoint: soviet-10; weather objective inside expanded playable area.");
						globalTimerTicks = 1;
						sovietFlowStage++;
					}
					else if (sovietFlowStage == 2 && firedTriggers.Contains("0B16B91C") && completedCampaignStorms > 0 && campaignStorms.Count == 0)
					{
						Log.Write("debug", "Soviet flow checkpoint: soviet-10; scripted storm created and duration elapsed.");
						var weather = AuditAttachedActor("09AB4D30");
						weather.Kill(weather); sovietFlowStage++;
					}
					break;
				case "soviet-11" when sovietFlowStage == 0:
					var kremlin = AuditAttachedActor("089FDF3C"); kremlin.Kill(kremlin); sovietFlowStage++;
					break;
				case "soviet-12" when sovietFlowStage == 0:
					var chronosphere = AuditAttachedActor("0AC68F60"); chronosphere.Kill(chronosphere); sovietFlowStage++;
					break;
			}
		}

		void StartTowerWeaponAudit()
		{
			var tower = AuditAttachedActor("0AD6A15C");
			var charger = world.Actors.First(a => IsLive(a) && a.Info.Name == "shk" && a.Owner.IsAlliedWith(tower.Owner));
			sovietTowerCharger = charger;
			sovietTowerWitness = world.Actors.First(a => IsLive(a) && a.Owner == ResolvePlayer("14") &&
				a.TraitOrDefault<Mobile>() != null && a.TraitOrDefault<IHealth>() != null);
			var footprint = tower.Info.TraitInfo<BuildingInfo>().Tiles(tower.Location).ToHashSet();
			foreach (var actor in new[] { charger, sovietTowerWitness })
			{
				var mobile = actor.Trait<Mobile>();
				var cell = world.Map.FindTilesInCircle(tower.Location, 12).First(c => !footprint.Contains(c) &&
					mobile.CanEnterCell(c) && mobile.CanStayInCell(c) &&
					(actor == charger || (c - tower.Location).LengthSquared >= 100));
				mobile.SetPosition(actor, cell);
				actor.CancelActivity();
			}
			foreach (var actor in world.Actors.Where(a => IsLive(a) && !IsBuilding(a) &&
				a.Owner == ResolvePlayer("14") && a != sovietTowerWitness).ToArray()) actor.Kill(actor);
			foreach (var actor in world.Actors.Where(a => IsLive(a) && a != tower && a != charger))
			{
				actor.TraitOrDefault<AutoTarget>()?.SetStance(actor, UnitStance.HoldFire);
				if (actor.Owner != tower.Owner) actor.CancelActivity();
			}
			ResolveCampaignOrder(new Order("Attack", charger, Target.FromActor(tower), false));
			sovietTowerWitnessHealth = sovietTowerWitness.Trait<IHealth>().HP;
			sovietTowerTestStarted = ticks;
			sovietFlowStage = 2;
		}

		Actor AuditAttachedActor(string trigger)
			=> triggers[trigger].Actors.FirstOrDefault(IsLive) ?? throw new InvalidDataException($"Missing live objective attachment: {info.Mission}/{trigger}.");

		void AuditCapture(string trigger)
		{
			var actor = AuditAttachedActor(trigger);
			if (!actor.Info.HasTraitInfo<CapturableInfo>())
				throw new InvalidDataException($"Objective building is not capturable: {info.Mission}/{actor.Info.Name}.");
			actor.ChangeOwner(player);
		}

		void AuditDestroyHouse(string reference, bool unitsOnly = false, bool navalOnly = false)
		{
			var owner = ResolvePlayer(reference) ?? throw new InvalidDataException($"Unknown objective house: {reference}.");
			if (owner == player) throw new InvalidDataException("Objective fixture must not destroy the player's house.");
			foreach (var actor in world.Actors.Where(a => HasLocation(a) && a.Owner == owner &&
				(!unitsOnly || !IsBuilding(a)) && (!navalOnly || IsNaval(a))).ToArray()) actor.Kill(actor);
		}

		void AuditDestroyType(string section, int index)
		{
			var type = ResolveRetailActorType(section, index.ToString(System.Globalization.CultureInfo.InvariantCulture));
			var actors = world.Actors.Where(a => IsLive(a) && a.Info.Name == type).ToArray();
			if (actors.Length == 0) throw new InvalidDataException($"Missing objective type: {info.Mission}/{type}.");
			foreach (var actor in actors) actor.Kill(actor);
		}
	}
}
