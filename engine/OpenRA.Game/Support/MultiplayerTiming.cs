using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading;

namespace OpenRA
{
	public enum MultiplayerMetric
	{
		ClientTryTick, ClientTickImmediate, ClientProcessOrders, ClientSocketWrite,
		ClientReceiveBatch, ClientReceiveQueueAge, ClientReceiveQueueDepth, ClientReceiveBackpressure,
		ClientOrderArrival, ClientMissingOrder, ClientWaitPoll, ClientLockstepWait,
		ClientOrderQueueDepth, ClientTickScale, ServerEventAge, ServerEventDepth,
		ServerPacketQueueAge, ServerEventExecution, ServerReceiveOrders, ServerDispatchOrders, ServerSocketWrite,
		ServerSendQueueBytes, ServerPing, ServerOrderArrival, ServerTickScale,
		InnerLogicTick, WorldTick, WorldDraw, RenderTick, FrameInterval,
		PresentedFrameInterval, AllocatedBytes, GcGeneration0, GcGeneration1, GcGeneration2, GcPauseObserved,
		ClientSendFailure,
		Count
	}

	public readonly struct MultiplayerTimingSample
	{
		public MultiplayerMetric Metric { get; }
		public long Timestamp { get; }
		public int ThreadId { get; }
		public long Duration { get; }
		public int Client { get; }
		public int Frame { get; }
		public long Value { get; }
		public long Extra { get; }
		public MultiplayerTimingSample(MultiplayerMetric metric, long timestamp, long duration,
			int client, int frame, long value, long extra)
		{
			Metric = metric; Timestamp = timestamp; Duration = duration; ThreadId = Environment.CurrentManagedThreadId;
			Client = client; Frame = frame; Value = value; Extra = extra;
		}
	}

	public sealed class MultiplayerTimingSnapshot
	{
		public long Frequency { get; init; } = Stopwatch.Frequency;
		public string[] MetricNames { get; init; } = Enum.GetNames<MultiplayerMetric>();
		public long TotalRecords { get; init; }
		public long Overwritten { get; init; }
		public long DroppedContention { get; init; }
		public long[] Counts { get; init; }
		public long[] DurationTotals { get; init; }
		public long[] DurationMaxima { get; init; }
		public MultiplayerTimingSample[] Samples { get; init; }
		public MultiplayerTimingSample[] RecentByMetric { get; init; }
		public MultiplayerTimingSample[] SlowSamples { get; init; }
		public long[] ValueMaxima { get; init; }
	}

	// Numeric, process-local diagnostics: never stores orders, tokens, names or addresses.
	public sealed class MultiplayerTimingBuffer
	{
		readonly object gate = new();
		readonly MultiplayerTimingSample[] samples;
		const int PerMetricCapacity = 256;
		readonly MultiplayerTimingSample[] perMetric = new MultiplayerTimingSample[(int)MultiplayerMetric.Count * PerMetricCapacity];
		readonly MultiplayerTimingSample[] slowSamples = new MultiplayerTimingSample[256];
		readonly long[] valueMaxima = new long[(int)MultiplayerMetric.Count];
		int slowNext, slowCount;
		readonly long[] counts = new long[(int)MultiplayerMetric.Count];
		readonly long[] totals = new long[(int)MultiplayerMetric.Count];
		readonly long[] maxima = new long[(int)MultiplayerMetric.Count];
		long total, dropped;
		int next, count;
		public MultiplayerTimingBuffer(int capacity = 8192)
		{
			if (capacity < 16 || capacity > 65536) throw new ArgumentOutOfRangeException(nameof(capacity));
			samples = new MultiplayerTimingSample[capacity];
		}

