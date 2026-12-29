using System;
using System.Collections.Generic;

namespace OpenRA.Mods.RA2.Content
{
	// Each vein source owns its heap, while all sources share cell reservations.
	internal sealed class LegacyVeinFrontier
	{
		readonly struct CandidateComparer : IComparer<(CPos Cell, int Priority)>
		{
			public int Compare((CPos Cell, int Priority) left, (CPos Cell, int Priority) right)
				=> left.Priority.CompareTo(right.Priority);
		}

		readonly OpenRA.Primitives.PriorityQueue<(CPos Cell, int Priority), CandidateComparer> candidates = new(default);
		readonly HashSet<CPos> reservedCells;
		readonly int capacity;
		readonly int growthInterval;
		int recordsUsed;
		int ticksUntilUpdate;

		public LegacyVeinFrontier(int capacity, HashSet<CPos> reservedCells, int growthInterval = 300)
		{
			this.capacity = Math.Clamp(capacity, 0, 512 * 512);
			this.reservedCells = reservedCells;
			this.growthInterval = Math.Max(1, growthInterval);
			ticksUntilUpdate = this.growthInterval;
		}

		public void EnqueueNeighbors(CPos origin, Func<CPos, bool> eligible, Func<int> nextPriority)
		{
			foreach (var direction in LegacyMapOverlayCompatibility.VeinExpansionDirections)
			{
				if (recordsUsed >= capacity)
					break;

				var cell = origin + direction;
				if (!eligible(cell) || !reservedCells.Add(cell))
					continue;

				AddCandidate(cell, nextPriority());
			}
		}

		public void Seed(CPos cell)
		{
			if (recordsUsed < capacity && reservedCells.Add(cell))
				AddCandidate(cell, 0);
		}

		void AddCandidate(CPos cell, int priority)
		{
			candidates.Add((cell, priority));
			recordsUsed++;
		}

		public bool TryTake(out CPos cell)
		{
			if (candidates.Empty)
			{
				cell = default;
				return false;
			}

			cell = candidates.Pop().Cell;
			return true;
		}

		public int GrowthBudget(bool enabled, Func<int> nextRandom, int matureCellCount)
			=> enabled && !candidates.Empty && recordsUsed <= capacity - 40 && matureCellCount <= capacity - 100
				? 1 + Math.Abs(nextRandom() % 5) : 0;

		public int TickGrowth(bool enabled, Func<int> nextRandom, int matureCellCount)
		{
			// Pausing growth suppresses the work, while the source's timer continues.
			return AdvanceTimer(growthInterval) ? GrowthBudget(enabled, nextRandom, matureCellCount) : 0;
		}

		public void BeginRetraction(CPos source, IEnumerable<CPos> matureCells)
		{
			while (!candidates.Empty)
				candidates.Pop();

			recordsUsed = 0;
			foreach (var cell in matureCells)
			{
				if (recordsUsed >= capacity)
					break;

				var offset = cell - source;
				AddCandidate(cell, 1000 - offset.Length);
			}
		}

		public int TickRetraction(int shrinkInterval, Func<int> nextRandom)
			=> AdvanceTimer(shrinkInterval) && !candidates.Empty ? 1 + Math.Abs(nextRandom() % 4) : 0;

		bool AdvanceTimer(int nextInterval)
		{
			if (--ticksUntilUpdate > 0)
				return false;

			ticksUntilUpdate = Math.Max(1, nextInterval);
			return true;
		}
	}
}
