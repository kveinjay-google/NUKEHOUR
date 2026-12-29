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
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	interface IBridgeSegment
	{
		void Repair(Actor repairer);
		void Demolish(Actor saboteur, BitSet<DamageType> damageTypes);

		string Type { get; }
		DamageState DamageState { get; }
		CVec[] NeighbourOffsets { get; }
		bool Valid { get; }
		CPos Location { get; }
	}

	[TraitLocation(SystemActors.World)]
	sealed class BridgeLayerInfo : TraitInfo
	{
		public override object Create(ActorInitializer init) { return new BridgeLayer(init.World); }
	}

	sealed class BridgeLayer
	{
		readonly CellLayer<Actor> bridges;
		public event Action<CPos> CellChanged;

		public BridgeLayer(World world)
		{
			bridges = new CellLayer<Actor>(world.Map);
		}

		// Neighbour searches may step beyond the map at bridge endpoints.
		public Actor this[CPos cell] => bridges.TryGetValue(cell, out var bridge) ? bridge : null;

		public void Add(Actor b)
		{
			var buildingInfo = b.Info.TraitInfo<BuildingInfo>();
			Add(b, buildingInfo.PathableTiles(b.Location));
		}

		public void Add(Actor b, IEnumerable<CPos> cells)
		{
			foreach (var c in cells)
				if (bridges[c] != b)
				{
					bridges[c] = b;
					CellChanged?.Invoke(c);
				}
		}

		public void Remove(Actor b)
		{
			var buildingInfo = b.Info.TraitInfoOrDefault<BuildingInfo>();
			if (buildingInfo != null)
				Remove(b, buildingInfo.PathableTiles(b.Location));
		}

		public void Remove(Actor b, IEnumerable<CPos> cells)
		{
			foreach (var c in cells)
				if (bridges[c] == b)
				{
					bridges[c] = null;
					CellChanged?.Invoke(c);
				}
		}
	}
}