		public void Record(MultiplayerMetric metric, long duration = 0, int client = -1, int frame = 0, long value = 0, long extra = 0)
		{
			if ((uint)metric >= (uint)MultiplayerMetric.Count || duration < 0) throw new ArgumentOutOfRangeException(nameof(metric));
			if (!Monitor.TryEnter(gate)) { Interlocked.Increment(ref dropped); return; }
			try
			{
				var sample = new MultiplayerTimingSample(metric, Stopwatch.GetTimestamp(), duration, client, frame, value, extra);
				samples[next] = sample;
				perMetric[(int)metric * PerMetricCapacity + counts[(int)metric] % PerMetricCapacity] = sample;
				if (duration >= Stopwatch.Frequency / 125)
				{
					slowSamples[slowNext] = sample; slowNext = (slowNext + 1) % slowSamples.Length;
					slowCount = Math.Min(slowCount + 1, slowSamples.Length);
				}
				next = (next + 1) % samples.Length; count = Math.Min(count + 1, samples.Length); total++;
				valueMaxima[(int)metric] = Math.Max(valueMaxima[(int)metric], value);
				counts[(int)metric]++; totals[(int)metric] += duration;
				maxima[(int)metric] = Math.Max(maxima[(int)metric], duration);
			}
			finally { Monitor.Exit(gate); }
		}

		public MultiplayerTimingScope Measure(MultiplayerMetric metric, int client = -1, int frame = 0, long value = 0, long extra = 0) =>
			new(this, metric, client, frame, value, extra);

		// Explicit diagnostic session boundary, never called by gameplay pacing.
		public void Reset()
		{
			lock (gate)
			{
				Array.Clear(samples); Array.Clear(perMetric); Array.Clear(slowSamples);
				Array.Clear(counts); Array.Clear(totals); Array.Clear(maxima); Array.Clear(valueMaxima);
				total = 0; Interlocked.Exchange(ref dropped, 0); next = count = slowNext = slowCount = 0;
			}
		}

		public MultiplayerTimingSnapshot Snapshot()
		{
			lock (gate)
			{
				var copy = new MultiplayerTimingSample[count];
				for (var i = 0; i < count; i++) copy[i] = samples[(next - count + samples.Length + i) % samples.Length];
				var recentCount = 0;
				for (var m = 0; m < counts.Length; m++) recentCount += (int)Math.Min(counts[m], PerMetricCapacity);
				var recent = new MultiplayerTimingSample[recentCount]; var offset = 0;
				for (var m = 0; m < counts.Length; m++)
				{
					var n = (int)Math.Min(counts[m], PerMetricCapacity);
					for (var i = 0; i < n; i++) recent[offset++] = perMetric[m * PerMetricCapacity + (counts[m] - n + i) % PerMetricCapacity];
				}
				var slow = new MultiplayerTimingSample[slowCount];
				for (var i = 0; i < slow.Length; i++) slow[i] = slowSamples[(slowNext - slowCount + slowSamples.Length + i) % slowSamples.Length];
				return new MultiplayerTimingSnapshot { Samples = copy, RecentByMetric = recent, SlowSamples = slow,
					ValueMaxima = (long[])valueMaxima.Clone(), TotalRecords = total, Overwritten = total - count,
					DroppedContention = Interlocked.Read(ref dropped), Counts = (long[])counts.Clone(),
					DurationTotals = (long[])totals.Clone(), DurationMaxima = (long[])maxima.Clone() };
			}
		}
	}

	public readonly struct MultiplayerTimingScope : IDisposable
	{
		readonly MultiplayerTimingBuffer buffer;
		readonly MultiplayerMetric metric;
		readonly long start, value, extra;
		readonly int client, frame;
		public MultiplayerTimingScope(MultiplayerTimingBuffer buffer, MultiplayerMetric metric, int client, int frame, long value, long extra)
		{
			this.buffer = buffer; this.metric = metric; this.client = client; this.frame = frame;
			this.value = value; this.extra = extra; start = Stopwatch.GetTimestamp();
		}
		public void Dispose() => buffer?.Record(metric, Stopwatch.GetTimestamp() - start, client, frame, value, extra);
	}

