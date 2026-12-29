#region Copyright & License Information
/* Copyright (c) The OpenRA Developers and Contributors. GPL version 3 or later. */
#endregion

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using OpenRA.Network;

namespace OpenRA.Mods.Common.Network
{
	// Connect and close only: no handshake response, game join, or lobby slot.
	// Callers must exclude started rooms, whose game listener is already closed.
	public sealed class ServerLatencyProbe : IDisposable
	{
		public const int MaximumEndpoints = 256;
		public const int CacheMilliseconds = 30000;
		const int Workers = 4;
		readonly object sync = new();
		readonly Func<string, CancellationToken, Task<int?>> connect;
		readonly Func<long> clock;
		Dictionary<string, Sample> samples = new(StringComparer.OrdinalIgnoreCase);
		CancellationTokenSource cancellation;
		Task completion = Task.CompletedTask;
		bool disposed;

		sealed class Sample
		{
			public int? Milliseconds;
			public long Updated;
			public bool Completed;
		}

		public ServerLatencyProbe(Func<string, CancellationToken, Task<int?>> connect = null, Func<long> clock = null)
		{
			this.connect = connect ?? ConnectAsync;
			this.clock = clock ?? (() => Environment.TickCount64);
		}

		public int Count { get { lock (sync) return samples.Count; } }
		public Task Completion { get { lock (sync) return completion; } }

		public LatencyReading Read(string address)
		{
			lock (sync)
			{
				if (address == null || !samples.TryGetValue(address, out var sample))
					return new LatencyReading(LatencyState.Unavailable);
				if (!sample.Completed)
					return new LatencyReading(LatencyState.Pending);
				var age = clock() - sample.Updated;
				if (age < 0 || age >= CacheMilliseconds)
					return new LatencyReading(LatencyState.Stale);
				return new LatencyReading(sample.Milliseconds.HasValue ? LatencyState.Available : LatencyState.Unavailable,
					sample.Milliseconds ?? 0);
			}
		}

		public void Refresh(IEnumerable<string> addresses)
		{
			lock (sync)
			{
				if (disposed)
					return;
				var now = clock();
				var next = new Dictionary<string, Sample>(StringComparer.OrdinalIgnoreCase);
				// Bound enumeration as well as connections; directory input is untrusted.
				foreach (var address in addresses.Take(MaximumEndpoints))
				{
					if (address == null || !TryEndpoint(address, out _, out _) || next.ContainsKey(address))
						continue;
					var cached = samples.TryGetValue(address, out var sample) && sample.Completed &&
						now >= sample.Updated && now - sample.Updated < CacheMilliseconds;
					next.Add(address, cached ? sample : new Sample());
				}

				// Directory polling must not repeatedly cancel the tail of a large batch.
				if (cancellation != null && samples.Count == next.Count && next.Keys.All(samples.ContainsKey))
					return;

				cancellation?.Cancel();
				var previous = completion;
				var current = new CancellationTokenSource();
				cancellation = current;
				samples = next;
				var pending = new Queue<string>(next.Where(pair => !pair.Value.Completed).Select(pair => pair.Key));
				completion = Task.Run(async () =>
				{
					// Join cancelled workers before starting replacements: never exceed four sockets.
					await previous.ConfigureAwait(false);
					try
					{
						await Task.WhenAll(Enumerable.Range(0, Workers).Select(_ => WorkerAsync())).ConfigureAwait(false);
					}
					finally
					{
						lock (sync)
						{
							if (cancellation == current)
								cancellation = null;
							current.Dispose();
						}
					}

					async Task WorkerAsync()
					{
						while (true)
						{
							string address;
							lock (sync)
							{
								if (current.IsCancellationRequested || pending.Count == 0)
									return;
								address = pending.Dequeue();
							}

							int? value = null;
							using var timeout = CancellationTokenSource.CreateLinkedTokenSource(current.Token);
							timeout.CancelAfter(2000);
							try { value = await connect(address, timeout.Token).ConfigureAwait(false); }
							catch (Exception ex)
							{
								// Probe failures must not poison subsequent batches.
								Debug.WriteLine($"Server latency probe unavailable: {ex.Message}");
							}
							lock (sync)
							{
								if (disposed || current.IsCancellationRequested || samples != next)
									return;
								var sample = next[address];
								sample.Milliseconds = value >= 0 && value <= LatencyTelemetry.MaximumMilliseconds ? value : null;
								sample.Updated = clock();
								sample.Completed = true;
							}
						}
					}
				});
			}
		}

		public static bool TryEndpoint(string address, out string host, out int port)
		{
			host = null;
			port = 0;
			if (string.IsNullOrWhiteSpace(address) || address.Length > 512 || address.Any(char.IsWhiteSpace))
				return false;
			var separator = address.LastIndexOf(':');
			if (separator <= 0 || !int.TryParse(address[(separator + 1)..], out port) || port < 1 || port > 65535)
				return false;
			host = address[..separator];
			if (host.StartsWith("[", StringComparison.Ordinal) && host.EndsWith("]", StringComparison.Ordinal))
				host = host[1..^1];
			return Uri.CheckHostName(host) != UriHostNameType.Unknown;
		}

		static async Task<int?> ConnectAsync(string address, CancellationToken token)
		{
			if (!TryEndpoint(address, out var host, out var port))
				return null;
			using var client = new TcpClient();
			var timer = Stopwatch.StartNew();
			await client.ConnectAsync(host, port, token).ConfigureAwait(false);
			return (int)Math.Min(LatencyTelemetry.MaximumMilliseconds, timer.ElapsedMilliseconds);
		}

		public void Dispose()
		{
			lock (sync)
			{
				disposed = true;
				cancellation?.Cancel();
				samples.Clear();
			}
		}
	}
}
