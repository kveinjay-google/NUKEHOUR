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
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Network;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	public sealed partial class RetailCampaignRuntime
	{
		readonly bool productionAuditRequested =
			bool.TryParse(Environment.GetEnvironmentVariable("OPENRA_RA2_CAMPAIGN_PRODUCTION_AUDIT"), out var requested) && requested;
		int productionAuditStage;
		ProductionQueue productionAuditBuildingQueue;
		ProductionQueue productionAuditInfantryQueue;
		ProductionQueue productionAuditSupportQueue;
		int productionAuditInfantryCount;

		static bool ProductionAuditAllowed(string mission, bool requested, bool replay, Session session)
			=> requested && mission == "allied-01" && !replay &&
				MultiplayerCheatPolicy.AllowsCheats(session) && session.NonBotClients.Count() == 1;

		void TickProductionAudit()
		{
			if (!productionAuditRequested || !ProductionAuditAllowed(info.Mission, productionAuditRequested, world.IsReplay, world.LobbyInfo))
				return;

			if (ticks == 5)
			{
				var transfer = triggers["0965E07C"];
				Log.Write("debug", "Campaign production audit before transfer: " + string.Join(",",
					transfer.Actors.Select(a => $"{a.Info.Name}:{a.Owner.InternalName}")));
				FireTrigger(transfer);
			}

			if (ticks > 10)
			{
				ContinueProductionAudit();
				return;
			}
			if (ticks != 10)
				return;

			var attached = triggers["0965E07C"].Actors.Where(IsLive).ToArray();
			Log.Write("debug", $"Campaign production audit starting cash: {player.PlayerActor.Trait<PlayerResources>().GetCashAndResources()}.");
			Log.Write("debug", "Campaign production audit after transfer: " + string.Join(",",
				attached.Select(a => $"{a.Info.Name}:{a.Owner.InternalName}")));
			if (attached.Any(a => a.Owner != player))
				throw new InvalidDataException("Campaign production audit: base transfer left an attached actor behind.");

			LogProductionAuditQueues();
			productionAuditBuildingQueue = player.PlayerActor.TraitsImplementing<ProductionQueue>().Single(q => q.Info.Type == "Building");
			if (!productionAuditBuildingQueue.BuildableItems().Any(a => a.Name == "gapile"))
				throw new InvalidDataException("Campaign production audit: barracks unavailable after base transfer.");
			world.IssueOrder(Order.StartProduction(productionAuditBuildingQueue.Actor, "gapile", 1));
			productionAuditStage = 1;
		}

		void LogProductionAuditQueues()
		{
			foreach (var queue in world.Actors.Where(a => a.Owner == player).SelectMany(a => a.TraitsImplementing<ProductionQueue>()))
				Log.Write("debug", $"Campaign production audit queue: {queue.Actor.Info.Name}/{queue.Info.Type}; " +
					$"enabled={queue.Enabled}; faction={queue.Faction}; " +
					$"buildable={string.Join(",", queue.BuildableItems().Select(a => a.Name))}; " +
					$"visible={string.Join(",", queue.AllItems().Select(a => a.Name))}.");
		}

		void ContinueProductionAudit()
		{
			if (ticks % 125 == 0 && productionAuditStage == 3)
				Log.Write("debug", $"Campaign production audit progress: tick={ticks}; " +
					$"infantry={productionAuditInfantryQueue.CurrentItem()?.Item}/{productionAuditInfantryQueue.CurrentItem()?.Done}; " +
					$"support={productionAuditSupportQueue.CurrentItem()?.Item}/{productionAuditSupportQueue.CurrentItem()?.Done}; " +
					$"infantryCount={world.Actors.Count(a => a.Owner == player && a.Info.Name == "e1")}; " +
					$"cash={player.PlayerActor.Trait<PlayerResources>().GetCashAndResources()}.");
			if (productionAuditStage == 1 && productionAuditBuildingQueue.CurrentItem()?.Done == true)
			{
				PlaceProductionAuditBuilding(productionAuditBuildingQueue, "gapile");
				productionAuditStage = 2;
			}
			else if (productionAuditStage == 2)
			{
				productionAuditInfantryQueue = player.PlayerActor.TraitsImplementing<ProductionQueue>().Single(q => q.Info.Type == "Infantry");
				productionAuditSupportQueue = player.PlayerActor.TraitsImplementing<ProductionQueue>().Single(q => q.Info.Type == "Support");
				if (!productionAuditInfantryQueue.BuildableItems().Any(a => a.Name == "e1"))
					return;
				LogProductionAuditQueues();
				if (!productionAuditSupportQueue.BuildableItems().Any(a => a.Name == "gapill"))
					throw new InvalidDataException("Campaign production audit: pillbox unavailable after building barracks.");
				productionAuditInfantryCount = world.Actors.Count(a => a.Owner == player && a.Info.Name == "e1");
				world.IssueOrder(Order.StartProduction(productionAuditInfantryQueue.Actor, "e1", 1));
				world.IssueOrder(Order.StartProduction(productionAuditSupportQueue.Actor, "gapill", 1));
				productionAuditStage = 3;
			}
			else if (productionAuditStage == 3 && productionAuditSupportQueue.CurrentItem() is { } supportItem &&
				supportItem.RemainingCost < supportItem.TotalCost &&
				productionAuditInfantryQueue.CurrentItem() == null &&
				world.Actors.Count(a => a.Owner == player && a.Info.Name == "e1") > productionAuditInfantryCount)
			{
				Log.Write("debug", $"Campaign production audit passed: {info.Mission}; tick={ticks}; " +
					"base ownership transferred; barracks normally queued and placed; infantry produced; pillbox queued and spending credits; no tech cheats; " +
					$"cash={player.PlayerActor.Trait<PlayerResources>().GetCashAndResources()}; " +
					$"actors={string.Join(",", world.Actors.Where(a => a.Owner == player && (a.Info.Name == "gapile" || a.Info.Name == "e1")).Select(a => $"{a.Info.Name}#{a.ActorID}"))}.");
				productionAuditStage = 4;
			}
		}

		void PlaceProductionAuditBuilding(ProductionQueue queue, string name)
		{
			if (!TryPlaceCampaignProbeBuilding(queue, name, out var cell))
				throw new InvalidDataException($"Campaign production audit: no valid placement for {name}.");

			Log.Write("debug", $"Campaign production audit placing {name} at {cell}; tick={ticks}.");
		}

		bool TryPlaceCampaignProbeBuilding(ProductionQueue queue, string name, out CPos placedCell, HashSet<CPos> excludedCells = null)
		{
			var actorInfo = world.Map.Rules.Actors[name];
			var buildingInfo = actorInfo.TraitInfo<BuildingInfo>();
			var yard = world.Actors.FirstOrDefault(a => IsLive(a) && a.Owner == player && a.Info.Name == "gacnst");
			placedCell = default;
			if (yard == null)
				return false;

			foreach (var cell in world.Map.FindTilesInCircle(yard.Location, 12))
			{
				if (excludedCells?.Contains(cell) == true || !world.CanPlaceBuilding(cell, actorInfo, buildingInfo, null) ||
					!buildingInfo.IsCloseEnoughToBase(world, player, actorInfo, cell))
					continue;
				world.IssueOrder(new Order("PlaceBuilding", player.PlayerActor, Target.FromCell(world, cell), false)
				{
					TargetString = name,
					ExtraData = queue.Actor.ActorID
				});
				placedCell = cell;
				return true;
			}

			return false;
		}
	}
}
