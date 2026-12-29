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
using System.Globalization;
using System.IO;
using System.Linq;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Missions;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	public sealed partial class RetailCampaignRuntime
	{
		sealed record BaseNode(string Type, CPos Cell, int Cost, int BuildTicks);
		sealed class BaseConstruction
		{
			public readonly Queue<BaseNode> Nodes = new();
			public int ReadyAt = -1;
		}

		readonly Dictionary<Player, BaseConstruction> baseConstruction = new();

		void StartBaseConstruction(Player owner)
		{
			if (owner == null || owner == player || baseConstruction.ContainsKey(owner))
				return;
			var house = missionIni.GetSection(owner.InternalName, true);
			var count = ParseInt(house.GetValue("NodeCount", "0"));
			if (count < 0 || count > 1024)
				throw new InvalidDataException("Campaign base plan exceeds the supported node limit.");
			if (count == 0)
				return;
			var size = missionIni.GetSection("Map", true).GetValue("Size", "").Split(',').Select(ParseInt).ToArray();
			if (size.Length != 4)
				throw new InvalidDataException("Campaign base plan requires a map size.");
			var speedText = missionIni.GetSection("General", true).GetValue("BuildSpeed",
				retailRulesIni?.GetSection("General", true).GetValue("BuildSpeed", ".7") ?? ".7");
			if (!double.TryParse(speedText, NumberStyles.Float, CultureInfo.InvariantCulture, out var speed) ||
				!double.IsFinite(speed) || speed < 0 || speed > 100)
				throw new InvalidDataException("Invalid campaign construction speed.");
			var plan = new BaseConstruction();
			for (var index = 0; index < count; index++)
			{
				var fields = house.GetValue(index.ToString("D3", CultureInfo.InvariantCulture), "").Split(',');
				if (fields.Length < 3)
					throw new InvalidDataException($"Campaign base plan is missing node {index} for {owner.InternalName}.");
				var type = Ra2ActorTypeCatalog.Normalize(fields[0]);
				if (!world.Map.Rules.Actors.TryGetValue(type, out var actorInfo) || !actorInfo.HasTraitInfo<BuildingInfo>())
				{
					// Retail maps retain obsolete base nodes (e.g. GARADR) with no
					// corresponding type definition in rules.ini. They cannot be built.
					if (!missionIni.GetSection(fields[0], true).Any() && !(retailRulesIni?.GetSection(fields[0], true).Any() ?? false))
					{
						Log.Write("debug", $"Campaign base plan skipped undefined retail node: {owner.InternalName}/{fields[0]}.");
						continue;
					}
					throw new InvalidDataException($"Campaign base plan has unknown building {fields[0]}.");
				}
				var cell = Ra2MissionMapCoordinates.ToMapPosition(ParseInt(fields[1]), ParseInt(fields[2]),
					new int2(size[2], size[3])).ToCPos(world.Map);
				if (!world.Map.AllCells.Contains(cell))
				{
					// Some retail plans contain unused 0,0 nodes. They must not
					// block all later buildings in the queue forever.
					Log.Write("debug", $"Campaign base plan skipped out-of-map node: {owner.InternalName}/{fields[0]}@{cell}.");
					continue;
				}
				var building = actorInfo.TraitInfo<BuildingInfo>();
				var footprint = building.Tiles(cell).ToArray();
				bool InvalidStaticTerrain(CPos c) => world.Map.Ramp[c] != 0 ||
					(world.Map.CustomTerrain[c] == byte.MaxValue && !building.TerrainTypes.Contains(world.Map.GetTerrainInfo(c).Type));
				if (!building.AllowInvalidPlacement && footprint.All(world.Map.AllCells.Contains) &&
					footprint.Any(InvalidStaticTerrain))
				{
					// Static terrain nodes cannot become buildable by waiting for units
					// or expanding the playable area. Preserve later valid nodes.
					Log.Write("debug", $"Campaign base plan skipped terrain node: {owner.InternalName}/{fields[0]}@{cell}; " +
						string.Join(",", footprint.Where(InvalidStaticTerrain)));
					continue;
				}
				var defaultCost = retailRulesIni?.GetSection(fields[0], true).GetValue("Cost", "0") ?? "0";
				var cost = Math.Clamp(ParseInt(missionIni.GetSection(fields[0], true).GetValue("Cost", defaultCost)), 0, 1000000);
				var duration = (int)Math.Clamp(Math.Ceiling(cost * speed * 60 * RuntimeTicksPerSecond / 1000), 1, int.MaxValue / 2);
				plan.Nodes.Enqueue(new BaseNode(type, cell, cost, duration));
			}
			baseConstruction.Add(owner, plan);
		}

		void TickBaseConstruction()
		{
			foreach (var entry in baseConstruction)
			{
				var owner = entry.Key;
				var plan = entry.Value;
				if (!plan.Nodes.TryPeek(out var node))
					continue;
				if (world.Actors.Any(a => IsLive(a) && a.Owner == owner && a.Info.Name == node.Type && a.Location == node.Cell))
				{
					plan.Nodes.Dequeue();
					plan.ReadyAt = -1;
					continue;
				}
				var actorInfo = world.Map.Rules.Actors[node.Type];
				if (!world.CanPlaceBuilding(node.Cell, actorInfo, actorInfo.TraitInfo<BuildingInfo>(), null))
				{
					var footprint = actorInfo.TraitInfo<BuildingInfo>().Tiles(node.Cell).ToHashSet();
					foreach (var blocker in footprint.SelectMany(c => world.ActorMap.GetActorsAt(c)).Distinct().ToArray())
					{
						var mobile = blocker.TraitOrDefault<Mobile>();
						if (mobile == null || !blocker.IsIdle || !owner.IsAlliedWith(blocker.Owner))
							continue;
						foreach (var destination in world.Map.FindTilesInCircle(blocker.Location, 8))
							if (!footprint.Contains(destination) && mobile.CanEnterCell(destination) && mobile.CanStayInCell(destination))
							{
								blocker.QueueActivity(mobile.MoveTo(destination));
								break;
							}
					}
					if (SovietFlowAudit && ticks % 25 == 0)
						Log.Write("debug", $"Campaign construction blocked: {owner.InternalName}/{node.Type}@{node.Cell}; " +
							string.Join(",", actorInfo.TraitInfo<BuildingInfo>().Tiles(node.Cell).SelectMany(c => world.ActorMap.GetActorsAt(c)).Distinct().Select(a => $"{a.Info.Name}/{a.Owner.InternalName}/{a.CurrentActivity?.GetType().Name}")));
					continue;
				}
				if (plan.ReadyAt < 0)
				{
					var resources = owner.PlayerActor.TraitOrDefault<PlayerResources>();
					if (resources == null || !resources.TakeCash(node.Cost))
						continue;
					plan.ReadyAt = ticks + node.BuildTicks;
				}
				if (ticks < plan.ReadyAt)
					continue;
				world.CreateActor(true, node.Type, new TypeDictionary { new OwnerInit(owner), new LocationInit(node.Cell) });
				plan.Nodes.Dequeue();
				plan.ReadyAt = -1;
				Log.Write("debug", $"Campaign base constructed: {info.Mission}; {owner.InternalName}; {node.Type}@{node.Cell}.");
			}
		}
	}
}