	public static class MultiplayerTiming
	{
		public static readonly bool Enabled = Environment.GetEnvironmentVariable("NUKEHOUR_NETWORK_TIMING") == "1";
		public static readonly MultiplayerTimingBuffer Buffer = Enabled ? new MultiplayerTimingBuffer() : null;
		static long previousFrame, previousPresent, previousAllocated, previousGcIndex;
		static readonly int[] previousCollections = new int[3];
		public static long Timestamp => Enabled ? Stopwatch.GetTimestamp() : 0;
		public static MultiplayerTimingScope Measure(MultiplayerMetric metric, int client = -1, int frame = 0, long value = 0, long extra = 0) =>
			Buffer == null ? default : Buffer.Measure(metric, client, frame, value, extra);
		public static void Record(MultiplayerMetric metric, long duration = 0, int client = -1, int frame = 0, long value = 0, long extra = 0) =>
			Buffer?.Record(metric, duration, client, frame, value, extra);
		public static void Since(MultiplayerMetric metric, long start, int client = -1, int frame = 0, long value = 0, long extra = 0)
		{
			if (Buffer != null && start != 0) Buffer.Record(metric, Math.Max(0, Stopwatch.GetTimestamp() - start), client, frame, value, extra);
		}
		// Explicit main-thread diagnostic boundary. Never resets simulation or networking.
		public static void StartSession()
		{
			if (!Enabled) return;
			Buffer.Reset(); previousFrame = previousPresent = 0;
			previousAllocated = GC.GetTotalAllocatedBytes(false); previousGcIndex = GC.GetGCMemoryInfo().Index;
			for (var i = 0; i < 3; i++) previousCollections[i] = GC.CollectionCount(i);
		}
		public static void Presented(int frame)
		{
			if (!Enabled) return;
			var now = Stopwatch.GetTimestamp();
			Record(MultiplayerMetric.PresentedFrameInterval, previousPresent == 0 ? 0 : now - previousPresent, frame: frame);
			previousPresent = now;
		}

		// Called on the render thread only; index changes expose the last GC's pauses,
		// not a complete event stream if several collections occur between frames.
		public static void Frame(int frame)
		{
			if (!Enabled) return;
			var hadPreviousFrame = previousFrame != 0;
			var now = Stopwatch.GetTimestamp(); var allocated = GC.GetTotalAllocatedBytes(false);
			if (previousFrame != 0)
			{
				Record(MultiplayerMetric.FrameInterval, now - previousFrame, frame: frame);
				Record(MultiplayerMetric.AllocatedBytes, now - previousFrame, frame: frame, value: Math.Max(0, allocated - previousAllocated));
			}
			previousFrame = now; previousAllocated = allocated;
			for (var i = 0; i < 3; i++)
			{
				var c = GC.CollectionCount(i); var delta = c - previousCollections[i];
				if (hadPreviousFrame && delta > 0) Record(MultiplayerMetric.GcGeneration0 + i, frame: frame, value: delta);
				previousCollections[i] = c;
			}
			var gc = GC.GetGCMemoryInfo();
			if (gc.Index != previousGcIndex)
			{
				long ticks = 0; foreach (var pause in gc.PauseDurations) ticks += pause.Ticks;
				if (hadPreviousFrame) Record(MultiplayerMetric.GcPauseObserved, (long)(ticks * (double)Stopwatch.Frequency / TimeSpan.TicksPerSecond), frame: frame, value: gc.Index, extra: gc.Index - previousGcIndex);
				previousGcIndex = gc.Index;
			}
		}
		public static void Save(string path)
		{
			if (!Enabled) return;
			var json = JsonSerializer.Serialize(Buffer.Snapshot(), new JsonSerializerOptions { WriteIndented = true });
			using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
			using var writer = new StreamWriter(stream);
			writer.Write(json);
		}
	}
}
