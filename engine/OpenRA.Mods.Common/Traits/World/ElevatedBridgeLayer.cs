#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using System.Collections.Generic;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Pathfinder;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[TraitLocation(SystemActors.World)]
	public class ElevatedBridgeLayerInfo : TraitInfo, ILobbyCustomRulesIgnore, ICustomMovementLayerInfo
	{
		[Desc("Terrain type used by cells outside any elevated bridge footprint.")]
		public readonly string ImpassableTerrainType = "Impassable";

		public override object Create(ActorInitializer init) { return new ElevatedBridgeLayer(init.Self, this); }
	}

	public class ElevatedBridgeLayer : ICustomMovementLayer, IWorldLoaded
	{
		readonly World world;
		readonly Map map;
		readonly CellLayer<WPos> cellCenters;
		readonly CellLayer<byte> terrainIndices;
		readonly HashSet<CPos> ends = new();
		readonly HashSet<CPos> geometryCells = new();
		readonly HashSet<CPos> pendingEnabledCells = new();
		readonly byte impassableTerrainIndex;
		byte bridgeTerrainIndex;
		bool enabled;
		bool geometryInitialized;

		public ElevatedBridgeLayer(Actor self, ElevatedBridgeLayerInfo info)
		{
			world = self.World;
			map = self.World.Map;
			cellCenters = new CellLayer<WPos>(map);
			terrainIndices = new CellLayer<byte>(map);
			impassableTerrainIndex = map.Rules.TerrainInfo.GetTerrainIndex(info.ImpassableTerrainType);
			bridgeTerrainIndex = map.Rules.TerrainInfo.GetTerrainIndex("Road");
			terrainIndices.Clear(impassableTerrainIndex);
		}

		public void WorldLoaded(World world, WorldRenderer wr)
		{
			var cellHeight = world.Map.CellHeightStep.Length;
			foreach (var tti in world.WorldActor.Info.TraitInfos<ElevatedBridgePlaceholderInfo>())
			{
				enabled = true;
				bridgeTerrainIndex = map.Rules.TerrainInfo.GetTerrainIndex(tti.TerrainType);

				foreach (var c in tti.BridgeCells())
				{
					var uv = c.ToMPos(map);

					// Passability is granted by living ElevatedBridgeSegment actors.
					// Only bake cell centers (height) and on/off-ramp ends here.
					var pos = map.CenterOfCell(c);
					cellCenters[uv] = pos - new WVec(0, 0, pos.Z - cellHeight * tti.Height);
					geometryCells.Add(new CPos(c.X, c.Y));
				}

				var end = tti.EndCells();
				foreach (var c in end)
				{
					// Need to explicitly set both default and elevated layers, otherwise the .Contains check will fail
					ends.Add(new CPos(c.X, c.Y, 0));
					ends.Add(new CPos(c.X, c.Y, CustomMovementLayerType.ElevatedBridge));

					// Ramp ends stay passable so units can enter/exit the elevated layer.
					// Mid-span cells remain impassable until an ElevatedBridgeSegment enables them.
					if (terrainIndices.Contains(c))
						terrainIndices[c] = bridgeTerrainIndex;
				}
			}

			// Map actors may be added before this WorldLoaded callback. Apply their
			// surviving enable requests only after the complete geometry is available.
			geometryInitialized = true;
			EnableBridgeCells(pendingEnabledCells);
			pendingEnabledCells.Clear();
		}

		public void EnableBridgeCells(IEnumerable<CPos> cells)
		{
			foreach (var c in cells)
			{
				if (!terrainIndices.Contains(c))
					continue;

				var groundCell = new CPos(c.X, c.Y);
				if (!geometryInitialized)
				{
					pendingEnabledCells.Add(groundCell);
					continue;
				}

				// A segment footprint outside all placeholders has no deck position.
				// Enabling it would make units move toward the default WPos.Zero.
				if (!geometryCells.Contains(groundCell))
					continue;

				terrainIndices[c] = bridgeTerrainIndex;
				RefreshLocomotors(new CPos(c.X, c.Y, CustomMovementLayerType.ElevatedBridge));
			}
		}

		public void DisableBridgeCells(IEnumerable<CPos> cells)
		{
			foreach (var c in cells)
			{
				if (!terrainIndices.Contains(c))
					continue;

				pendingEnabledCells.Remove(new CPos(c.X, c.Y));
				terrainIndices[c] = impassableTerrainIndex;
				RefreshLocomotors(new CPos(c.X, c.Y, CustomMovementLayerType.ElevatedBridge));
			}
		}

		public bool TryGetDeckCenter(CPos cell, out WPos center)
		{
			cell = new CPos(cell.X, cell.Y);
			if (geometryCells.Contains(cell) && terrainIndices[cell] != impassableTerrainIndex)
			{
				center = cellCenters[cell];
				return true;
			}

			center = default;
			return false;
		}

		// Hit-test the visible deck, not its ground projection. No per-mouse-move
		// collections are allocated and destroyed spans are never selectable.
		public bool TryPickDeck(int2 pixel, Func<WPos, int2> project, out CPos cell)
		{
			cell = default;
			var found = false;
			var highest = int.MinValue;
			foreach (var c in geometryCells)
			{
				if (terrainIndices[c] == impassableTerrainIndex)
					continue;

				var center = cellCenters[c];
				var p = project(center);
				var x = project(center + map.Grid.Ramps[0].Corners[0]);
				var y = project(center + map.Grid.Ramps[0].Corners[1]);
				var halfWidth = Math.Max(Math.Abs(x.X - p.X), Math.Abs(y.X - p.X));
				var halfHeight = Math.Max(Math.Abs(x.Y - p.Y), Math.Abs(y.Y - p.Y));
				if (halfWidth == 0 || halfHeight == 0 || center.Z < highest ||
					(long)Math.Abs(pixel.X - p.X) * halfHeight + (long)Math.Abs(pixel.Y - p.Y) * halfWidth > (long)halfWidth * halfHeight)
					continue;

				cell = new CPos(c.X, c.Y, CustomMovementLayerType.ElevatedBridge);
				highest = center.Z;
				found = true;
			}

			return found;
		}

		void RefreshLocomotors(CPos layeredCell)
		{
			foreach (var locomotor in world.WorldActor.TraitsImplementing<Locomotor>())
				locomotor.RefreshCellCost(layeredCell);
		}

		bool ICustomMovementLayer.EnabledForLocomotor(LocomotorInfo li) { return enabled; }
		byte ICustomMovementLayer.Index => CustomMovementLayerType.ElevatedBridge;
		bool ICustomMovementLayer.InteractsWithDefaultLayer => true;
		bool ICustomMovementLayer.ReturnToGroundLayerOnIdle => false;

		WPos ICustomMovementLayer.CenterOfCell(CPos cell)
		{
			return cellCenters[cell];
		}

		short ICustomMovementLayer.EntryMovementCost(LocomotorInfo li, CPos cell)
		{
			return CanTransitionAt(cell) ? (short)0 : PathGraph.MovementCostForUnreachableCell;
		}

		short ICustomMovementLayer.ExitMovementCost(LocomotorInfo li, CPos cell)
		{
			return CanTransitionAt(cell) ? (short)0 : PathGraph.MovementCostForUnreachableCell;
		}

		bool CanTransitionAt(CPos cell)
		{
			// A damaged span can end over water or under a cliff. Layer changes
			// must meet the bridge deck; an endpoint alone is not a physical ramp.
			return ends.Contains(cell) && Math.Abs(cellCenters[cell].Z - map.CenterOfCell(cell).Z)
				<= map.CellHeightStep.Length / 2;
		}

		byte ICustomMovementLayer.GetTerrainIndex(CPos cell)
		{
			return terrainIndices[cell];
		}
	}
}
