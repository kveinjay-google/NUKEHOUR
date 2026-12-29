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
	/// <summary>
	/// A sparse pathfinding graph that supports a search over provided cells.
	/// This is a classic graph that supports an arbitrary graph of nodes and edges,
	/// and does not require a dense grid of cells.
	/// Costs and any desired connections to a <see cref="Traits.ICustomMovementLayer"/>
	/// must be provided as input.
	/// </summary>
	sealed class SparsePathGraph : IPathGraph
	{
		Func<CPos, List<GraphConnection>> edges;

		// A bidirectional search can hold two independent sparse graphs at once.
		const int MaxCachedTables = 2;
		const int MaxCachedCapacity = 4096;
		[ThreadStatic] static Stack<Dictionary<CPos, CellInfo>> cachedTables;
		Dictionary<CPos, CellInfo> info;

		Dictionary<CPos, CellInfo> Table => info ?? throw new ObjectDisposedException(nameof(SparsePathGraph));

		public SparsePathGraph(Func<CPos, List<GraphConnection>> edges, int estimatedSearchSize = 0)
		{
			this.edges = edges;
			if (estimatedSearchSize < 0)
				throw new ArgumentOutOfRangeException(nameof(estimatedSearchSize));

			// This is a capacity hint only. A large search may still grow the table as needed.
			var capacity = Math.Min(estimatedSearchSize, MaxCachedCapacity);
			if (cachedTables != null && cachedTables.Count != 0)
			{
				info = cachedTables.Pop();
				info.EnsureCapacity(capacity);
			}
			else
				info = new Dictionary<CPos, CellInfo>(capacity);
		}

		public List<GraphConnection> GetConnections(CPos position, Func<CPos, bool> targetPredicate)
		{
			if (info == null)
				throw new ObjectDisposedException(nameof(SparsePathGraph));

			return edges(position) ?? new List<GraphConnection>();
		}

		public CellInfo this[CPos pos]
		{
			get
			{
				if (Table.TryGetValue(pos, out var cellInfo))
					return cellInfo;
				return default;
			}
			set => Table[pos] = value;
		}

		public void Dispose()
		{
			var table = info;
			if (table == null)
				return;

			info = null;
			edges = null;
			if (table.EnsureCapacity(0) > MaxCachedCapacity)
				return;

			cachedTables ??= new Stack<Dictionary<CPos, CellInfo>>(MaxCachedTables);
			if (cachedTables.Count < MaxCachedTables)
			{
				table.Clear();
				cachedTables.Push(table);
			}
		}
	}
}
