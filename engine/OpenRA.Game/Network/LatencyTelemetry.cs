#region Copyright & License Information
/* Copyright (c) The OpenRA Developers and Contributors. GPL version 3 or later. */
#endregion

using System.Collections.Generic;
using System.Globalization;

namespace OpenRA.Network
{
	public enum LatencyState { Hidden, Pending, Available, Unavailable, Stale }

	public readonly struct LatencyReading
	{
		public readonly LatencyState State;
		public readonly int Milliseconds;
		public LatencyReading(LatencyState state, int milliseconds = 0)
		{
			State = state;
			Milliseconds = milliseconds;
		}
	}

	// Presentation telemetry only; never serialized into the deterministic Session.
	public sealed class LatencyTelemetry
	{
		public const int MaximumMilliseconds = 60000;
		public const int StaleAfterMilliseconds = 15000;
		int milliseconds;
		long sampledAt;
		bool sampled;

		public LatencyReading Read(bool liveMultiplayer, long now, bool connected = true)
		{
			if (!liveMultiplayer)
				return new LatencyReading(LatencyState.Hidden);
			if (!connected || !sampled)
				return new LatencyReading(LatencyState.Unavailable);
			return new LatencyReading(now < sampledAt || now - sampledAt > StaleAfterMilliseconds
				? LatencyState.Stale : LatencyState.Available, milliseconds);
		}

		public void Receive(string metadata, int sender, int localClient, bool replay, long now)
		{
			if (sender != 0 || replay || metadata == null || metadata.Length > 65536)
				return;

			// Existing quality nodes remain unchanged. Older clients simply skip Latency@ nodes.
			var key = "Latency@" + localClient.ToString(CultureInfo.InvariantCulture) + ":";
			using var reader = new System.IO.StringReader(metadata);
			for (var i = 0; i < 512; i++)
			{
				var line = reader.ReadLine();
				if (line == null)
					break;
				if (line.StartsWith(key, System.StringComparison.Ordinal) &&
					int.TryParse(line[key.Length..].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value) &&
					value <= MaximumMilliseconds)
				{
					milliseconds = value;
					sampledAt = now;
					sampled = true;
					break;
				}
			}
		}

		public static void AppendSample(List<MiniYamlNode> nodes, int client, int milliseconds, long sampledAt, long now)
		{
			if (milliseconds < 0 || milliseconds > MaximumMilliseconds || now < sampledAt ||
				now - sampledAt > StaleAfterMilliseconds)
				return;
			nodes.Add(new MiniYamlNode("Latency@" + client.ToString(CultureInfo.InvariantCulture),
				milliseconds.ToString(CultureInfo.InvariantCulture)));
		}
	}
}
