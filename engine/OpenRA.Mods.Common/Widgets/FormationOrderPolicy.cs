// Copyright (c) The OpenRA Developers and Contributors
// This file is part of OpenRA, which is free software. It is made
// available to you under the terms of the GNU General Public License
// as published by the Free Software Foundation, either version 3 of
// the License, or (at your option) any later version.

using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenRA.Mods.Common.Widgets
{
	public enum ScatterFormUpState
	{
		Scatter,
		FormUp,
	}

	public static class ScatterFormUpTogglePolicy
	{
		public static ScatterFormUpState Next(ScatterFormUpState current, bool commandIssued)
		{
			if (!commandIssued)
				return current;

			return current == ScatterFormUpState.Scatter ? ScatterFormUpState.FormUp : ScatterFormUpState.Scatter;
		}
	}

	public readonly struct FormationAssignment<T>
	{
		public readonly T Unit;
		public readonly CPos Cell;

		public FormationAssignment(T unit, CPos cell)
		{
			Unit = unit;
			Cell = cell;
		}
	}

	public static class FormationOrderPolicy
	{
		public static IReadOnlyList<CVec> CreateOffsets(int count)
		{
			if (count <= 0)
				return Array.Empty<CVec>();

			var columns = (int)Math.Ceiling(Math.Sqrt(count));
			var rows = (int)Math.Ceiling((double)count / columns);
			var xCenter = columns / 2;
			var yCenter = rows / 2;

			return Enumerable.Range(0, columns)
				.SelectMany(x => Enumerable.Range(0, rows).Select(y => new CVec(x - xCenter, y - yCenter)))
				.OrderBy(offset => offset.LengthSquared)
				.ThenBy(offset => offset.Y)
				.ThenBy(offset => offset.X)
				.Take(count)
				.ToArray();
		}

		// For both assignment methods canUseCell must be a query on the current
		// world, independent of the order or number of cells inspected.
		public static IReadOnlyList<FormationAssignment<T>> Assign<T>(
			IEnumerable<T> units,
			Func<T, uint> stableId,
			Func<T, CPos> currentCell,
			CPos center,
			Func<T, CPos, bool> canUseCell,
			int searchRadius = 4)
		{
			if (units == null)
				throw new ArgumentNullException(nameof(units));
			if (stableId == null)
				throw new ArgumentNullException(nameof(stableId));
			if (currentCell == null)
				throw new ArgumentNullException(nameof(currentCell));
			if (canUseCell == null)
				throw new ArgumentNullException(nameof(canUseCell));

			var orderedUnits = units.OrderBy(stableId).ToArray();
			if (orderedUnits.Length == 0)
				return Array.Empty<FormationAssignment<T>>();

			searchRadius = Math.Max(0, searchRadius);
			// Retain the closest ideal for each square. Visiting ideals in increasing
			// index order makes the first one win equal-displacement ties.
			var ideals = CreateOffsets(orderedUnits.Length);
			var closest = new Dictionary<CPos, CandidateCell>();
			for (var i = 0; i < ideals.Count; i++)
			{
				var ideal = center + ideals[i];
				foreach (var delta in SearchOffsets(searchRadius))
				{
					var cell = ideal + delta;
					if (!closest.TryGetValue(cell, out var previous) || delta.LengthSquared < previous.DisplacementSquared)
						closest[cell] = new CandidateCell(cell, i, delta.LengthSquared);
				}
			}

			var candidates = closest.Values.ToList();
			var assignments = new List<FormationAssignment<T>>(orderedUnits.Length);
			foreach (var unit in orderedUnits)
			{
				// Only evaluate passability when this cell can beat the best legal
				// choice so far. The complete tie-break is independent of enumeration order.
				var source = currentCell(unit);
				var bestIndex = -1;
				var bestDistance = int.MaxValue;
				for (var i = 0; i < candidates.Count; i++)
				{
					var candidate = candidates[i];
					var distance = (candidate.Cell - source).LengthSquared;
					if (distance > bestDistance || (bestIndex >= 0 && distance == bestDistance && !candidate.Precedes(candidates[bestIndex])))
						continue;

					if (!canUseCell(unit, candidate.Cell))
						continue;

					bestIndex = i;
					bestDistance = distance;
					if (distance == 0)
						break;
				}

				if (bestIndex < 0)
					continue;

				assignments.Add(new FormationAssignment<T>(unit, candidates[bestIndex].Cell));
				candidates.RemoveAt(bestIndex);
			}

			return assignments;
		}

		public static IReadOnlyList<FormationAssignment<T>> AssignMove<T>(
			IEnumerable<T> units, Func<T, uint> stableId, Func<T, CPos> currentCell,
			CPos destination, Func<T, CPos, bool> canUseCell)
		{
			var group = units.OrderBy(stableId).ToArray();
			if (group.Length < 2)
				return Array.Empty<FormationAssignment<T>>();

			var center = new CPos((int)group.Average(u => currentCell(u).X),
				(int)group.Average(u => currentCell(u).Y), destination.Layer);
			var forward = destination - center;
			if (forward == CVec.Zero)
				return Array.Empty<FormationAssignment<T>>();

			int Depth(CVec offset) => offset.X * forward.X + offset.Y * forward.Y;
			int Lateral(CVec offset) => offset.X * forward.Y - offset.Y * forward.X;

			var radius = Math.Min(24, Math.Max(4, group.Length));
			var cells = SearchOffsets(radius)
				.Where(offset => Depth(offset) >= 0)
				.OrderBy(offset => offset.LengthSquared)
				.ThenByDescending(Depth)
				.ThenBy(offset => offset.Y)
				.ThenBy(offset => offset.X)
				.Select(offset => destination + offset)
				.Where(cell => group.Any(unit => canUseCell(unit, cell)))
				.Take(group.Length)
				// Select the same candidate set first. Stable depth ordering retains the
				// original distance/Y/X order when both depth and lateral distance tie.
				.OrderByDescending(cell => Depth(cell - destination))
				.ToList();

			var assignments = new List<FormationAssignment<T>>(group.Length);
			foreach (var unit in group.OrderByDescending(u => Depth(currentCell(u) - center)))
			{
				var source = currentCell(unit);
				var bestIndex = -1;
				var bestDepth = 0;
				var bestLateral = int.MaxValue;
				for (var i = 0; i < cells.Count; i++)
				{
					var cell = cells[i];
					var depth = Depth(cell - destination);
					if (bestIndex >= 0 && depth < bestDepth)
						break;

					// The reachability query is expensive. Only a strictly smaller
					// lateral distance can improve an existing match at this depth.
					var lateral = Math.Abs(Lateral(cell - source));
					if (lateral >= bestLateral || !canUseCell(unit, cell))
						continue;

					bestIndex = i;
					bestDepth = depth;
					bestLateral = lateral;
					if (lateral == 0)
						break;
				}

				if (bestIndex < 0)
					continue;

				assignments.Add(new FormationAssignment<T>(unit, cells[bestIndex]));
				cells.RemoveAt(bestIndex);
			}

			return assignments;
		}

		static IEnumerable<CVec> SearchOffsets(int radius)
		{
			for (var y = -radius; y <= radius; y++)
			{
				for (var x = -radius; x <= radius; x++)
					yield return new CVec(x, y);
			}
		}

		readonly struct CandidateCell
		{
			public readonly CPos Cell;
			public readonly int IdealIndex;
			public readonly int DisplacementSquared;

			public CandidateCell(CPos cell, int idealIndex, int displacementSquared)
			{
				Cell = cell;
				IdealIndex = idealIndex;
				DisplacementSquared = displacementSquared;
			}

			public bool Precedes(CandidateCell other)
			{
				if (DisplacementSquared != other.DisplacementSquared)
					return DisplacementSquared < other.DisplacementSquared;

				if (IdealIndex != other.IdealIndex)
					return IdealIndex < other.IdealIndex;

				return Cell.Y != other.Cell.Y ? Cell.Y < other.Cell.Y : Cell.X < other.Cell.X;
			}
		}
	}
}
