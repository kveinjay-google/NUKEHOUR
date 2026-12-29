using System;
using System.Linq;

namespace OpenRA.Server
{
	// Monotonic transport measurements; no state from the gameplay simulation.
	public sealed class ConnectionHealth
	{
		public static int ResponseTimeout(bool reconnect, bool started, int lastOrdersFrame, int orderLatency) =>
			reconnect && started && (long)lastOrdersFrame > (long)orderLatency + 1 ? 15000 : 60000;

		public double Score { get; private set; }
		public long SampledAt { get; private set; } = long.MinValue;
		public int LatencyMs { get; private set; }
		long? highSince, lastWarning;
		public bool Observe(int[] samples, long now, bool allowWarning = true)
		{
			if (samples == null || samples.Length == 0) return false;
			var recent = samples.Skip(Math.Max(0, samples.Length - 5)).Where(p => p >= 0 && p <= 60000).ToArray();
			if (recent.Length == 0) return false;
			if (SampledAt != long.MinValue && (now < SampledAt || now - SampledAt > 5000)) highSince = null;
			SampledAt = now;
			LatencyMs = (int)recent.Average();
			Score = LatencyMs + 2.0 * (recent.Max() - recent.Min());
			if (LatencyMs < 200) highSince = null;
			if (LatencyMs < 300) return false;
			highSince ??= now;
			if (!allowWarning || now - highSince.Value < 5000 || lastWarning.HasValue && now - lastWarning.Value < 60000) return false;
			lastWarning = now;
			return true;
		}
	}
}
