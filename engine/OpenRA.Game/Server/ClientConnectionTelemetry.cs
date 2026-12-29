using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json.Serialization;

namespace OpenRA.Server
{
	public sealed class ClientConnectionSnapshot
	{
		[JsonPropertyName("clientId")] public int ClientId { get; set; }
		[JsonPropertyName("name")] public string Name { get; set; }
		[JsonPropertyName("ipAddress")] public string IpAddress { get; set; }
		[JsonPropertyName("clientVersion")] public string ClientVersion { get; set; }
		[JsonPropertyName("connectedUtc")] public DateTime ConnectedUtc { get; set; }
		[JsonPropertyName("connectedSeconds")] public double ConnectedSeconds { get; set; }
		[JsonPropertyName("disconnectCount")] public int DisconnectCount { get; set; }
		[JsonPropertyName("reconnectCount")] public int ReconnectCount { get; set; }
		[JsonPropertyName("latencyMs")] public double? LatencyMs { get; set; }
		[JsonPropertyName("latencySampleAgeSeconds")] public double? LatencySampleAgeSeconds { get; set; }
		[JsonPropertyName("connected")] public bool Connected { get; set; }
		[JsonPropertyName("takeoverState")] public string TakeoverState { get; set; }
	}

	// Private administrative telemetry. Callers must never publish these records in lobby discovery.
	public sealed class ClientConnectionTelemetry
	{
		sealed class Record
		{
			public int Id;
			public string Name, Ip, Version, Takeover;
			public DateTime Utc;
			public bool Connected;
			public double Started, Total, LatencyAt;
			public double? Latency;
			public int Disconnects, Reconnects;
			public long Sequence;
		}

		readonly object sync = new object();
		readonly Dictionary<int, Record> records = new Dictionary<int, Record>();
		readonly Func<DateTime> utcNow;
		readonly Func<double> monotonicSeconds;
		readonly int maxRecords;
		readonly double latencyMaxAgeSeconds;
		long sequence;

		public ClientConnectionTelemetry(Func<DateTime> utcNow = null, Func<double> monotonicSeconds = null,
			int maxRecords = 128, double latencyMaxAgeSeconds = 30)
		{
			if (maxRecords < 1 || maxRecords > 128)
				throw new ArgumentOutOfRangeException(nameof(maxRecords));
			if (double.IsNaN(latencyMaxAgeSeconds) || double.IsInfinity(latencyMaxAgeSeconds) || latencyMaxAgeSeconds <= 0)
				throw new ArgumentOutOfRangeException(nameof(latencyMaxAgeSeconds));
			this.utcNow = utcNow ?? (() => DateTime.UtcNow);
			this.monotonicSeconds = monotonicSeconds ?? (() => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);
			this.maxRecords = maxRecords;
			this.latencyMaxAgeSeconds = latencyMaxAgeSeconds;
		}

		public void Connected(int clientId, string name, string ipAddress, string clientVersion)
		{
			lock (sync)
			{
				if (!records.TryGetValue(clientId, out var record))
				{
					if (records.Count >= maxRecords)
					{
						var oldest = records.Values.Where(r => !r.Connected).OrderBy(r => r.Sequence).FirstOrDefault();
						if (oldest == null)
							return;
						records.Remove(oldest.Id);
					}

					record = new Record { Id = clientId, Utc = utcNow().ToUniversalTime() };
					records.Add(clientId, record);
				}
				else if (!record.Connected)
					record.Reconnects = Increment(record.Reconnects);

				if (!record.Connected)
				{
					record.Started = monotonicSeconds();
					record.Latency = null;
				}

				record.Connected = true;
				record.Name = Bounded(name, 128);
				record.Ip = Bounded(ipAddress, 64);
				record.Version = Bounded(clientVersion, 128);
				record.Takeover = "human";
				record.Sequence = ++sequence;
			}
		}

		public void Disconnected(int clientId, string takeoverState = "disconnected")
		{
			lock (sync)
			{
				if (!records.TryGetValue(clientId, out var record) || !record.Connected)
					return;
				record.Total += Math.Max(0, monotonicSeconds() - record.Started);
				record.Connected = false;
				record.Disconnects = Increment(record.Disconnects);
				record.Latency = null;
				record.Takeover = Bounded(takeoverState, 64);
				record.Sequence = ++sequence;
			}
		}

		public void SetTakeoverState(int clientId, string takeoverState)
		{
			lock (sync)
				if (records.TryGetValue(clientId, out var record))
					record.Takeover = Bounded(takeoverState, 64);
		}

		public void ObserveLatency(int clientId, double latencyMs)
		{
			if (double.IsNaN(latencyMs) || double.IsInfinity(latencyMs) || latencyMs < 0)
				return;
			lock (sync)
			{
				if (!records.TryGetValue(clientId, out var record) || !record.Connected)
					return;
				record.Latency = latencyMs;
				record.LatencyAt = monotonicSeconds();
			}
		}

		public IReadOnlyList<ClientConnectionSnapshot> Snapshot()
		{
			lock (sync)
			{
				var now = monotonicSeconds();
				return records.Values.OrderBy(r => r.Id).Select(r =>
				{
					var age = Math.Max(0, now - r.LatencyAt);
					var fresh = r.Connected && r.Latency.HasValue && age <= latencyMaxAgeSeconds;
					return new ClientConnectionSnapshot
					{
						ClientId = r.Id, Name = r.Name, IpAddress = r.Ip, ClientVersion = r.Version,
						ConnectedUtc = r.Utc, ConnectedSeconds = r.Total + (r.Connected ? Math.Max(0, now - r.Started) : 0),
						DisconnectCount = r.Disconnects, ReconnectCount = r.Reconnects,
						LatencyMs = fresh ? r.Latency : null, LatencySampleAgeSeconds = fresh ? age : (double?)null,
						Connected = r.Connected, TakeoverState = r.Takeover,
					};
				}).ToArray();
			}
		}

		static int Increment(int value) => value == int.MaxValue ? value : value + 1;
		static string Bounded(string value, int length) => value == null ? string.Empty : value.Substring(0, Math.Min(value.Length, length));
	}
}
