using System;
using System.Linq;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Network;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	// Diagnostic input driver only: follows the same targeters/order queue as local input.
	// It must never resolve orders directly or mutate the scenario to achieve victory.
	public sealed partial class RetailCampaignRuntime
	{
		// Keep the sweep inside the mission's projected playable rows (12..115).
		// The previous 84,38 / 84,45 destinations were outside, exhausting the sweep.
		static bool LegalPlaythroughHasPosition(Actor actor) => actor?.OccupiesSpace != null;

		static bool LegalBuildingPlacementConfirmed(int before, int current) => current > before;

		static bool LegalSeaSearchReady(bool idle, int elapsedTicks) => idle && elapsedTicks >= 25;

		static readonly CPos[] LegalSeaSearchRoute = { new(76, 34), new(78, 30), new(70, 32), new(62, 34) };
		readonly bool legalPlaythroughRequested =
			Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_LEGAL_PLAYTHROUGH") == "allied-01";
		Actor legalPlaythroughTarget;
		int legalPlaythroughLastOrder;
		int legalPlaythroughLogCount;
		int legalPlaythroughShips;
		bool legalPlaythroughFortMove;
		bool legalPlaythroughFortRecorded;
		int legalPlaythroughSeaSearch;
		int legalPlaythroughProductionStage;
		int legalPlaythroughBuildIndex;
		int legalPlaythroughBuildingCountBefore;
		bool legalPlaythroughTanyaRetreated;
		static readonly string[] LegalBaseBuildOrder = { "gapowr", "gapowr", "gapile" };
		bool legalPlaythroughAssaultStarted;
		ProductionQueue legalPlaythroughBuildingQueue;
		ProductionQueue legalPlaythroughInfantryQueue;

		static bool LegalPlaythroughAllowed(string mission, bool requested, bool replay, Session session)
			=> requested && mission == "allied-01" && !replay &&
				MultiplayerCheatPolicy.AllowsCheats(session) && session.NonBotClients.Count() == 1;

		void TickLegalPlaythrough()
		{
			if (!legalPlaythroughRequested || info.MapScenario || world.LocalPlayer != player ||
				!LegalPlaythroughAllowed(info.Mission, legalPlaythroughRequested, world.IsReplay, world.LobbyInfo) ||
				productionAuditRequested || completionAuditWinningTrigger != null || playerTeamAudit ||
				objectiveAudit || accessAudit || tanyaEntryActive || inputLocked)
				return;

			var tanya = world.Actors.FirstOrDefault(a => IsLive(a) && a.Owner == player && a.Info.Name == "tany");
			if (tanya == null)
				return;

			if (legalPlaythroughTarget != null && !IsLive(legalPlaythroughTarget))
			{
				legalPlaythroughShips++;
				LogLegalPlaythrough($"confirmed ship removal={legalPlaythroughShips}; actor={legalPlaythroughTarget.ActorID}; dead={legalPlaythroughTarget.IsDead}; disposed={legalPlaythroughTarget.Disposed}");
				legalPlaythroughTarget = null;
			}
			if (legalPlaythroughShips == 4 && !legalPlaythroughFortMove && tanya.IsIdle)
			{
				var fort = WaypointCell(16);
				if (fort != null)
				{
					world.IssueOrder(new Order("AttackMove", tanya, Target.FromCell(world, fort.Value), false));
					legalPlaythroughFortMove = true;
					LogLegalPlaythrough($"queued=AttackMove; destination={fort}; stage=reach-fort");
				}
			}

			if (ticks % 125 == 0)
				LogLegalPlaythrough($"position={tanya.Location}; activity={tanya.CurrentActivity}; " +
					$"target={legalPlaythroughTarget?.ActorID}; targetLive={IsLive(legalPlaythroughTarget)}; search={legalPlaythroughSeaSearch}; idle={tanya.IsIdle}");

			if (legalPlaythroughFortMove && !legalPlaythroughFortRecorded && tanya.IsIdle &&
				WaypointCell(16) is { } fortCell && (tanya.Location - fortCell).LengthSquared <= 4)
			{
				legalPlaythroughFortRecorded = true;
				LogLegalPlaythrough("fort arrival ownership=" + string.Join(",", world.Actors
					.Where(a => IsLive(a) && IsBuilding(a))
					.GroupBy(a => a.Owner.InternalName).OrderBy(g => g.Key)
					.Select(g => $"{g.Key}:{g.Count()}")));
				foreach (var id in new[] { "096564CC", "0965E07C" })
					if (triggers.TryGetValue(id, out var trigger))
						LogLegalPlaythrough($"fort trigger={id}; enabled={trigger.Enabled}; fired={firedTriggers.Contains(id)}; destroyed={trigger.Destroyed}; cells={trigger.Cells.Count}; attached={string.Join(",", trigger.Actors.Where(IsLive).Select(a => a.Info.Name + ":" + a.Owner.InternalName))}");
			}

			if (legalPlaythroughFortRecorded)
			{
				TickLegalBaseProduction();
				return;
			}

			// Do not repeatedly cancel an active chase. Only retry a genuinely idle actor.
			if (IsLive(legalPlaythroughTarget) && (!tanya.IsIdle || ticks - legalPlaythroughLastOrder < 75))
				return;

			foreach (var enemy in world.Actors.Where(a => IsLive(a) && a.Info.Name == "dred" &&
				player.RelationshipWith(a.Owner) == PlayerRelationship.Enemy && a.CanBeViewedByPlayer(player))
				.OrderBy(a => (a.CenterPosition - tanya.CenterPosition).LengthSquared).ThenBy(a => a.ActorID))
			{
				var target = Target.FromActor(enemy);
				foreach (var issuer in tanya.TraitsImplementing<IIssueOrder>())
					foreach (var targeter in issuer.Orders.Where(o => o.OrderID == "C4"))
					{
						var modifiers = TargetModifiers.None;
						string cursor = null;
						if (!targeter.CanTarget(tanya, target, ref modifiers, ref cursor))
							continue;
						var order = issuer.IssueOrder(tanya, targeter, target, false);
						if (order == null)
							continue;
						world.IssueOrder(order);
						legalPlaythroughTarget = enemy;
						legalPlaythroughLastOrder = ticks;
						LogLegalPlaythrough($"queued={order.OrderString}; actor={tanya.ActorID}; target={enemy.ActorID}; targetCell={enemy.Location}");
						return;
					}
			}

			// A ship can sail out of sight before the next order. Search a bounded,
			// fixed sea route using legal cell orders, never a hidden actor position.
			if (legalPlaythroughShips == 3 && !legalPlaythroughFortMove &&
				LegalSeaSearchReady(tanya.IsIdle, ticks - legalPlaythroughLastOrder) &&
				legalPlaythroughSeaSearch < LegalSeaSearchRoute.Length && !IsLive(legalPlaythroughTarget))
			{
				var destination = LegalSeaSearchRoute[legalPlaythroughSeaSearch++];
				if (world.Map.Contains(destination))
				{
					world.IssueOrder(new Order("Move", tanya, Target.FromCell(world, destination), false));
					legalPlaythroughLastOrder = ticks;
					LogLegalPlaythrough($"queued=Move; destination={destination}; stage=search-sea; attempt={legalPlaythroughSeaSearch}");
				}
				else
					LogLegalPlaythrough($"search destination rejected by actual map bounds: {destination}");
			}
		}

		void TickLegalBaseProduction()
		{
			// Reaching the fort must have fired the original ownership handoff first.
			// Never invoke the production audit, which deliberately injects that trigger.
			if (!firedTriggers.Contains("0965E07C"))
				return;

			if (!legalPlaythroughTanyaRetreated)
			{
				var tanya = world.Actors.FirstOrDefault(a => IsLive(a) && a.Owner == player && a.Info.Name == "tany");
				var yard = world.Actors.FirstOrDefault(a => IsLive(a) && a.Owner == player && a.Info.Name == "gacnst");
				if (tanya != null && yard != null)
				{
					var shelter = yard.Location + new CVec(-4, 0);
					if (world.Map.Contains(shelter))
					{
						world.IssueOrder(new Order("Move", tanya, Target.FromCell(world, shelter), false));
						legalPlaythroughTanyaRetreated = true;
						LogLegalPlaythrough($"queued=Move; actor={tanya.ActorID}; destination={shelter}; stage=protect-essential-unit");
					}
				}
			}

			if (legalPlaythroughProductionStage == 0)
			{
				legalPlaythroughBuildingQueue = player.PlayerActor.TraitsImplementing<ProductionQueue>()
					.Single(q => q.Info.Type == "Building");
				var building = LegalBaseBuildOrder[legalPlaythroughBuildIndex];
				if (!legalPlaythroughBuildingQueue.BuildableItems().Any(a => a.Name == building))
					return;
				world.IssueOrder(Order.StartProduction(legalPlaythroughBuildingQueue.Actor, building, 1));
				legalPlaythroughProductionStage = 1;
				LogLegalPlaythrough($"queued=StartProduction; item={building}; stage=normal-base-production");
			}
			else if (legalPlaythroughProductionStage == 1 && legalPlaythroughBuildingQueue.CurrentItem() is { Done: true } item &&
				item.Item == LegalBaseBuildOrder[legalPlaythroughBuildIndex])
			{
				var building = LegalBaseBuildOrder[legalPlaythroughBuildIndex];
				// Wait for the resulting actor before starting the next item. Orders are asynchronous.
				legalPlaythroughBuildingCountBefore = world.Actors.Count(a => IsLive(a) && a.Owner == player && a.Info.Name == building);
				PlaceProductionAuditBuilding(legalPlaythroughBuildingQueue, building);
				legalPlaythroughProductionStage = 4;
				LogLegalPlaythrough($"queued=PlaceBuilding; item={building}; stage=normal-base-production");
			}
			else if (legalPlaythroughProductionStage == 4)
			{
				var building = LegalBaseBuildOrder[legalPlaythroughBuildIndex];
				var count = world.Actors.Count(a => IsLive(a) && a.Owner == player && a.Info.Name == building);
				if (!LegalBuildingPlacementConfirmed(legalPlaythroughBuildingCountBefore, count))
					return;
				LogLegalPlaythrough($"confirmed=PlaceBuilding; item={building}; count={count}");
				legalPlaythroughBuildIndex++;
				legalPlaythroughProductionStage = legalPlaythroughBuildIndex == LegalBaseBuildOrder.Length ? 2 : 0;
			}
			else if (legalPlaythroughProductionStage == 2)
			{
				legalPlaythroughInfantryQueue = player.PlayerActor.TraitsImplementing<ProductionQueue>()
					.Single(q => q.Info.Type == "Infantry");
				if (!legalPlaythroughInfantryQueue.BuildableItems().Any(a => a.Name == "e1"))
					return;
				if (legalPlaythroughInfantryQueue.BuildableItems().Any(a => a.Name == "engineer"))
					world.IssueOrder(Order.StartProduction(legalPlaythroughInfantryQueue.Actor, "engineer", 1));
				world.IssueOrder(Order.StartProduction(legalPlaythroughInfantryQueue.Actor, "e1", 32));
				legalPlaythroughProductionStage = 3;
				LogLegalPlaythrough("queued=StartProduction; item=e1; count=32; stage=normal-base-production");
			}

			if (ticks % 125 == 0)
			{
				foreach (var engineer in world.Actors.Where(a => IsLive(a) && a.Owner == player &&
					a.Info.Name == "engineer" && a.IsIdle).ToArray())
					foreach (var hut in world.Actors.Where(a => IsLive(a) && a.Info.Name == "cabhut" &&
						a.CanBeViewedByPlayer(player)).OrderBy(a => (a.CenterPosition - engineer.CenterPosition).LengthSquared))
					{
						var bridge = hut.TraitOrDefault<BridgeHut>();
						if (bridge == null || bridge.BridgeDamageState != DamageState.Dead || bridge.Repairing)
							continue;
						var target = Target.FromActor(hut);
						var issuer = engineer.Trait<RepairsBridges>();
						var targeter = issuer.Orders.Single();
						var modifiers = TargetModifiers.None;
						string cursor = null;
						if (!targeter.CanTarget(engineer, target, ref modifiers, ref cursor))
							continue;
						var order = issuer.IssueOrder(engineer, targeter, target, false);
						if (order == null)
							continue;
						world.IssueOrder(order);
						LogLegalPlaythrough($"queued=RepairBridge; actor={engineer.ActorID}; hut={hut.ActorID}; cell={hut.Location}");
						break;
					}
				LogLegalPlaythrough($"production-stage={legalPlaythroughProductionStage}; infantry={world.Actors.Count(a => IsLive(a) && a.Owner == player && a.Info.Name == "e1")}; cash={player.PlayerActor.Trait<PlayerResources>().GetCashAndResources()}");
				var infantry = world.Actors.Where(a => IsLive(a) && a.Owner == player && a.Info.Name == "e1").ToArray();
				if (!legalPlaythroughAssaultStarted && infantry.Length >= 16)
				{
					legalPlaythroughAssaultStarted = true;
					LogLegalPlaythrough("assault wave assembled; Tanya joins through normal targeters");
				}
				if (legalPlaythroughAssaultStarted && WaypointCell(32) is { } enemyBase)
				{
					var enemies = world.Actors.Where(a => IsLive(a) && LegalPlaythroughHasPosition(a) &&
						player.RelationshipWith(a.Owner) == PlayerRelationship.Enemy && a.CanBeViewedByPlayer(player)).ToArray();
					LogLegalPlaythrough($"assault visibleEnemies={enemies.Length}; enemyBuildings={enemies.Count(IsBuilding)}");
					foreach (var actor in infantry.Concat(world.Actors.Where(a => IsLive(a) && a.Owner == player && a.Info.Name == "tany")).Where(a => a.IsIdle))
					{
						var issued = false;
						foreach (var enemy in enemies.OrderBy(a => (a.CenterPosition - actor.CenterPosition).LengthSquared).ThenBy(a => a.ActorID))
						{
							var target = Target.FromActor(enemy);
							foreach (var issuer in actor.TraitsImplementing<IIssueOrder>())
								foreach (var targeter in issuer.Orders.Where(o => o.OrderID == "Attack" ||
										(actor.Info.Name == "tany" && IsBuilding(enemy) && o.OrderID == "C4")).OrderBy(o => o.OrderID == "C4" ? 0 : 1))
								{
									var modifiers = TargetModifiers.None;
									string cursor = null;
									if (!targeter.CanTarget(actor, target, ref modifiers, ref cursor)) continue;
									var order = issuer.IssueOrder(actor, targeter, target, false);
									if (order == null) continue;
									world.IssueOrder(order);
									LogLegalPlaythrough($"queued={order.OrderString}; actor={actor.ActorID}/{actor.Info.Name}; target={enemy.ActorID}/{enemy.Info.Name}; stage=normal-base-assault");
									issued = true;
									break;
								}
							if (issued) break;
						}
						if (!issued)
						{
							world.IssueOrder(new Order("AttackMove", actor, Target.FromCell(world, enemyBase), false));
							LogLegalPlaythrough($"queued=AttackMove; actor={actor.ActorID}; destination={enemyBase}; stage=normal-base-assault");
						}
					}
				}
			}
		}

		void LogLegalPlaythrough(string message)
		{
			if (legalPlaythroughLogCount++ < 600)
				Log.Write("debug", $"Campaign legal input: tick={ticks}; {message}");
		}
	}
}
