using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Network;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	public sealed partial class RetailCampaignRuntime
	{
		// Explicit offline diagnostic only. Uses normal targeters and queued player
		// orders; never changes ownership, health, visibility, money or triggers.
		readonly string expansionCaptureProbeRequest = Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_CAPTURE_PROBE");
		readonly bool expansionDefenseNavalProbe = Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_DEFENSE_NAVAL_PROBE") == "1";
		readonly Dictionary<Actor, Actor> expansionCaptureAssignments = new();
		int expansionCaptureAttempts;
		int expansionCaptureConfirmed;
		bool expansionEngineerProductionRequested;
		readonly HashSet<uint> expansionUnloadRequests = new();

		static bool ExpansionCaptureProbeAllowed(string mission, string request, bool replay, Session session)
			=> (mission is "yr-allied-01" or "yr-allied-02" or "yr-soviet-01" or "yr-soviet-03") && request == mission && !replay &&
				MultiplayerCheatPolicy.AllowsCheats(session) && session.NonBotClients.Count() == 1;

		int expansionMilestoneCount;
		int expansionProgressTraceCount;
		int hollywoodCleanupSamples;
		readonly bool brainWashBridgeTrace = Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_BRAIN_WASH_BRIDGE_TRACE") == "1";
		int brainWashBridgeSamples;
		int brainWashLosses;

		bool BrainWashTraceEnabled()
			=> brainWashBridgeTrace && info.Mission == "yr-soviet-03" && !info.MapScenario &&
				player != null && world.LocalPlayer == player &&
				ExpansionCaptureProbeAllowed(info.Mission, expansionCaptureProbeRequest, world.IsReplay, world.LobbyInfo);

		internal void TraceBrainWashLoss(Actor actor, AttackInfo attack)
		{
			if (!BrainWashTraceEnabled() || actor.Owner != player || brainWashLosses >= 64)
				return;

			brainWashLosses++;
			var cell = actor.TraitOrDefault<IOccupySpace>()?.TopLeft;
			Log.Write("debug", $"Campaign Brain Wash loss: tick={ticks}; actor={actor.ActorID}/{actor.Info.Name}; cell={cell}; " +
				$"activity={actor.CurrentActivity?.GetType().Name}; attacker={attack.Attacker?.ActorID}/{attack.Attacker?.Info.Name}; types={attack.Damage.DamageTypes}.");
		}

		void TraceBrainWashBridges()
		{
			if (!BrainWashTraceEnabled() || ticks % 250 != 0 || brainWashBridgeSamples >= 48)
				return;

			brainWashBridgeSamples++;
			var huts = world.Actors.Where(IsLive)
				.Select(a => (Actor: a, Hut: a.TraitOrDefault<BridgeHut>()))
				.Where(entry => entry.Hut != null && player.Shroud.IsVisible(entry.Actor.Location))
				.OrderBy(entry => entry.Actor.ActorID).Take(32)
				.Select(entry => $"{entry.Actor.ActorID}@{entry.Actor.Location}:{entry.Hut.BridgeDamageState}/{entry.Hut.Repairing}");
			var engineers = world.Actors.Where(a => IsLive(a) && a.Owner == player && a.Info.HasTraitInfo<RepairsBridgesInfo>())
				.OrderBy(a => a.ActorID).Take(16)
				.Select(a => $"{a.ActorID}/{a.Info.Name}@{a.Location}:{a.CurrentActivity?.GetType().Name}");
			var seals = teamScripts.Where(team => team.TeamId == "093AD32C").SelectMany(team => team.Actors)
				.Where(HasLocation).OrderBy(a => a.ActorID).Take(8)
				.Select(a => $"{a.ActorID}/{a.Info.Name}@{a.Location}:{a.CurrentActivity?.GetType().Name}");
			Log.Write("debug", $"Campaign Brain Wash bridges: tick={ticks}; huts=[{string.Join(" | ", huts)}]; " +
				$"engineers=[{string.Join(" | ", engineers)}]; sealTeam=[{string.Join(" | ", seals)}].");
		}

		static bool ExpansionProgressTraceAllowed(bool enabled, int tick, int count)
			=> enabled && tick > 0 && tick % 1000 == 0 && count >= 0 && count < 64;

		// Separate bounded channel: routine per-actor diagnostics must not hide
		// the late mission handoff or terminal outcome of a long playthrough.
		void TraceExpansionMilestone(string detail, bool terminal = false)
		{
			if (world == null || !ExpansionCaptureProbeAllowed(info.Mission,
				expansionCaptureProbeRequest, world.IsReplay, world.LobbyInfo)) return;
			if (terminal || expansionMilestoneCount++ < 512)
				Log.Write("debug", $"Campaign expansion milestone: tick={ticks}; {detail}");
		}

		int expansionDefenseOrders;
		uint expansionDefenseLastActor;
		// At most one entry per issued order (1024 total); no persistent path cache.
		readonly Dictionary<(uint Actor, uint Target), (int Tick, int Count)> expansionDefenseAttempts = new();
		readonly Dictionary<uint, (WPos Position, int Since)> expansionDefenseStalled = new();

		static bool ExpansionDefenseStalledRetargetAllowed(bool enabled, bool attacking, bool invalid, int elapsed)
			=> enabled && attacking && invalid && elapsed >= 250;

		static bool ExpansionDefenseIdleOrderAllowed(bool idle, bool navalProbe, string actorType, bool holding)
			=> idle || (navalProbe && actorType == "shad" && holding);

		bool ExpansionDefenseActorAvailable(Actor actor)
		{
			var holding = actor.CurrentActivity is FlyIdle { NextActivity: null, IsCanceling: false };
			if (ExpansionDefenseIdleOrderAllowed(actor.IsIdle, expansionDefenseNavalProbe, actor.Info.Name, holding))
			{
				expansionDefenseStalled.Remove(actor.ActorID);
				return true;
			}

			var enabled = Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_STALLED_RETARGET_PROBE") == "1";
			var attacking = actor.CurrentActivity?.DebugLabelComponents().FirstOrDefault() == "AttackActivity";
			var attacks = actor.TraitsImplementing<AttackFollow>().Where(a => !a.IsTraitDisabled).ToArray();
			var invalid = attacks.Length > 0 && attacks.All(a => a.RequestedTarget.Type == TargetType.Invalid);
			if (!enabled || !attacking || !invalid)
			{
				expansionDefenseStalled.Remove(actor.ActorID);
				return false;
			}

			if (!expansionDefenseStalled.TryGetValue(actor.ActorID, out var observed) || observed.Position != actor.CenterPosition)
			{
				if (expansionDefenseStalled.Count < 512 || expansionDefenseStalled.ContainsKey(actor.ActorID))
					expansionDefenseStalled[actor.ActorID] = (actor.CenterPosition, ticks);
				return false;
			}

			return ExpansionDefenseStalledRetargetAllowed(enabled, attacking, invalid, ticks - observed.Since);
		}

		static bool ExpansionDefenseAttemptAllowed(int attempts)
			=> attempts >= 0 && attempts < 2;

		static bool ExpansionDefenseRetryReady(bool seen, int now, int previous)
			=> !seen || (long)now - previous >= 250;

		static bool ExpansionDefenseProbeReady(bool transitioned, bool idle, int issued)
			=> transitioned && idle && issued >= 0 && issued < 1024;

		static bool ExpansionDefensePhaseActive(bool early, bool defense, bool island)
			=> (early || defense) && !island;

		static bool ExpansionDefenseNeedsUndeploy(string actor, DeployState state)
			=> actor == "e1" && state == DeployState.Deployed;

		static bool ExpansionDefenseProductionAllowed(bool enabled, bool phase, bool queued, bool buildable)
			=> enabled && phase && !queued && buildable;

		static string ExpansionDefenseVehicleItem(bool firstBatchRequested, bool navalProbe)
			=> !firstBatchRequested ? "fv" : navalProbe ? "shad" : "mtnk";

		bool expansionDefenseVehicleRequested;
		bool expansionDefenseSecondVehicleBatchRequested;
		bool expansionDefenseInfantryRequested;
		int expansionTimeMachineRepairOrders;
		int expansionTimeMachineLastRepairOrder;

		void TickExpansionTimeMachineRepairProbe()
		{
			if (Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_TIME_MACHINE_REPAIR_PROBE") != "1" ||
				!firedTriggers.Contains("0A8E0E9C") || firedTriggers.Contains("0AC8355C") ||
				expansionTimeMachineRepairOrders >= 8 || ticks - expansionTimeMachineLastRepairOrder < 250)
				return;

			var machine = world.Actors.FirstOrDefault(a => a.Info.Name == "catime01" && IsLive(a) &&
				a.Owner == player && !world.FogObscures(a) && a.GetDamageState() != DamageState.Undamaged);
			if (machine?.TraitOrDefault<RepairableBuilding>() is not { IsTraitDisabled: false } repair ||
				repair.Repairers.Contains(player))
				return;

			// The repair cursor issues the same toggling order. Check the current
			// repairers so retries cannot switch an accepted repair back off.
			world.IssueOrder(new Order("RepairBuilding", player.PlayerActor, Target.FromActor(machine), false));
			expansionTimeMachineRepairOrders++;
			expansionTimeMachineLastRepairOrder = ticks;
			TraceExpansionMilestone($"queued=RepairBuilding; stage=time-machine-defense; target={machine.ActorID}; hp={machine.Trait<IHealth>().HP}; attempts={expansionTimeMachineRepairOrders}");
		}

		void TickExpansionDefenseProductionProbe()
		{
			var enabled = Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_DEFENSE_PRODUCTION_PROBE") == "1";
			var phase = firedTriggers.Contains("0A8E0E9C") && !firedTriggers.Contains("0AC8355C");
			if (!enabled || !phase) return;
			foreach (var queue in player.PlayerActor.TraitsImplementing<ProductionQueue>())
			{
				var vehicle = queue.Info.Type == "Vehicle" && !expansionDefenseSecondVehicleBatchRequested;
				var infantry = queue.Info.Type == "Infantry" && !expansionDefenseInfantryRequested;
				if (!vehicle && !infantry) continue;
				var item = vehicle ? ExpansionDefenseVehicleItem(expansionDefenseVehicleRequested, expansionDefenseNavalProbe) : "ggi";
				if (!ExpansionDefenseProductionAllowed(enabled, phase, queue.AllQueued().Any(),
					queue.BuildableItems().Any(a => a.Name == item))) continue;
				world.IssueOrder(Order.StartProduction(queue.Actor, item, 4));
				if (vehicle && expansionDefenseVehicleRequested) expansionDefenseSecondVehicleBatchRequested = true;
				else if (vehicle) expansionDefenseVehicleRequested = true;
				else expansionDefenseInfantryRequested = true;
				LogLegalPlaythrough($"queued=StartProduction; item={item}; count=4; stage=time-machine-defense");
				return;
			}
		}

		// Read-only, bounded evidence for a surviving bomber or stranded AA unit.
		// Activity targets can be frozen/terrain targets: never assume an Actor exists.
		string ExpansionCombatDiagnostic(Actor actor)
		{
			var activityTargets = actor.CurrentActivity?.GetTargets(actor) ?? Enumerable.Empty<Target>();
			var targets = activityTargets.Concat(actor.TraitsImplementing<AttackFollow>()
				.Where(a => !a.IsTraitDisabled).Select(a => a.RequestedTarget)).Take(3).Select(target =>
				target.Type == TargetType.Actor
					? $"{target.Actor.ActorID}/{target.Actor.Info.Name}/owner={target.Actor.Owner.InternalName}/hp={target.Actor.TraitOrDefault<Health>()?.HP}/dead={target.Actor.IsDead}/pos={target.CenterPosition}"
					: target.Type.ToString());
			var weapons = actor.TraitsImplementing<Armament>().Take(8).Select(a =>
				$"{a.Info.Weapon}/disabled={a.IsTraitDisabled}/paused={a.IsTraitPaused}/delay={a.FireDelay}/range={a.MaxRange()}");
			var attacks = actor.TraitsImplementing<AttackBase>().Take(4).Select(a =>
				$"{a.GetType().Name}/disabled={a.IsTraitDisabled}/paused={a.IsTraitPaused}/aim={a.IsAiming}");
			return $"actor={actor.ActorID}/{actor.Info.Name}; cell={actor.Location}; pos={actor.CenterPosition}; hp={actor.TraitOrDefault<Health>()?.HP}; activity={string.Join("/", actor.CurrentActivity?.DebugLabelComponents().Take(8) ?? Enumerable.Empty<string>())}; targets={string.Join("|", targets)}; weapons={string.Join("|", weapons)}; attacks={string.Join("|", attacks)}";
		}

		void TickExpansionDefenseProbe()
		{
			// Called only behind the exact offline capture-probe guard. This exercises
			// normal player targeters, never scripted attack/kill or hidden positions.
			// The defense fixture ends at the real handoff. It must not commandeer
			// Tanya for unrelated mainland targets after the island objective begins.
			var transitioned = ExpansionDefensePhaseActive(
				Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_EARLY_DEFENSE_PROBE") == "1",
				firedTriggers.Contains("0A8E0E9C"), firedTriggers.Contains("0AC8355C"));
			if (!ExpansionDefenseProbeReady(transitioned, true, expansionDefenseOrders)) return;
			foreach (var actor in world.Actors.Where(a => IsLive(a) && a.Owner == player &&
				LegalPlaythroughHasPosition(a) && !IsBuilding(a) && ExpansionDefenseActorAvailable(a))
				.OrderBy(a => a.ActorID <= expansionDefenseLastActor).ThenBy(a => a.ActorID))
			{
				var deploy = actor.TraitOrDefault<GrantConditionOnDeploy>();
				if (deploy != null && ExpansionDefenseNeedsUndeploy(actor.Info.Name, deploy.DeployState))
				{
					var issuer = actor.TraitsImplementing<IIssueDeployOrder>().FirstOrDefault(i => i.CanIssueDeployOrder(actor, false));
					var order = issuer?.IssueDeployOrder(actor, false);
					if (order != null)
					{
						world.IssueOrder(order);
						expansionDefenseOrders++;
						expansionDefenseLastActor = actor.ActorID;
						expansionDefenseStalled.Remove(actor.ActorID);
						LogLegalPlaythrough($"queued={order.OrderString}; stage=time-machine-defense-undeploy; actor={actor.ActorID}/{actor.Info.Name}; orders={expansionDefenseOrders}");
						return;
					}
					continue;
				}
				if (actor.Info.Name == "e1" && deploy != null && deploy.DeployState != DeployState.Undeployed)
					continue;
				// Helicopters prioritize visible bombardment ships, then support the
				// land defense when no legal bombardment target is available.
				var huntDreadnoughts = expansionDefenseNavalProbe && actor.Info.Name == "shad";
				foreach (var enemy in world.Actors.Where(a => IsBattlefieldActor(a) &&
					(!IsNaval(a) || huntDreadnoughts && a.Info.Name == "dred") && LegalPlaythroughHasPosition(a) &&
					player.RelationshipWith(a.Owner) == PlayerRelationship.Enemy && a.CanBeViewedByPlayer(player))
					// The briefing's heavy assault units take precedence over scattered
					// infantry. Still only visible legal enemy targets; no house IDs,
					// hidden positions or objective-trigger state drive target selection.
					.OrderBy(a => huntDreadnoughts && a.Info.Name == "dred" ? -1 :
						actor.Info.Name == "fv" && a.Info.Name == "zep" ? 0 :
						a.Info.Name == "htnk" || a.Info.Name == "zep" ? 1 : 2)
					.ThenBy(IsBuilding).ThenBy(a => (a.CenterPosition - actor.CenterPosition).LengthSquared).ThenBy(a => a.ActorID))
				{
					var key = (actor.ActorID, enemy.ActorID);
					var seen = expansionDefenseAttempts.TryGetValue(key, out var previous);
					if (!ExpansionDefenseAttemptAllowed(previous.Count) || !ExpansionDefenseRetryReady(seen, ticks, previous.Tick)) continue;
					var target = Target.FromActor(enemy);
					foreach (var issuer in actor.TraitsImplementing<IIssueOrder>())
						foreach (var targeter in issuer.Orders.Where(o => o.OrderID == "Attack"))
						{
							var modifiers = TargetModifiers.None;
							string cursor = null;
							if (!targeter.CanTarget(actor, target, ref modifiers, ref cursor)) continue;
							var order = issuer.IssueOrder(actor, targeter, target, false);
							if (order == null) continue;
							world.IssueOrder(order);
							expansionDefenseOrders++;
							expansionDefenseAttempts[key] = (ticks, previous.Count + 1);
							expansionDefenseLastActor = actor.ActorID;
							expansionDefenseStalled.Remove(actor.ActorID);
							LogLegalPlaythrough($"queued={order.OrderString}; stage=time-machine-defense; actor={actor.ActorID}/{actor.Info.Name}; target={enemy.ActorID}/{enemy.Info.Name}; orders={expansionDefenseOrders}");
							return; // At most one normal player input per second.
						}
				}
			}
		}

		int expansionIslandOrders;
		readonly HashSet<uint> expansionCarrierOrders = new();
		int expansionIslandLastOrder;
		bool expansionIslandPathDiagnosed;
		bool expansionDefensePathDiagnosed;

		// Opt-in bounded diagnostic: compare the same candidate firing cells with
		// different occupancy policies; do not issue orders or change map state.
		void DiagnoseExpansionDefensePath()
		{
			if (expansionDefensePathDiagnosed || ticks < 14000 ||
				Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_DEFENSE_PATH_TRACE") != "1") return;
			var actor = world.Actors.Where(a => IsLive(a) && a.Owner == player && (a.Info.Name == "ggi" || a.Info.Name == "e1"))
				.OrderBy(a => a.ActorID).FirstOrDefault(a => a.TraitsImplementing<AttackFollow>()
					.Any(attack => attack.RequestedTarget.Type == TargetType.Actor &&
						(attack.RequestedTarget.Actor.Info.Name == "ttnk" || attack.RequestedTarget.Actor.Info.Name == "htnk")));
			if (actor == null) return;
			var target = actor.TraitsImplementing<AttackFollow>().First(a => a.RequestedTarget.Type == TargetType.Actor &&
				(a.RequestedTarget.Actor.Info.Name == "ttnk" || a.RequestedTarget.Actor.Info.Name == "htnk")).RequestedTarget.Actor;
			var mobile = actor.TraitOrDefault<Mobile>();
			if (mobile == null) return;
			expansionDefensePathDiagnosed = true;
			var cells = world.Map.FindTilesInCircle(target.Location, 5).Where(world.Map.Contains)
				.Where(c => mobile.CanStayInCell(c) && mobile.CanEnterCell(c, check: BlockedByActor.Immovable))
				.Distinct().Take(128).ToList();
			TraceExpansionMilestone($"stage=defense-path; actor={actor.ActorID}/{actor.Info.Name}; source={actor.Location}; target={target.ActorID}/{target.Info.Name}/{target.Location}; candidates={cells.Count}; moveResult={mobile.MoveResult}");
			foreach (var check in new[] { BlockedByActor.None, BlockedByActor.Immovable, BlockedByActor.All })
			{
				var path = cells.Count == 0 ? null : mobile.PathFinder.FindPathToTargetCells(actor, actor.Location, cells, check);
				TraceExpansionMilestone($"stage=defense-path; blockers={check}; pathLength={path?.Count ?? 0}; path={string.Join("|", path?.Take(64) ?? Enumerable.Empty<CPos>())}");
				if (check == BlockedByActor.None && path != null)
					foreach (var cell in path.Where(c => !mobile.CanEnterCell(c, check: BlockedByActor.Immovable)).Distinct().Take(16))
					{
						var occupants = world.ActorMap.GetActorsAt(cell).Take(8).Select(a => $"{a.ActorID}/{a.Info.Name}/{a.Location}");
						TraceExpansionMilestone($"stage=defense-path; blockedCell={cell}; occupants={string.Join("|", occupants)}");
					}
			}
		}

		// At most one diagnostic search set per offline run. No orders, actor
		// mutations or RNG calls; compare terrain-only and real blocking paths.
		void DiagnoseExpansionIslandPath(Actor actor, Actor objective)
		{
			if (expansionIslandPathDiagnosed || ticks - expansionIslandLastOrder < 1000) return;
			expansionIslandPathDiagnosed = true;
			var mobile = actor.TraitOrDefault<Mobile>();
			if (mobile == null) return;
			var adjacent = Util.AdjacentCells(world, Target.FromActor(objective)).Distinct().Take(64).ToArray();
			TraceExpansionMilestone($"stage=island-path; moveResult={mobile.MoveResult}; locomotor={mobile.Info.Locomotor}; source={actor.Location}; terrain={world.Map.GetTerrainInfo(actor.Location).Type}");
			foreach (var check in new[] { BlockedByActor.None, BlockedByActor.Immovable, BlockedByActor.All })
			{
				var candidates = adjacent.Where(c => mobile.CanStayInCell(c) && mobile.CanEnterCell(c, check: check)).ToList();
				var path = candidates.Count == 0 ? null : mobile.PathFinder.FindPathToTargetCells(actor, actor.Location, candidates, check);
				TraceExpansionMilestone($"stage=island-path; blockers={check}; adjacent={adjacent.Length}; candidates={string.Join("|", candidates)}; pathLength={path?.Count ?? 0}");
				if (check == BlockedByActor.Immovable && candidates.Count > 0 && (path == null || path.Count == 0))
				{
					// Keep the destination set identical so target occupancy cannot be
					// confused with an obstruction along the route. Diagnostic only.
					var terrainPath = mobile.PathFinder.FindPathToTargetCells(actor, actor.Location, candidates, BlockedByActor.None);
					TraceExpansionMilestone($"stage=island-path; sameCandidatesTerrainPath={terrainPath.Count}");
					foreach (var cell in terrainPath.Where(c => !mobile.CanEnterCell(c, check: BlockedByActor.Immovable)).Distinct().Take(16))
					{
						var occupants = world.ActorMap.GetActorsAt(cell).Take(8).Select(a => $"{a.ActorID}/{a.Info.Name}/{a.Location}");
						TraceExpansionMilestone($"stage=island-path; blockedCell={cell}; occupants={string.Join("|", occupants)}");
					}
				}
			}
		}


		static bool ExpansionIslandProbeReady(bool handedOff, bool idle, int issued, int elapsed)
			=> handedOff && idle && issued >= 0 && issued < 16 && elapsed >= 125;

		static bool ExpansionIslandApproachFirst(int issued, bool validWaypoint)
			=> issued == 0 && validWaypoint;

		static string ExpansionIslandApproachOrder(bool attackMoveRequested)
			=> attackMoveRequested ? "AttackMove" : "Move";

		static bool ExpansionIslandNavalTargetAllowed(bool enabled, bool visible, bool enemy)
			=> enabled && visible && enemy;

		void TickExpansionCarrierProbe()
		{
			if (!firedTriggers.Contains("089B82BC") || !firedTriggers.Contains("089B1CCC") || expansionCarrierOrders.Count >= 16)
				return;

			var objective = world.Actors.FirstOrDefault(a => IsLive(a) && a.Info.Name == "yapppt" &&
				player.RelationshipWith(a.Owner) == PlayerRelationship.Enemy && a.CanBeViewedByPlayer(player));
			if (objective == null) return;

			var target = Target.FromActor(objective);
			foreach (var carrier in world.Actors.Where(a => a.Owner == player && a.Info.Name == "carrier" &&
				a.IsIdle && IsPlayerControllableActor(a) && !expansionCarrierOrders.Contains(a.ActorID) &&
				!teamScripts.Any(script => script.Actors.Contains(a))).OrderBy(a => a.ActorID).Take(16 - expansionCarrierOrders.Count))
			{
				foreach (var issuer in carrier.TraitsImplementing<IIssueOrder>())
				{
					var targeter = issuer.Orders.FirstOrDefault(o => o.OrderID == "Attack");
					if (targeter == null) continue;
					var modifiers = TargetModifiers.None;
					string cursor = null;
					if (!targeter.CanTarget(carrier, target, ref modifiers, ref cursor)) continue;
					var order = issuer.IssueOrder(carrier, targeter, target, false);
					if (order == null) continue;
					world.IssueOrder(order);
					expansionCarrierOrders.Add(carrier.ActorID);
					TraceExpansionMilestone($"queued=Attack; actor={carrier.ActorID}; target={objective.ActorID}; stage=island-carrier");
					break;
				}
			}
		}

		int expansionIslandSouthLeg;

		void QueueExpansionIslandApproach(Actor actor, string order, CPos destination)
		{
			world.IssueOrder(new Order(order, actor, Target.FromCell(world, destination), false));
			expansionIslandLastOrder = ticks;
			expansionIslandOrders++;
			TraceExpansionMilestone($"queued={order}; actor={actor.ActorID}; source={actor.Location}; destination={destination}; stage=island-approach; attempts={expansionIslandOrders}");
		}

		void TickExpansionIslandProbe()
		{
			var tanya = world.Actors.FirstOrDefault(a => IsLive(a) && a.Owner == player && a.Info.Name == "tany");
			// Observe an active approach too: an idle-only trace cannot distinguish
			// a long swim from a blocked Enter activity. This remains behind the
			// exact offline probe guard and the bounded milestone channel.
			if (ticks % 250 == 0 && firedTriggers.Contains("0AC85F3C"))
			{
				TraceExpansionMilestone("stage=island; " + (tanya == null
					? "tanya=not-live-or-not-owned"
					: ExpansionCombatDiagnostic(tanya)));
				foreach (var objectiveActor in world.Actors.Where(a => IsLive(a) && a.Info.Name == "yapppt").Take(2))
				{
					TraceExpansionMilestone($"stage=island; objective={objectiveActor.ActorID}; cell={objectiveActor.Location}; hp={objectiveActor.TraitOrDefault<Health>()?.HP}; visible={objectiveActor.CanBeViewedByPlayer(player)}");
					if (tanya != null && expansionIslandOrders > 0 && objectiveActor.CanBeViewedByPlayer(player))
						DiagnoseExpansionIslandPath(tanya, objectiveActor);
				}
			}
			if (tanya == null || !ExpansionIslandProbeReady(firedTriggers.Contains("0AC85F3C"),
				tanya.IsIdle, expansionIslandOrders, ticks - expansionIslandLastOrder)) return;

			var southApproach = Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_ISLAND_SOUTH_APPROACH") == "1";
			var approach = WaypointCell(southApproach ? 103 : 100);
			if (southApproach)
			{
				// Travel around the east fence via the outside patrol waypoint.
				// Move can finish early, so each leg must reach its exact cell.
				var waypoint = WaypointCell(expansionIslandSouthLeg == 0 ? 71 : 103);
				if (expansionIslandSouthLeg < 2)
				{
					if (!waypoint.HasValue || !world.Map.Contains(waypoint.Value)) return;
					if (tanya.Location == waypoint.Value)
					{
						expansionIslandSouthLeg++;
						TraceExpansionMilestone($"stage=island-approach; reached={tanya.Location}; leg={expansionIslandSouthLeg}");
						return;
					}

					QueueExpansionIslandApproach(tanya, "Move", waypoint.Value);
					return;
				}
			}
			else if (ExpansionIslandApproachFirst(expansionIslandOrders,
				approach.HasValue && world.Map.Contains(approach.Value) && tanya.Location != approach.Value))
			{
				var order = ExpansionIslandApproachOrder(
					Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_ISLAND_ATTACK_MOVE") == "1");
				QueueExpansionIslandApproach(tanya, order, approach.Value);
				return;
			}

			// Optional offline experiment: try a regular demolition order against a
			// visible enemy warship before approaching the island objective. Never
			// consult hidden positions or alter the target's health directly.
			var navalProbe = Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_ISLAND_NAVAL_PROBE") == "1";
			foreach (var ship in world.Actors.Where(a => IsLive(a) && a.Info.Name == "dred" &&
				ExpansionIslandNavalTargetAllowed(navalProbe, a.CanBeViewedByPlayer(player),
					player.RelationshipWith(a.Owner) == PlayerRelationship.Enemy)).OrderBy(a => a.ActorID))
			{
				var target = Target.FromActor(ship);
				foreach (var issuer in tanya.TraitsImplementing<IIssueOrder>())
					foreach (var targeter in issuer.Orders.Where(o => o.OrderID == "C4"))
					{
						var modifiers = TargetModifiers.None;
						string cursor = null;
						if (!targeter.CanTarget(tanya, target, ref modifiers, ref cursor)) continue;
						var order = issuer.IssueOrder(tanya, targeter, target, false);
						if (order == null) continue;
						world.IssueOrder(order);
						expansionIslandLastOrder = ticks;
						expansionIslandOrders++;
						TraceExpansionMilestone($"queued=C4; actor={tanya.ActorID}; target={ship.ActorID}; stage=island-naval; attempts={expansionIslandOrders}");
						return;
					}
			}

			// A normal player can order travel toward the island identified by the
			// mission briefing. Use its fixed authored patrol waypoint, never chase
			// a hidden actor's live position. C4 requires current player visibility.
			var objective = world.Actors.FirstOrDefault(a => IsLive(a) && a.Info.Name == "yapppt" &&
				player.RelationshipWith(a.Owner) == PlayerRelationship.Enemy && a.CanBeViewedByPlayer(player));
			if (objective != null)
			{
				var target = Target.FromActor(objective);
				foreach (var issuer in tanya.TraitsImplementing<IIssueOrder>())
					foreach (var targeter in issuer.Orders.Where(o => o.OrderID == "C4"))
					{
						var modifiers = TargetModifiers.None;
						string cursor = null;
						if (!targeter.CanTarget(tanya, target, ref modifiers, ref cursor)) continue;
						var order = issuer.IssueOrder(tanya, targeter, target, false);
						if (order == null) continue;
						world.IssueOrder(order);
						expansionIslandLastOrder = ticks;
						expansionIslandOrders++;
						TraceExpansionMilestone($"queued=C4; actor={tanya.ActorID}; target={objective.ActorID}; stage=island; attempts={expansionIslandOrders}");
						return;
					}
			}

			var destination = approach;
			if (destination.HasValue && world.Map.Contains(destination.Value) && tanya.Location != destination.Value)
			{
				world.IssueOrder(new Order("Move", tanya, Target.FromCell(world, destination.Value), false));
				expansionIslandLastOrder = ticks;
				expansionIslandOrders++;
				TraceExpansionMilestone($"queued=Move; actor={tanya.ActorID}; destination={destination}; stage=island; attempts={expansionIslandOrders}");
			}
		}

		readonly bool hollywoodBaseProbe = Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_HOLLYWOOD_BASE_PROBE") == "1";
		readonly bool hollywoodAirportEscortProbe = Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_HOLLYWOOD_ESCORT_PROBE") == "1";
		readonly bool hollywoodArmoredEscortProbe = Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_HOLLYWOOD_ARMORED_ESCORT_PROBE") == "1";
		readonly bool hollywoodReinforcedEscortProbe = Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_HOLLYWOOD_REINFORCED_ESCORT_PROBE") == "1";
		readonly bool hollywoodGrinderProbe = Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_HOLLYWOOD_GRINDER_PROBE") == "1";
		readonly bool hollywoodAirAssaultProbe = Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_HOLLYWOOD_AIR_ASSAULT_PROBE") == "1";
		readonly bool hollywoodMixedDefenseProbe = Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_HOLLYWOOD_MIXED_DEFENSE_PROBE") == "1";
		int hollywoodHarriersOrdered;
		int hollywoodAirRebuildOrders;
		int hollywoodAirDefendersOrdered;
		int hollywoodReplacementMinersOrdered;
		string hollywoodAirRebuildItem;
		readonly bool hollywoodRelocateAirfieldProbe =
			Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_HOLLYWOOD_RELOCATE_AIRFIELD_PROBE") == "1";
		readonly HashSet<CPos> hollywoodAttemptedAirfieldCells = new();
		static readonly string[] HollywoodAirBuildOrder = { "gapowr", "gapile", "garefn", "amradr" };
		static readonly string[] HollywoodMixedBuildOrder = { "gapowr", "gapile", "garefn", "amradr", "gaweap" };
		static readonly string[] HollywoodBaseBuildOrder = { "gapowr", "gapile" };
		static readonly string[] HollywoodArmoredBuildOrder = { "gapowr", "gapile", "garefn", "gaweap" };
		bool hollywoodEscortTankProductionRequested;
		bool hollywoodDeployIssued;
		bool hollywoodDeployConfirmed;
		readonly HashSet<CPos> hollywoodDeployDestinations = new();
		int hollywoodBuildIndex;
		bool hollywoodBuildingRequested;
		bool hollywoodPlacementRequested;
		bool hollywoodEngineerRequested;
		bool hollywoodEngineerConfirmed;
		bool hollywoodAirportApproachIssued;
		bool hollywoodAirportCaptureIssued;
		bool hollywoodAirportCaptureConfirmed;
		bool hollywoodAirportEscortIssued;
		bool hollywoodGrinderAssaultStarted;
		int hollywoodGrinderTanksOrdered;
		readonly bool hollywoodGroupedGrinderProbe = Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_HOLLYWOOD_GROUPED_GRINDER_PROBE") == "1";
		readonly bool hollywoodInfantryLeadProbe = Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_HOLLYWOOD_INFANTRY_LEAD_PROBE") == "1";
		readonly bool hollywoodLocalThreatProbe = Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_HOLLYWOOD_LOCAL_THREAT_PROBE") == "1";
		readonly bool hollywoodGrinderAttackMoveProbe = Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_HOLLYWOOD_GRINDER_ATTACK_MOVE_PROBE") == "1";
		readonly HashSet<uint> hollywoodGrinderAttackMoveIssued = new();
		int? hollywoodInfantryLeadStart;
		bool hollywoodInfantryOrdered;
		bool hollywoodInfantryEngaged;
		bool hollywoodInfantryLeadFinished;
		readonly HashSet<uint> hollywoodReleasedGrinderTanks = new();
		readonly HashSet<uint> hollywoodReportedControlledTanks = new();
		readonly Dictionary<uint, uint> hollywoodEscortAttackTargets = new();

		bool HollywoodAirportEscortReady()
		{
			if (WaypointCell(11) is not { } waypoint || !world.Map.Contains(waypoint) || !player.Shroud.IsExplored(waypoint))
				return false;

			var escorts = world.Actors.Where(a => IsLive(a) && a.Owner == player &&
				(hollywoodArmoredEscortProbe ? a.Info.Name == "mtnk" : a.Info.Name is "e1" or "ggi")).ToArray();
			if (hollywoodAirportEscortIssued)
			{
				if (hollywoodArmoredEscortProbe && !HollywoodAirportApproachVisibleAndClear(waypoint, escorts))
					return false;

				return escorts.Any(a => a.IsIdle && (a.Location - waypoint).LengthSquared <= 9);
			}

			var escortTankCount = hollywoodReinforcedEscortProbe ? 8 : 4;
			if (hollywoodArmoredEscortProbe && escorts.Length < escortTankCount)
			{
				var queue = player.PlayerActor.TraitsImplementing<ProductionQueue>()
					.FirstOrDefault(q => q.Info.Type == "Vehicle" && q.CurrentItem() == null &&
						q.BuildableItems().Any(item => item.Name == "mtnk"));
				if (!hollywoodEscortTankProductionRequested && queue != null)
				{
					world.IssueOrder(Order.StartProduction(queue.Actor, "mtnk", escortTankCount));
					hollywoodEscortTankProductionRequested = true;
					TraceExpansionMilestone($"queued=StartProduction; stage=hollywood-airport-escort; item=mtnk; count={escortTankCount}");
				}

				return false;
			}

			if (escorts.Length == 0) return false;
			foreach (var escort in escorts)
				world.IssueOrder(new Order("AttackMove", escort, Target.FromCell(world, waypoint), false));

			hollywoodAirportEscortIssued = true;
			TraceExpansionMilestone($"queued=AttackMove; stage=hollywood-airport-escort; actors={string.Join(",", escorts.Select(a => a.ActorID))}; cell={waypoint}");
			return false;
		}

		bool HollywoodAirportApproachVisibleAndClear(CPos waypoint, Actor[] escorts)
		{
			// Only use threats the player can currently see. An explored but fogged waypoint is not clearance.
			var defense = world.Actors.Where(a => IsLive(a) && (a.Info.Name is "yaggun" or "ytnk" or "ltnk") &&
				player.RelationshipWith(a.Owner) == PlayerRelationship.Enemy &&
				(a.Location - waypoint).LengthSquared <= 144 && a.CanBeViewedByPlayer(player) && !world.FogObscures(a))
				.OrderBy(a => a.Info.Name != "yaggun").ThenBy(a => a.ActorID).FirstOrDefault();
			if (defense == null)
				return player.Shroud.IsVisible(waypoint);

			foreach (var escort in escorts.Where(a => (a.Location - waypoint).LengthSquared <= 144))
			{
				if (hollywoodEscortAttackTargets.TryGetValue(escort.ActorID, out var previous) && previous == defense.ActorID)
					continue;

				var target = Target.FromActor(defense);
				foreach (var issuer in escort.TraitsImplementing<IIssueOrder>())
				{
					var targeter = issuer.Orders.FirstOrDefault(o => o.OrderID == "Attack");
					var modifiers = TargetModifiers.None;
					string cursor = null;
					if (targeter == null || !targeter.CanTarget(escort, target, ref modifiers, ref cursor))
						continue;

					var order = issuer.IssueOrder(escort, targeter, target, false);
					if (order == null)
						continue;

					world.IssueOrder(order);
					hollywoodEscortAttackTargets[escort.ActorID] = defense.ActorID;
					TraceExpansionMilestone($"queued={order.OrderString}; stage=hollywood-airport-escort; actor={escort.ActorID}; target={defense.ActorID}/{defense.Info.Name}");
					break;
				}
			}

			return false;
		}

		void TickHollywoodBaseProbe()
		{
			if (hollywoodDeployConfirmed)
			{
				TickHollywoodEngineerProduction();
				return;
			}
			if (hollywoodDeployIssued)
			{
				var yard = world.Actors.FirstOrDefault(a => IsLive(a) && a.Owner == player && a.Info.Name == "gacnst");
				if (yard != null)
				{
					hollywoodDeployConfirmed = true;
					TraceExpansionMilestone($"confirmed=DeployTransform; stage=hollywood-base; actor={yard.ActorID}; cell={yard.Location}");
				}

				return;
			}

			var mcv = world.Actors.FirstOrDefault(a => IsLive(a) && a.Owner == player &&
				a.Info.Name == "amcv" && a.IsIdle);
			if (mcv?.TraitOrDefault<Transforms>() is not { IsTraitDisabled: false, IsTraitPaused: false } transform)
				return;

			if (!transform.CanDeploy())
			{
				if (ticks % 250 == 0)
				{
					TraceExpansionMilestone($"deploy blocked; stage=hollywood-base; actor={mcv.ActorID}; cell={mcv.Location}");
					TryMoveHollywoodMcvToClearGround(mcv, transform.Info);
				}
				return;
			}

			var deploy = (IIssueDeployOrder)transform;
			if (!deploy.CanIssueDeployOrder(mcv, false)) return;

			world.IssueOrder(deploy.IssueDeployOrder(mcv, false));
			hollywoodDeployIssued = true;
			TraceExpansionMilestone($"queued=DeployTransform; stage=hollywood-base; actor={mcv.ActorID}; cell={mcv.Location}");
		}

		void TryMoveHollywoodMcvToClearGround(Actor mcv, TransformsInfo transform)
		{
			if (hollywoodDeployDestinations.Count >= 4 || mcv.TraitOrDefault<Mobile>() is not { } mobile)
				return;

			var yard = world.Map.Rules.Actors[transform.IntoActor];
			var footprint = yard.TraitInfo<BuildingInfo>();
			foreach (var cell in world.Map.FindTilesInCircle(mcv.Location, 8))
			{
				if (cell == mcv.Location || hollywoodDeployDestinations.Contains(cell) ||
					!player.Shroud.IsExplored(cell) || !mobile.CanEnterCell(cell) ||
					!world.CanPlaceBuilding(cell + transform.Offset, yard, footprint, mcv))
					continue;

				hollywoodDeployDestinations.Add(cell);
				world.IssueOrder(new Order("Move", mcv, Target.FromCell(world, cell), false));
				TraceExpansionMilestone($"queued=Move; stage=hollywood-base-relocate; actor={mcv.ActorID}; cell={cell}");
				return;
			}
		}

		void TickHollywoodEngineerProduction()
		{
			var buildOrder = hollywoodGrinderProbe && hollywoodAirAssaultProbe ?
				(hollywoodMixedDefenseProbe ? HollywoodMixedBuildOrder : HollywoodAirBuildOrder) :
				hollywoodArmoredEscortProbe || hollywoodGrinderProbe ? HollywoodArmoredBuildOrder : HollywoodBaseBuildOrder;
			if (hollywoodBuildIndex < buildOrder.Length)
			{
				var name = buildOrder[hollywoodBuildIndex];
				var queue = player.PlayerActor.TraitsImplementing<ProductionQueue>()
					.FirstOrDefault(q => q.Info.Type == "Building");
				if (queue == null) return;

				if (hollywoodPlacementRequested)
				{
					var building = world.Actors.FirstOrDefault(a => IsLive(a) && a.Owner == player && a.Info.Name == name);
					if (building == null) return;

					TraceExpansionMilestone($"confirmed=PlaceBuilding; stage=hollywood-base; item={name}; actor={building.ActorID}");
					hollywoodBuildIndex++;
					hollywoodBuildingRequested = hollywoodPlacementRequested = false;
				}
				else if (!hollywoodBuildingRequested && queue.CurrentItem() == null &&
					queue.BuildableItems().Any(definition => definition.Name == name))
				{
					world.IssueOrder(Order.StartProduction(queue.Actor, name, 1));
					hollywoodBuildingRequested = true;
					TraceExpansionMilestone($"queued=StartProduction; stage=hollywood-base; item={name}");
				}
				else if (hollywoodBuildingRequested && queue.CurrentItem() is { Done: true } completed && completed.Item == name &&
					TryPlaceCampaignProbeBuilding(queue, name, out var cell))
				{
					hollywoodPlacementRequested = true;
					if (hollywoodRelocateAirfieldProbe && name == "amradr")
						hollywoodAttemptedAirfieldCells.Add(cell);
					TraceExpansionMilestone($"queued=PlaceBuilding; stage=hollywood-base; item={name}; cell={cell}");
				}
				else if (ticks % 250 == 0)
					TraceExpansionMilestone($"waiting=Building; stage=hollywood-base; item={name}; requested={hollywoodBuildingRequested}; active={queue.CurrentItem()?.Item}; done={queue.CurrentItem()?.Done}");

				return;
			}

			if (hollywoodGrinderProbe)
			{
				if (hollywoodAirAssaultProbe)
					TickHollywoodAirAssault();
				else
					TickHollywoodGrinderProbe();
				return;
			}

			if (!hollywoodEngineerRequested)
			{
				var queue = player.PlayerActor.TraitsImplementing<ProductionQueue>()
					.FirstOrDefault(q => q.Info.Type == "Infantry" && q.CurrentItem() == null &&
						q.BuildableItems().Any(item => item.Name == "engineer"));
				if (queue == null) return;

				world.IssueOrder(Order.StartProduction(queue.Actor, "engineer", 1));
				hollywoodEngineerRequested = true;
				TraceExpansionMilestone("queued=StartProduction; stage=hollywood-base; item=engineer");
			}
			else if (!hollywoodAirportCaptureConfirmed)
			{
				var engineer = world.Actors.FirstOrDefault(a => IsLive(a) && a.Owner == player && a.Info.Name == "engineer");
				if (!hollywoodEngineerConfirmed && engineer != null)
				{
					hollywoodEngineerConfirmed = true;
					TraceExpansionMilestone($"confirmed=StartProduction; stage=hollywood-base; actor={engineer.ActorID}/engineer; cell={engineer.Location}");
				}

				TickHollywoodAirportCapture(engineer);
			}
		}

		void TickHollywoodAirportCapture(Actor engineer)
		{
			if ((hollywoodAirportEscortProbe || hollywoodArmoredEscortProbe) &&
				!hollywoodAirportCaptureIssued && !HollywoodAirportEscortReady())
				return;

			var airport = world.Actors.FirstOrDefault(a => IsLive(a) && a.Info.Name == "cala05" &&
				a.CanBeViewedByPlayer(player) && !world.FogObscures(a));
			if (hollywoodAirportCaptureIssued)
			{
				if (airport?.Owner == player)
				{
					hollywoodAirportCaptureConfirmed = true;
					TraceExpansionMilestone($"confirmed=CaptureActor; stage=hollywood-airport; target={airport.ActorID}/cala05");
				}

				return;
			}

			if (engineer == null || !engineer.IsIdle) return;

			if (airport == null)
			{
				// Use the waypoint shown by the authored LAX briefing, never a hidden actor's location.
				if (!hollywoodAirportApproachIssued && WaypointCell(11) is { } approach &&
					world.Map.Contains(approach) && player.Shroud.IsExplored(approach))
				{
					world.IssueOrder(new Order("Move", engineer, Target.FromCell(world, approach), false));
					hollywoodAirportApproachIssued = true;
					TraceExpansionMilestone($"queued=Move; stage=hollywood-airport; actor={engineer.ActorID}; cell={approach}");
				}

				return;
			}

			var target = Target.FromActor(airport);
			foreach (var issuer in engineer.TraitsImplementing<IIssueOrder>())
				foreach (var targeter in issuer.Orders.Where(o => o.OrderID == "CaptureActor"))
				{
					var modifiers = TargetModifiers.None;
					string cursor = null;
					if (!targeter.CanTarget(engineer, target, ref modifiers, ref cursor)) continue;
					var order = issuer.IssueOrder(engineer, targeter, target, false);
					if (order == null) continue;

					world.IssueOrder(order);
					hollywoodAirportCaptureIssued = true;
					TraceExpansionMilestone($"queued=CaptureActor; stage=hollywood-airport; actor={engineer.ActorID}; target={airport.ActorID}/cala05");
					return;
				}
		}

		bool TickHollywoodInfantryLead()
		{
			if (!hollywoodInfantryLeadProbe || !hollywoodGroupedGrinderProbe || hollywoodInfantryLeadFinished)
				return false;

			const int escortSize = 8;
			const int musterTicks = 1500;
			const int engagementTicks = 500;
			hollywoodInfantryLeadStart ??= ticks;
			var elapsed = ticks - hollywoodInfantryLeadStart.Value;
			var infantry = world.Actors.Count(a => IsLive(a) && a.Owner == player && a.Info.Name == "e1");
			var queue = player.PlayerActor.TraitsImplementing<ProductionQueue>()
				.FirstOrDefault(q => q.Info.Type == "Infantry");
			if (!hollywoodInfantryOrdered && infantry < escortSize && queue != null && queue.CurrentItem() == null &&
				queue.BuildableItems().Any(item => item.Name == "e1"))
			{
				world.IssueOrder(Order.StartProduction(queue.Actor, "e1", escortSize - infantry));
				hollywoodInfantryOrdered = true;
				TraceExpansionMilestone($"queued=StartProduction; stage=hollywood-infantry-lead; item=e1; count={escortSize - infantry}");
			}

			if (!hollywoodInfantryEngaged && (infantry >= escortSize || elapsed >= musterTicks))
			{
				hollywoodInfantryEngaged = true;
				TraceExpansionMilestone($"stage=hollywood-infantry-lead; infantry={infantry}; musterTicks={elapsed}");
			}

			if (elapsed < musterTicks + engagementTicks && (!hollywoodInfantryEngaged || infantry > 0))
			{
				if (hollywoodInfantryEngaged)
					TickExpansionCombatProbe(infantryOnly: true);
				return true;
			}

			hollywoodInfantryLeadFinished = true;
			TraceExpansionMilestone($"stage=hollywood-infantry-lead; armorHoldEnded=true; infantry={infantry}; elapsed={elapsed}");
			return false;
		}

		void TickHollywoodAirAssault()
		{
			const int harrierLimit = 36;
			var harriers = world.Actors.Count(a => IsLive(a) && a.Owner == player && a.Info.Name == "orca");
			var replacements = Math.Min(4 - harriers, harrierLimit - hollywoodHarriersOrdered);
			var queue = player.PlayerActor.TraitsImplementing<ProductionQueue>()
				.FirstOrDefault(q => q.Info.Type == "Aircraft");
			var current = queue?.CurrentItem();
			if (ticks % 250 == 0)
			{
				var idleHarriers = world.Actors.Count(a => IsLive(a) && a.Owner == player && a.Info.Name == "orca" && a.IsIdle);
				var visibleGrinders = world.Actors.Count(a => IsLive(a) && a.Info.Name == "yagrnd" &&
					player.RelationshipWith(a.Owner) == PlayerRelationship.Enemy && a.CanBeViewedByPlayer(player) && !world.FogObscures(a));
				var resources = player.PlayerActor.TraitOrDefault<PlayerResources>();
				TraceExpansionMilestone($"stage=hollywood-air; harriers={harriers}; idleHarriers={idleHarriers}; visibleGrinders={visibleGrinders}; cash={resources?.Cash}; ore={resources?.Resources}; aircraftQueue={current?.Item}; remaining={current?.RemainingTime}");
				if (hollywoodAntiAirEscortProbe && ticks % 1000 == 0 && hollywoodCleanupSamples < 128)
				{
					hollywoodCleanupSamples++;
					var miners = world.Actors.Where(a => IsLive(a) && a.Owner == player && a.Info.Name == "cmin")
						.OrderBy(a => a.ActorID).Take(8).Select(a =>
							$"{a.ActorID}@{a.Location}:hp={a.TraitOrDefault<IHealth>()?.HP}:" +
							$"cargo={a.TraitsImplementing<IStoresResources>().Sum(store => store.ContentsSum)}:" +
							$"{a.CurrentActivity?.GetType().Name}");
					var buildings = world.Actors.Where(a => IsLive(a) && IsBuilding(a) && !IsInsignificant(a) &&
						a.Owner.InternalName is "YuriCountry" or "Yuri2").ToArray();
					var visible = buildings.Count(a => a.CanBeViewedByPlayer(player) && !world.FogObscures(a));
					var aircraft = world.Actors.Where(a => IsLive(a) && a.Owner == player && a.Info.Name == "orca")
						.OrderBy(a => a.ActorID).Take(8).Select(a =>
							$"{a.ActorID}@{a.Location}:ammo={a.TraitOrDefault<AmmoPool>()?.CurrentAmmoCount}:" +
							$"{string.Join("/", a.CurrentActivity?.DebugLabelComponents().Take(8) ?? Enumerable.Empty<string>())}");
					var phase = firedTriggers.Contains("0CDDC84C") ? "cleanup" : "grinder";
					Log.Write("debug", $"Campaign {phase} audit: tick={ticks}; remainingBuildings={buildings.Length}; visibleBuildings={visible}; " +
						$"cash={resources?.Cash}; ore={resources?.Resources}; idleHarriers={idleHarriers}; orders={expansionDefenseOrders}; " +
						$"aircraft={string.Join("|", aircraft)}; miners={string.Join("|", miners)}");

					if (phase == "cleanup" && visible is > 0 and <= 4 && idleHarriers > 0)
						TraceHollywoodCleanupTargets(buildings);
				}
			}

			if (hollywoodAirRecoveryBudgetProbe && replacements > 0 && queue != null && current == null)
				replacements = AffordableHollywoodHarriers(queue, replacements);

			var orderedHarriers = replacements > 0 && queue != null && current == null && queue.BuildableItems().Any(item => item.Name == "orca");
			if (orderedHarriers)
			{
				world.IssueOrder(Order.StartProduction(queue!.Actor, "orca", replacements));
				hollywoodHarriersOrdered += replacements;
				TraceExpansionMilestone($"queued=StartProduction; stage=hollywood-air; item=orca; count={replacements}; totalOrdered={hollywoodHarriersOrdered}");
			}

			var grindersRemain = world.Actors.Any(a => IsLive(a) && a.Info.Name == "yagrnd" &&
				player.RelationshipWith(a.Owner) == PlayerRelationship.Enemy);
			TickHollywoodAirBaseRecovery();
			if (hollywoodMixedDefenseProbe)
				TickHollywoodMixedDefense(hollywoodAntiAirEscortProbe && !grindersRemain,
					!grindersRemain && harriers < 3 && hollywoodHarriersOrdered < harrierLimit ? queue : null, orderedHarriers);
			else
				TickHollywoodAirBaseDefense();
			if (hollywoodMixedDefenseProbe && (!grindersRemain || hollywoodAntiAirEscortProbe))
				TickHollywoodMixedGroundAssault(grindersRemain);

			var muster = hollywoodHarriersOrdered > 4 &&
				(grindersRemain ? hollywoodAirMusterProbe : hollywoodCleanupAirMusterProbe);
			const int sortieSize = 3;
			if (muster && world.Actors.Count(a => IsLive(a) && a.Owner == player && a.IsIdle && IsArmedHollywoodHarrier(a)) < sortieSize)
				return;

			TickExpansionCombatProbe(objectiveActor: "yagrnd", stage: "hollywood-air",
				actorFilter: muster ? IsArmedHollywoodHarrier : a => a.Info.Name == "orca",
				targetFilter: a => IsBuilding(a) && (grindersRemain ||
					(a.Owner.InternalName is "YuriCountry" or "Yuri2") && !IsInsignificant(a)),
				includeAircraft: true, orderLimit: muster ? sortieSize : 1);
		}

		void TraceHollywoodCleanupTargets(Actor[] buildings)
		{
			var armed = world.Actors.Where(a => IsLive(a) && a.Owner == player && a.IsIdle && IsArmedHollywoodHarrier(a))
				.OrderBy(a => a.ActorID).Take(4).ToArray();
			foreach (var building in buildings.Where(a => a.CanBeViewedByPlayer(player) && !world.FogObscures(a)).OrderBy(a => a.ActorID))
			{
				var target = Target.FromActor(building);
				var eligibility = new List<string>();
				foreach (var harrier in armed)
				{
					var seen = expansionDefenseAttempts.TryGetValue((harrier.ActorID, building.ActorID), out var previous);
					var canTarget = harrier.TraitsImplementing<IIssueOrder>().SelectMany(issuer => issuer.Orders)
						.Where(targeter => targeter.OrderID == "Attack").Any(targeter =>
						{
							var modifiers = TargetModifiers.None;
							string cursor = null;
							return targeter.CanTarget(harrier, target, ref modifiers, ref cursor);
						});
					eligibility.Add($"{harrier.ActorID}:attack={canTarget}:attempts={previous.Count}:ready={ExpansionDefenseRetryReady(seen, ticks, previous.Tick)}");
				}

				Log.Write("debug", $"Campaign cleanup target: tick={ticks}; actor={building.ActorID}/{building.Info.Name}; " +
					$"owner={building.Owner.InternalName}; relationship={player.RelationshipWith(building.Owner)}; " +
					$"positioned={LegalPlaythroughHasPosition(building)}; harriers={string.Join("|", eligibility)}");
			}
		}

		static bool IsArmedHollywoodHarrier(Actor actor) =>
			actor.Info.Name == "orca" && actor.TraitOrDefault<AmmoPool>()?.HasAmmo == true;

		readonly bool hollywoodAirMusterProbe = Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_HOLLYWOOD_AIR_MUSTER_PROBE") == "1";
		readonly bool hollywoodCleanupAirMusterProbe = Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_HOLLYWOOD_CLEANUP_AIR_MUSTER_PROBE") == "1";
		readonly bool hollywoodAirRecoveryBudgetProbe = Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_HOLLYWOOD_AIR_RECOVERY_BUDGET_PROBE") == "1";

		int AffordableHollywoodHarriers(ProductionQueue aircraftQueue, int requested)
		{
			var rules = world.Map.Rules.Actors;
			var aircraftCost = aircraftQueue.GetProductionCost(rules["orca"]);
			if (aircraftCost <= 0)
				return requested;

			return (int)Math.Min(requested, Math.Max(0L, HollywoodAvailableProductionBudget()) / aircraftCost);
		}

		long HollywoodAvailableProductionBudget()
		{
			var rules = world.Map.Rules.Actors;
			var resources = player.PlayerActor.TraitOrDefault<PlayerResources>();
			long available = resources?.GetCashAndResources() ?? 0;
			foreach (var queue in player.PlayerActor.TraitsImplementing<ProductionQueue>())
			{
				var recoveryItem = queue.Info.Type switch
				{
					"Building" => "amradr",
					"Vehicle" => "cmin",
					_ => null
				};
				var recoveryQueued = false;
				var refineryQueued = false;
				foreach (var item in queue.AllQueued())
				{
					available -= item.RemainingCost;
					recoveryQueued |= item.Item == recoveryItem;
					refineryQueued |= item.Item == "garefn";
				}

				if (recoveryItem != null && !recoveryQueued)
					available -= queue.GetProductionCost(rules[recoveryItem]);

				// Rebuilding air command also requires a refinery.
				if (queue.Info.Type == "Building" && !refineryQueued &&
					!world.Actors.Any(a => IsLive(a) && a.Owner == player && a.Info.Name == "garefn"))
					available -= queue.GetProductionCost(rules["garefn"]);
			}

			return available;
		}

		readonly bool hollywoodAntiAirEscortProbe = Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_HOLLYWOOD_ANTI_AIR_ESCORT_PROBE") == "1";
		readonly bool hollywoodEscortMusterProbe = Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_HOLLYWOOD_ESCORT_MUSTER_PROBE") == "1";

		void TickHollywoodMixedGroundAssault(bool grindersRemain)
		{
			const int reserveCount = 2;
			var tanks = world.Actors.Where(a => IsLive(a) && a.Owner == player && a.Info.Name == "mtnk")
				.OrderBy(a => a.ActorID).ToArray();
			if (tanks.Length <= reserveCount) return;

			var assaultTanks = tanks.Skip(reserveCount).ToHashSet();
			var muster = hollywoodAntiAirEscortProbe && hollywoodEscortMusterProbe;
			if (muster && assaultTanks.Count(a => a.IsIdle) < 3)
				return;

			var screen = hollywoodEscortScreenProbe && muster;
			TickExpansionCombatProbe(objectiveActor: grindersRemain && !screen ? "ytnk" : "yaggun", stage: "hollywood-mixed-ground-assault",
				actorFilter: assaultTanks.Contains,
				targetFilter: a => a.Info.Name == "ytnk" || !grindersRemain && IsBuilding(a) && !IsInsignificant(a) &&
					(a.Owner.InternalName is "YuriCountry" or "Yuri2") ||
					screen && (a.Info.Name is "init" or "yaggun" || a.TraitOrDefault<MindController>() != null),
				orderLimit: muster ? 4 : 1, prioritizeMindControllers: screen);
		}

		readonly bool hollywoodEscortScreenProbe = Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_HOLLYWOOD_ESCORT_SCREEN_PROBE") == "1";

		readonly bool hollywoodSharedProductionBudgetProbe = Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_HOLLYWOOD_SHARED_PRODUCTION_BUDGET_PROBE") == "1";

		void TickHollywoodMixedDefense(bool cleanupReinforcements, ProductionQueue aircraftShortfallQueue, bool orderedHarriers)
		{
			var tankLimit = cleanupReinforcements ? 48 : 24;
			const int desiredTanks = 6;
			const int defenseRadiusSquared = 12 * 1024 * 12 * 1024;
			var yard = world.Actors.FirstOrDefault(a => IsLive(a) && a.Owner == player && a.Info.Name == "gacnst");
			if (yard == null) return;

			var tanks = world.Actors.Count(a => IsLive(a) && a.Owner == player && a.Info.Name == "mtnk");
			var replacements = Math.Min(desiredTanks - tanks, tankLimit - hollywoodGrinderTanksOrdered);
			var queue = player.PlayerActor.TraitsImplementing<ProductionQueue>()
				.FirstOrDefault(q => q.Info.Type == "Vehicle");
			if (hollywoodSharedProductionBudgetProbe && cleanupReinforcements && replacements > 0 && queue != null && queue.CurrentItem() == null)
			{
				var rules = world.Map.Rules.Actors;
				var available = HollywoodAvailableProductionBudget();
				// Aircraft orders from this tick are not visible in the production queue yet.
				if (orderedHarriers)
					replacements = 0;
				else
				{
					if (aircraftShortfallQueue != null && aircraftShortfallQueue.CurrentItem() == null &&
						aircraftShortfallQueue.BuildableItems().Any(item => item.Name == "orca"))
						available -= aircraftShortfallQueue.GetProductionCost(rules["orca"]);

					var tankCost = queue.GetProductionCost(rules["mtnk"]);
					if (tankCost > 0)
						replacements = (int)Math.Min(replacements, Math.Max(0L, available) / tankCost);
				}
			}

			// Restore harvesting before spending the last credits on more defenders.
			if (hollywoodReplacementMinersOrdered < 3 && queue != null && queue.CurrentItem() == null &&
				!world.Actors.Any(a => IsLive(a) && a.Owner == player && a.Info.Name == "cmin") &&
				queue.BuildableItems().Any(item => item.Name == "cmin"))
			{
				world.IssueOrder(Order.StartProduction(queue.Actor, "cmin", 1));
				hollywoodReplacementMinersOrdered++;
				TraceExpansionMilestone("queued=StartProduction; stage=hollywood-mixed-defense; item=cmin; count=1");
			}
			else if (replacements > 0 && queue != null && queue.CurrentItem() == null &&
				queue.BuildableItems().Any(item => item.Name == "mtnk"))
			{
				world.IssueOrder(Order.StartProduction(queue.Actor, "mtnk", replacements));
				hollywoodGrinderTanksOrdered += replacements;
				TraceExpansionMilestone($"queued=StartProduction; stage=hollywood-mixed-defense; item=mtnk; count={replacements}");
			}

			TickExpansionCombatProbe(objectiveActor: "ytnk", stage: "hollywood-mixed-defense",
				actorFilter: a => a.Info.Name == "mtnk",
				targetFilter: a => (a.CenterPosition - yard.CenterPosition).HorizontalLengthSquared <= defenseRadiusSquared &&
					(a.Info.Name is "clnt" or "init" or "ytnk" or "ltnk" or "yaggun"));
		}

		void TickHollywoodAirBaseDefense()
		{
			const int defenderLimit = 32;
			const int desiredDefenders = 10;
			const int defenseRadiusSquared = 12 * 1024 * 12 * 1024;
			var yard = world.Actors.FirstOrDefault(a => IsLive(a) && a.Owner == player && a.Info.Name == "gacnst");
			if (yard == null) return;

			var defenders = world.Actors.Count(a => IsLive(a) && a.Owner == player && a.Info.Name is "e1" or "ggi");
			var replacements = Math.Min(desiredDefenders - defenders, defenderLimit - hollywoodAirDefendersOrdered);
			if (replacements > 0)
			{
				var queue = player.PlayerActor.TraitsImplementing<ProductionQueue>()
					.FirstOrDefault(q => q.Info.Type == "Infantry" && q.CurrentItem() == null &&
						q.BuildableItems().Any(item => item.Name == "ggi"));
				if (queue != null)
				{
					world.IssueOrder(Order.StartProduction(queue.Actor, "ggi", replacements));
					hollywoodAirDefendersOrdered += replacements;
					TraceExpansionMilestone($"queued=StartProduction; stage=hollywood-air-defense; item=ggi; count={replacements}; totalOrdered={hollywoodAirDefendersOrdered}");
				}
			}

			TickExpansionCombatProbe(objectiveActor: "ytnk", stage: "hollywood-air-defense",
				actorFilter: a => a.Info.Name is "e1" or "ggi",
				targetFilter: a => a.Info.HasTraitInfo<MobileInfo>() &&
					(a.CenterPosition - yard.CenterPosition).HorizontalLengthSquared <= defenseRadiusSquared);
		}

		void TickHollywoodAirBaseRecovery()
		{
			const int rebuildLimit = 8;
			var queue = player.PlayerActor.TraitsImplementing<ProductionQueue>()
				.FirstOrDefault(q => q.Info.Type == "Building");
			if (queue == null) return;

			if (hollywoodAirRebuildItem != null)
			{
				var item = queue.CurrentItem();
				var excludedCells = hollywoodRelocateAirfieldProbe && hollywoodAirRebuildItem == "amradr"
					? hollywoodAttemptedAirfieldCells : null;
				if (item == null)
					hollywoodAirRebuildItem = null;
				else if (item.Done && item.Item == hollywoodAirRebuildItem &&
					(excludedCells == null || excludedCells.Count <= rebuildLimit) &&
					TryPlaceCampaignProbeBuilding(queue, item.Item, out var cell, excludedCells))
				{
					excludedCells?.Add(cell);
					TraceExpansionMilestone($"queued=PlaceBuilding; stage=hollywood-air-recovery; item={item.Item}; cell={cell}");
				}
				return;
			}

			if (hollywoodAirRebuildOrders >= rebuildLimit || queue.CurrentItem() != null) return;
			foreach (var name in hollywoodMixedDefenseProbe ? HollywoodMixedBuildOrder : HollywoodAirBuildOrder)
			{
				if (name == "garefn" && !hollywoodAirRecoveryBudgetProbe ||
					world.Actors.Any(a => IsLive(a) && a.Owner == player && a.Info.Name == name) ||
					!queue.BuildableItems().Any(item => item.Name == name)) continue;

				world.IssueOrder(Order.StartProduction(queue.Actor, name, 1));
				hollywoodAirRebuildItem = name;
				hollywoodAirRebuildOrders++;
				TraceExpansionMilestone($"queued=StartProduction; stage=hollywood-air-recovery; item={name}; attempt={hollywoodAirRebuildOrders}");
				return;
			}
		}

		void TickHollywoodGrinderProbe()
		{
			const int tankCount = 8;
			const int tankOrderLimit = 24;
			var tankActors = world.Actors.Where(a => IsLive(a) && a.Owner == player && a.Info.Name == "mtnk").ToArray();
			var tanks = tankActors.Length;
			var replacements = System.Math.Min(tankCount - tanks, tankOrderLimit - hollywoodGrinderTanksOrdered);
			var queue = player.PlayerActor.TraitsImplementing<ProductionQueue>()
				.FirstOrDefault(q => q.Info.Type == "Vehicle");
			var queuedTanks = replacements > 0 && queue != null && queue.CurrentItem() == null &&
				queue.BuildableItems().Any(item => item.Name == "mtnk");
			if (queuedTanks)
			{
				world.IssueOrder(Order.StartProduction(queue.Actor, "mtnk", replacements));
				hollywoodGrinderTanksOrdered += replacements;
				TraceExpansionMilestone($"queued=StartProduction; stage=hollywood-grinders; item=mtnk; count={replacements}; totalOrdered={hollywoodGrinderTanksOrdered}");
			}

			if (ticks % 500 == 0)
			{
				var visibleGrinders = world.Actors.Count(a => IsLive(a) && a.Info.Name == "yagrnd" &&
					player.RelationshipWith(a.Owner) == PlayerRelationship.Enemy && a.CanBeViewedByPlayer(player) && !world.FogObscures(a));
				var resources = player.PlayerActor.TraitOrDefault<PlayerResources>();
				TraceExpansionMilestone($"stage=hollywood-grinders; tanks={tanks}; visibleGrinders={visibleGrinders}; cash={resources?.Cash}; ore={resources?.Resources}; vehicleQueue={queue?.CurrentItem()?.Item}");
			}

			if (TickHollywoodInfantryLead()) return;

			if (!hollywoodGrinderAssaultStarted && tanks < tankCount) return;
			hollywoodGrinderAssaultStarted = true;
			if (hollywoodGroupedGrinderProbe)
			{
				foreach (var tank in world.Actors.Where(a => hollywoodReleasedGrinderTanks.Contains(a.ActorID) && IsLive(a) &&
					a.Owner != player && a.TraitOrDefault<MindControllable>()?.Master != null))
				{
					if (!hollywoodReportedControlledTanks.Add(tank.ActorID)) continue;
					var master = tank.Trait<MindControllable>().Master;
					TraceExpansionMilestone($"stage=hollywood-grinders; mindControlled={tank.ActorID}; controller={master.ActorID}/{master.Info.Name}; owner={tank.Owner.InternalName}");
				}

				var waiting = tankActors.Where(a => a.IsIdle && !hollywoodReleasedGrinderTanks.Contains(a.ActorID)).ToArray();
				var finalWave = hollywoodInfantryLeadProbe && waiting.Length > 0 && !queuedTanks &&
					hollywoodGrinderTanksOrdered == tankOrderLimit && queue != null && queue.CurrentItem() == null;
				if (waiting.Length >= 6 || finalWave)
				{
					foreach (var tank in waiting)
						hollywoodReleasedGrinderTanks.Add(tank.ActorID);
					TraceExpansionMilestone($"stage=hollywood-grinders; releasedWave={string.Join(",", waiting.Select(a => a.ActorID))}");
				}
			}

			TickExpansionCombatProbe();
		}

		void TickExpansionCombatProbe(bool infantryOnly = false, string objectiveActor = null, string stage = "hollywood",
			Func<Actor, bool> targetFilter = null, Func<Actor, bool> actorFilter = null, bool includeAircraft = false, int orderLimit = 1,
			bool prioritizeMindControllers = false)
		{
			var orderedActors = orderLimit > 1 ? new HashSet<uint>() : null;
			for (var i = 0; i < orderLimit; i++)
			{
				var ordered = TryIssueExpansionCombatOrder(infantryOnly, objectiveActor, stage, targetFilter, actorFilter, includeAircraft, orderedActors,
					prioritizeMindControllers);
				if (!ordered)
					break;
			}
		}

		bool TryIssueExpansionCombatOrder(bool infantryOnly, string objectiveActor, string stage,
			Func<Actor, bool> targetFilter, Func<Actor, bool> actorFilter, bool includeAircraft, HashSet<uint> orderedActors, bool prioritizeMindControllers)
		{
			if (expansionDefenseOrders >= 1024) return false;
			var grouped = objectiveActor == null && hollywoodGrinderProbe && hollywoodGroupedGrinderProbe;
			var prioritizeLocalThreats = grouped && hollywoodLocalThreatProbe;
			const int localThreatRadiusSquared = 10 * 1024 * 10 * 1024;

			var targets = world.Actors.Where(a => IsBattlefieldActor(a) && LegalPlaythroughHasPosition(a) &&
				player.RelationshipWith(a.Owner) == PlayerRelationship.Enemy && a.CanBeViewedByPlayer(player) &&
				(targetFilter == null || targetFilter(a)) &&
				((objectiveActor == null && !hollywoodGrinderProbe) || !world.FogObscures(a))).ToArray();
			foreach (var actor in world.Actors.Where(a => IsLive(a) && a.Owner == player && a.IsIdle &&
				(IsPlayerControllableActor(a) || includeAircraft && a.Info.HasTraitInfo<AircraftInfo>() &&
					a.Info.HasTraitInfo<ISelectableInfo>()) &&
				LegalPlaythroughHasPosition(a) && (!infantryOnly || a.Info.Name == "e1") &&
				(actorFilter == null || actorFilter(a)) &&
				(orderedActors == null || !orderedActors.Contains(a.ActorID)) &&
				(!grouped || a.Info.Name != "mtnk" || hollywoodReleasedGrinderTanks.Contains(a.ActorID))).OrderBy(a => a.ActorID))
			{
				if (grouped && hollywoodGrinderAttackMoveProbe && actor.Info.Name == "mtnk" &&
					!hollywoodGrinderAttackMoveIssued.Contains(actor.ActorID))
				{
					var grinder = targets.Where(a => a.Info.Name == "yagrnd" && world.Map.Contains(a.Location))
						.OrderBy(a => (a.CenterPosition - actor.CenterPosition).HorizontalLengthSquared)
						.ThenBy(a => a.ActorID).FirstOrDefault();
					if (grinder != null)
					{
						hollywoodGrinderAttackMoveIssued.Add(actor.ActorID);
						world.IssueOrder(new Order("AttackMove", actor, Target.FromCell(world, grinder.Location), false));
						orderedActors?.Add(actor.ActorID);
						expansionDefenseOrders++;
						TraceExpansionMilestone($"queued=AttackMove; stage=hollywood-grinders; actor={actor.ActorID}; target={grinder.ActorID}; cell={grinder.Location}");
						return true;
					}
				}

				foreach (var enemy in targets.OrderBy(a => !prioritizeLocalThreats ||
						(a.CenterPosition - actor.CenterPosition).HorizontalLengthSquared > localThreatRadiusSquared ||
						!a.TraitsImplementing<AttackBase>().Any(attack => !attack.IsTraitDisabled))
					.ThenBy(a => !(grouped || prioritizeMindControllers) || a.TraitOrDefault<MindController>() == null)
					.ThenBy(a => a.Info.Name != (objectiveActor ?? "yagrnd"))
					.ThenBy(a => (a.CenterPosition - actor.CenterPosition).LengthSquared).ThenBy(a => a.ActorID))
				{
					var key = (actor.ActorID, enemy.ActorID);
					var seen = expansionDefenseAttempts.TryGetValue(key, out var previous);
					if (!ExpansionDefenseAttemptAllowed(previous.Count) || !ExpansionDefenseRetryReady(seen, ticks, previous.Tick)) continue;

					var target = Target.FromActor(enemy);
					foreach (var issuer in actor.TraitsImplementing<IIssueOrder>())
						foreach (var targeter in issuer.Orders.Where(o => o.OrderID == "Attack"))
						{
							var modifiers = TargetModifiers.None;
							string cursor = null;
							if (!targeter.CanTarget(actor, target, ref modifiers, ref cursor)) continue;
							var order = issuer.IssueOrder(actor, targeter, target, false);
							if (order == null) continue;

							world.IssueOrder(order);
							orderedActors?.Add(actor.ActorID);
							expansionDefenseOrders++;
							expansionDefenseAttempts[key] = (ticks, previous.Count + 1);
							TraceExpansionMilestone($"queued={order.OrderString}; stage={stage}; actor={actor.ActorID}/{actor.Info.Name}; target={enemy.ActorID}/{enemy.Info.Name}");
							return true;
						}
				}
			}

			return false;
		}

		readonly bool brainWashApproachProbe = Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_BRAIN_WASH_APPROACH_PROBE") == "1";
		readonly HashSet<uint> brainWashApproachOrders = new();
		readonly HashSet<CPos> brainWashApproachDestinations = new();

		bool TryIssueBrainWashApproach()
		{
			if (!brainWashApproachProbe || brainWashApproachOrders.Count >= 6 ||
				!firedTriggers.Contains("09AF146C") || WaypointCell(12) is not { } beacon)
				return false;

			// The original briefing points the player to waypoint M. Approach that
			// marker by cell orders and let the regular targeter handle any revealed enemy.
			foreach (var actor in world.Actors.Where(a => IsLive(a) && a.Owner == player && a.IsIdle &&
				IsPlayerControllableActor(a) && (a.Info.Name is "htnk" or "htk" or "boris") &&
				!brainWashApproachOrders.Contains(a.ActorID)).OrderBy(a => a.Info.Name == "boris").ThenBy(a => a.ActorID))
			{
				if (actor.TraitOrDefault<Mobile>() is not { } mobile)
					continue;

				foreach (var cell in world.Map.FindTilesInAnnulus(beacon, 4, 6)
					.OrderBy(c => (world.Map.CenterOfCell(c) - actor.CenterPosition).HorizontalLengthSquared))
				{
					if (brainWashApproachDestinations.Contains(cell) || !mobile.CanStayInCell(cell))
						continue;

					world.IssueOrder(new Order("AttackMove", actor, Target.FromCell(world, cell), false));
					brainWashApproachOrders.Add(actor.ActorID);
					brainWashApproachDestinations.Add(cell);
					TraceExpansionMilestone($"queued=AttackMove; stage=brain-wash-approach; actor={actor.ActorID}/{actor.Info.Name}; cell={cell}");
					return true;
				}
			}

			return false;
		}

		readonly HashSet<uint> sovietBaseApproachOrders = new();

		void TryIssueSovietBaseApproach()
		{
			if (sovietBaseApproachOrders.Count >= 4 || !triggers.TryGetValue("0962D87C", out var baseEntry))
				return;

			foreach (var actor in world.Actors.Where(a => IsLive(a) && a.Owner == player && a.IsIdle &&
				IsPlayerControllableActor(a) && (a.Info.Name is "htnk" or "htk" or "boris") &&
				!sovietBaseApproachOrders.Contains(a.ActorID)).OrderBy(a => a.Info.Name == "boris").ThenBy(a => a.ActorID))
			{
				if (actor.TraitOrDefault<Mobile>() is not { } mobile)
					continue;

				var destinations = baseEntry.Cells.Where(world.Map.Contains)
					.Where(c => mobile.CanStayInCell(c) && mobile.CanEnterCell(c, check: BlockedByActor.Immovable))
					.OrderBy(c => c.X).ThenBy(c => c.Y).ToList();
				if (destinations.Count == 0)
					continue;

				var path = mobile.PathFinder.FindPathToTargetCells(actor, actor.Location, destinations, BlockedByActor.Immovable);
				if (path.Count < 2)
					continue;

				var destination = path[0];
				world.IssueOrder(new Order("AttackMove", actor, Target.FromCell(world, destination), false));
				sovietBaseApproachOrders.Add(actor.ActorID);
				TraceExpansionMilestone($"queued=AttackMove; stage=time-shift-soviet-base; actor={actor.ActorID}/{actor.Info.Name}; cell={destination}");
				return;
			}
		}

		void TickExpansionCaptureProbe()
		{
			if (expansionCaptureProbeRequest == null || info.MapScenario || world.LocalPlayer != player ||
				!ExpansionCaptureProbeAllowed(info.Mission, expansionCaptureProbeRequest, world.IsReplay, world.LobbyInfo) ||
				productionAuditRequested || completionAuditWinningTrigger != null || playerTeamAudit ||
				objectiveAudit || accessAudit || tanyaEntryActive || inputLocked || ticks % 25 != 0)
				return;

			if (info.Mission == "yr-allied-02")
			{
				if (hollywoodBaseProbe)
					TickHollywoodBaseProbe();
				else
					TickExpansionCombatProbe();
				return;
			}

			if (info.Mission == "yr-soviet-01")
			{
				if (!firedTriggers.Contains("0B752F3C"))
					TickExpansionCombatProbe(objectiveActor: "gtgcan", stage: "time-shift-naval",
						targetFilter: a => a.Info.Name is "gtgcan" or "carrier" or "dest" or "aegis" or "dlph");
				else if (firedTriggers.Contains("0B8A231C") && !firedTriggers.Contains("094A4E1C"))
				{
					var defenders = ResolvePlayer("Confederation");
					TickExpansionCombatProbe(objectiveActor: "gapill", stage: "time-shift-pillboxes",
						targetFilter: a => a.Info.Name == "gapill" && a.Owner == defenders);
				}
				else if (firedTriggers.Contains("094A4ADC"))
				{
					TrackExpansionCaptureOrders();
					if (!firedTriggers.Contains("0BDE024C"))
						TryIssueExpansionCapture(a => a.Info.Name is "gapowra" or "gapowrb" or "gapowrc" or
							"gapowrd" or "gapowre" or "gapowrf", requireUnfogged: true);
					else if (firedTriggers.Contains("044163EC") && !firedTriggers.Contains("0962D87C"))
						TryIssueSovietBaseApproach();
					else if (firedTriggers.Contains("07A255BC") || firedTriggers.Contains("043EC4DC") ||
						firedTriggers.Contains("07A256AC"))
						TickExpansionCombatProbe(objectiveActor: "yapppt", stage: "time-shift-dominator",
							targetFilter: a => a.Info.Name == "yapppt");
				}
				return;
			}

			if (info.Mission == "yr-soviet-03")
			{
				TraceBrainWashBridges();
				var objective = !firedTriggers.Contains("09A29C5C") ? "napsyb" :
					!firedTriggers.Contains("0995432C") ? "yappet" : "";
				if (objective == "napsyb" && TryIssueBrainWashApproach())
					return;

				TickExpansionCombatProbe(objectiveActor: objective, stage: "brain-wash");
				return;
			}

			TickExpansionDefenseProbe();
			TickExpansionDefenseProductionProbe();
			TickExpansionTimeMachineRepairProbe();
			TickExpansionIslandProbe();
			TickExpansionCarrierProbe();
			DiagnoseExpansionDefensePath();

			// Independent of the per-order log budget so late battlefield evidence survives.
			if (ExpansionProgressTraceAllowed(Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_DEFENSE_PATH_TRACE") == "1", ticks, expansionProgressTraceCount))
			{
				expansionProgressTraceCount++;
				var survivors = world.Actors.Where(a => IsLive(a) && a.Owner == player &&
					LegalPlaythroughHasPosition(a) && !IsBuilding(a)).OrderBy(a => a.ActorID).Take(32)
					.Select(a => $"{a.ActorID}/{a.Info.Name}/{a.Location}/idle={a.IsIdle}/activity={a.CurrentActivity?.GetType().Name}");
				var queues = player.PlayerActor.TraitsImplementing<ProductionQueue>().Take(16)
					.Select(q => $"{q.Info.Type}:{q.CurrentItem()?.Item}");
				var enemyHouses = new[] { ResolvePlayer("13"), ResolvePlayer("15") };
				var enemies = world.Actors.Where(a => IsBattlefieldActor(a) && enemyHouses.Contains(a.Owner))
					.OrderBy(a => a.ActorID).Take(24).Select(a =>
						$"{a.ActorID}/{a.Info.Name}/{a.Location}/owner={a.Owner.InternalName}/visible={a.CanBeViewedByPlayer(player)}/idle={a.IsIdle}/activity={a.CurrentActivity?.GetType().Name}");
				Log.Write("debug", $"Campaign expansion progress: tick={ticks}; win={player.WinState}; orders={expansionDefenseOrders}; captured={expansionCaptureConfirmed}; defense={firedTriggers.Contains("0A8E0E9C")}; house13={CountLive(enemyHouses[0], null)}; house15={CountLive(enemyHouses[1], null)}; survivors={string.Join(";", survivors)}; enemies={string.Join(";", enemies)}; queues={string.Join(";", queues)}");
			}

			// Track actual attackers ordered against heavy tanks, including dead or
			// idle actors; a snapshot restricted to GGI cannot explain E1 failures.
			if (ticks % 500 == 0 && Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_DEFENSE_PATH_TRACE") == "1")
				foreach (var id in expansionDefenseAttempts.Keys.Select(k => k.Actor).Distinct().OrderBy(id => id).Take(256))
				{
					var actor = world.Actors.FirstOrDefault(a => a.ActorID == id);
					if (actor != null && (actor.Info.Name == "e1" || actor.Info.Name == "ggi"))
						LogLegalPlaythrough("defense ordered actor; " + ExpansionCombatDiagnostic(actor));
				}

			if (ticks % 1000 == 0 && firedTriggers.Contains("0A8E0E9C"))
				foreach (var actor in world.Actors.Where(a => IsBattlefieldActor(a) &&
					(a.Info.Name == "zep" || (a.Owner == player && (a.Info.Name == "fv" || a.Info.Name == "ggi"))))
					.OrderBy(a => a.ActorID).Take(16))
					LogLegalPlaythrough("defense combat detail; " + ExpansionCombatDiagnostic(actor));

			// Observe the original mission's two destruction conditions. This is
			// diagnostic output only, never an input to target selection or the UI.
			if (ticks % 500 == 0 && firedTriggers.Contains("0A8E0E9C"))
				foreach (var house in new[] { "13", "15" })
				{
					var owner = ResolvePlayer(house);
					var remaining = world.Actors.Where(a => IsBattlefieldActor(a) && a.Owner == owner)
						.OrderBy(a => a.ActorID).Take(12);
					LogLegalPlaythrough($"defense condition; house={house}/{owner?.InternalName}; alive={CountLive(owner, null)}; samples={string.Join(";", remaining.Select(a => $"{a.ActorID}/{a.Info.Name}/{a.Location}/visible={a.CanBeViewedByPlayer(player)}/idle={a.IsIdle}/activity={a.CurrentActivity?.GetType().Name}/teams={string.Join("|", teamScripts.Where(t => t.Actors.Contains(a)).Take(2).Select(t => $"{t.TeamId}:{t.Step}:{t.WaitForIdle}"))}"))}");
				}

			if (ticks % 500 == 0 && firedTriggers.Contains("0A8E0E9C"))
				foreach (var bridge in world.Actors.Where(a => IsBattlefieldActor(a) && a.Info.Name == "casanf09").Take(4))
					LogLegalPlaythrough($"defense bridge; actor={bridge.ActorID}; cell={bridge.Location}; hp={bridge.TraitOrDefault<Health>()?.HP}; owner={bridge.Owner.InternalName}");

			// Bounded, opt-in evidence for late defense stalls: report the actual
			// survivors and currently buildable units, without issuing new orders.
			if (ticks % 1000 == 0 && firedTriggers.Contains("0A8E0E9C") &&
				Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_DEFENSE_PATH_TRACE") == "1")
			{
				var survivors = world.Actors.Where(a => IsLive(a) && a.Owner == player &&
					LegalPlaythroughHasPosition(a) && !IsBuilding(a)).OrderBy(a => a.ActorID).Take(32)
					.Select(a => $"{a.ActorID}/{a.Info.Name}/{a.Location}/idle={a.IsIdle}/activity={a.CurrentActivity?.GetType().Name}");
				var queues = player.PlayerActor.TraitsImplementing<ProductionQueue>().Take(16)
					.Select(q => $"{q.Info.Type}:current={q.CurrentItem()?.Item}:buildable={string.Join(",", q.BuildableItems().Select(a => a.Name).OrderBy(n => n).Take(32))}");
				LogLegalPlaythrough($"defense survivors; {string.Join(";", survivors)}; queues={string.Join(";", queues)}");
			}

			TrackExpansionCaptureOrders();

			if (ticks % 250 == 0)
				LogLegalPlaythrough($"capture progress; confirmed={expansionCaptureConfirmed}; pending={expansionCaptureAssignments.Count}; engineers={world.Actors.Count(a => IsLive(a) && a.Owner == player && a.Info.Name == "engineer")}; visiblePlants={world.Actors.Count(a => IsLive(a) && a.Info.Name.StartsWith("capowr", StringComparison.Ordinal) && a.CanBeViewedByPlayer(player))}");

			if (ticks % 250 == 0 && expansionEngineerProductionRequested)
			{
				var queue = player.PlayerActor.TraitsImplementing<ProductionQueue>()
					.FirstOrDefault(q => q.Info.Type == "Infantry");
				LogLegalPlaythrough($"engineer production; item={queue?.CurrentItem()?.Item}; done={queue?.CurrentItem()?.Done}; cash={player.PlayerActor.Trait<PlayerResources>().GetCashAndResources()}; power={player.PlayerActor.Trait<PowerManager>().ExcessPower}");
			}

			if (ticks % 250 == 0)
				foreach (var transport in world.Actors.Where(a => IsLive(a) && a.Owner == player))
				{
					var cargo = transport.TraitOrDefault<Cargo>();
					if (cargo != null && cargo.Passengers.Any(p => p.Info.Name == "engineer"))
						LogLegalPlaythrough($"engineer transport={transport.ActorID}; type={transport.Info.Name}; cell={transport.Location}; activity={transport.CurrentActivity}; canUnload={cargo.CanUnload()}; passengers={string.Join(",", cargo.Passengers.Select(p => p.Info.Name))}");
				}

			// Exercise the same deploy/unload order available to the player. A loaded
			// engineer is not a missing reinforcement and must not be spawned again.
			foreach (var transport in world.Actors.Where(a => IsLive(a) && a.Owner == player && a.IsIdle))
			{
				var cargo = transport.TraitOrDefault<Cargo>();
				if (cargo == null || !cargo.Passengers.Any(p => p.Info.Name == "engineer") ||
					!cargo.CanUnload() || expansionUnloadRequests.Count >= 8 ||
					!expansionUnloadRequests.Add(transport.ActorID)) continue;
				world.IssueOrder(new Order("Unload", transport, false));
				LogLegalPlaythrough($"queued=Unload; transport={transport.ActorID}; type={transport.Info.Name}; cell={transport.Location}");
				return;
			}

			if (expansionCaptureConfirmed > 0 && !expansionEngineerProductionRequested)
			{
				var queue = player.PlayerActor.TraitsImplementing<ProductionQueue>()
					.FirstOrDefault(q => q.BuildableItems().Any(a => a.Name == "engineer"));
				if (queue != null)
				{
					world.IssueOrder(Order.StartProduction(queue.Actor, "engineer", 7));
					expansionEngineerProductionRequested = true;
					LogLegalPlaythrough("queued=StartProduction; item=engineer; count=7; stage=power-restoration");
				}
				else if (ticks % 250 == 0)
					LogLegalPlaythrough("engineer production unavailable under current real prerequisites");
			}

			TryIssueExpansionCapture(a => a.Info.Name.StartsWith("capowr", StringComparison.Ordinal) &&
				!a.Info.Name.EndsWith(".rubble", StringComparison.Ordinal));
		}

		void TrackExpansionCaptureOrders()
		{
			foreach (var assignment in expansionCaptureAssignments.ToArray())
			{
				if (IsLive(assignment.Value) && assignment.Value.Owner == player)
				{
					expansionCaptureConfirmed++;
					LogLegalPlaythrough($"capture confirmed={expansionCaptureConfirmed}; target={assignment.Value.ActorID}; type={assignment.Value.Info.Name}; owner={assignment.Value.Owner.InternalName}");
					expansionCaptureAssignments.Remove(assignment.Key);
				}
				else if (!IsLive(assignment.Key) || !IsLive(assignment.Value))
				{
					LogLegalPlaythrough($"capture interrupted; engineer={assignment.Key.ActorID}; target={assignment.Value.ActorID}; engineerLive={IsLive(assignment.Key)}; targetLive={IsLive(assignment.Value)}");
					expansionCaptureAssignments.Remove(assignment.Key);
				}
			}
		}

		void TryIssueExpansionCapture(Func<Actor, bool> targetFilter, bool requireUnfogged = false)
		{
			if (expansionCaptureAttempts >= 16 || expansionCaptureAssignments.Count >= 8) return;
			foreach (var engineer in world.Actors.Where(a => IsLive(a) && a.Owner == player &&
				a.Info.Name == "engineer" && a.IsIdle && !expansionCaptureAssignments.ContainsKey(a)).OrderBy(a => a.ActorID))
			{
				foreach (var plant in world.Actors.Where(a => IsLive(a) && a.Owner != player &&
					targetFilter(a) && a.CanBeViewedByPlayer(player) && (!requireUnfogged || !world.FogObscures(a)) &&
					!expansionCaptureAssignments.ContainsValue(a))
					.OrderBy(a => (a.CenterPosition - engineer.CenterPosition).LengthSquared).ThenBy(a => a.ActorID))
				{
					var target = Target.FromActor(plant);
					foreach (var issuer in engineer.TraitsImplementing<IIssueOrder>())
						foreach (var targeter in issuer.Orders.Where(o => o.OrderID == "CaptureActor"))
						{
							var modifiers = TargetModifiers.None;
							string cursor = null;
							if (!targeter.CanTarget(engineer, target, ref modifiers, ref cursor)) continue;
							var order = issuer.IssueOrder(engineer, targeter, target, false);
							if (order == null) continue;
							world.IssueOrder(order);
							expansionCaptureAssignments.Add(engineer, plant);
							expansionCaptureAttempts++;
							LogLegalPlaythrough($"queued={order.OrderString}; engineer={engineer.ActorID}; from={engineer.Location}; target={plant.ActorID}; targetCell={plant.Location}");
							return;
						}
				}
			}
		}
	}
}
