using System;
using System.Collections.Generic;

namespace OpenRA.Mods.RA2.Content
{
	public sealed class LegacyMapTriggerExecutionGuard
	{
		readonly HashSet<string> active = new(StringComparer.OrdinalIgnoreCase);
		int operations;
		public bool TryEnter(string key)
		{
			if (active.Count == 0) operations = 0;
			if (active.Count >= 32 || operations >= 2048 || !active.Add(key)) return false;
			operations++;
			return true;
		}
		public void Exit(string key) => active.Remove(key);
	}

	public static class LegacyMapTransportAllocation
	{
		// Zero marks an incompatible passenger. Each selected index is consumed by
		// the caller, so subsequent transports cannot create the same passenger.
		public static int[] SelectPassengers(IReadOnlyList<int> weights, int capacity)
		{
			if (weights.Count > 128) throw new ArgumentOutOfRangeException(nameof(weights));
			var selected = new List<int>();
			long remaining = Math.Max(0, capacity);
			for (var i = 0; i < weights.Count; i++)
				if (weights[i] > 0 && weights[i] <= remaining)
				{
					selected.Add(i);
					remaining -= weights[i];
				}
			return selected.ToArray();
		}
	}
}
