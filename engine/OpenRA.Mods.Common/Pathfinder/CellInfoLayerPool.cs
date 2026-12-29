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

namespace OpenRA.Mods.Common.Pathfinder
{
	sealed class CellInfoLayerPool
	{
		const int MaxPoolSize = 4;
		readonly Stack<Layer> pool = new(MaxPoolSize);
		readonly Map map;

		public CellInfoLayerPool(Map map)
		{
			this.map = map;
		}

		public PooledCellInfoLayer Get()
		{
			return new PooledCellInfoLayer(this);
		}

		Layer GetLayer()
		{
			Layer layer = null;
			lock (pool)
				if (pool.Count > 0)
					layer = pool.Pop();

			if (layer == null)
				layer = new Layer(map);
			else
				layer.Clear();

			return layer;
		}

		void ReturnLayer(Layer layer)
		{
			lock (pool)
				if (pool.Count < MaxPoolSize)
					pool.Push(layer);
		}

		// The touched cells belong to the rented layer, never to the world or the search.
		// Short paths can reset a handful of cells instead of clearing the entire map.
		public sealed class Layer
		{
			const int MaxTrackedCells = 4096;
			readonly CellLayer<CellInfo> cells;
			readonly CPos[] touched;
			int count;

			public Layer(Map map)
			{
				cells = new CellLayer<CellInfo>(map);
				touched = new CPos[Math.Min(MaxTrackedCells, cells.Size.Width * cells.Size.Height / 8)];
			}

			public CellInfo this[CPos pos]
			{
				get => cells[pos];
				set
				{
					// Open nodes can be improved and then closed. Record the first write only.
					if (count >= 0 && cells[pos].Status == CellStatus.Unvisited && value.Status != CellStatus.Unvisited)
					{
						if (count < touched.Length)
							touched[count++] = pos;
						else
							count = -1;
					}

					cells[pos] = value;
				}
			}

			public void Clear()
			{
				// Large searches fall back to the original bulk clear, including untracked cells.
				if (count < 0)
					cells.Clear();
				else
					for (var i = 0; i < count; i++)
						cells[touched[i]] = default;

				count = 0;
			}
		}

		public sealed class PooledCellInfoLayer : IDisposable
		{
			CellInfoLayerPool layerPool;
			List<Layer> layers = new();

			public PooledCellInfoLayer(CellInfoLayerPool layerPool)
			{
				this.layerPool = layerPool;
			}

			public Layer GetLayer()
			{
				var layer = layerPool.GetLayer();
				layers.Add(layer);
				return layer;
			}

			public void Dispose()
			{
				if (layerPool != null)
					foreach (var layer in layers)
						layerPool.ReturnLayer(layer);

				layers = null;
				layerPool = null;
			}
		}
	}
}
