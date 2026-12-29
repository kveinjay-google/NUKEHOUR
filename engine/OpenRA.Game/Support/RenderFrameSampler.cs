#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is
 * made available under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using System.Linq;

namespace OpenRA.Support
{
	// Stopwatch ticks, measured around the existing EndFrame operations without moving them.
	public readonly struct RenderFrameTimings
	{
		public readonly long ComposeTicks;
		public readonly long InputDispatchTicks;
		public readonly long PresentCallTicks;
		public readonly long PresentReturnTimestamp;

		public RenderFrameTimings(long composeTicks, long inputDispatchTicks, long presentCallTicks, long presentReturnTimestamp)
		{
			ComposeTicks = composeTicks;
			InputDispatchTicks = inputDispatchTicks;
			PresentCallTicks = presentCallTicks;
			PresentReturnTimestamp = presentReturnTimestamp;
		}
	}

	public readonly struct RenderFrameMeasurement
	{
		internal readonly long Generation;
		internal readonly long StartTimestamp;
		internal readonly object World;
		public bool IsValid => Generation != 0;

		internal RenderFrameMeasurement(long generation, long startTimestamp, object world)
		{
			Generation = generation;
			StartTimestamp = startTimestamp;
			World = world;
		}
	}

	public sealed class RenderFrameDistribution
	{
		public int Count { get; private init; }
		public double P50Milliseconds { get; private init; }
		public double P95Milliseconds { get; private init; }
		public double P99Milliseconds { get; private init; }

		internal static RenderFrameDistribution Create(double[] values) => new()
		{
			Count = values.Length,
			P50Milliseconds = PerformanceBenchmarkSummary.Percentile(values, 0.50),
			P95Milliseconds = PerformanceBenchmarkSummary.Percentile(values, 0.95),
			P99Milliseconds = PerformanceBenchmarkSummary.Percentile(values, 0.99)
		};
	}

	public sealed class RenderFrameSummary
	{
		public string FrameIntervalMeaning => "CPU-observed interval between consecutive Present returns; not display or touch-to-photon latency";
		public string RenderDurationMeaning => "Wall duration of RenderTick work, including input dispatch and Present wait";
		public string RetentionPolicy => "First Capacity complete frames; percentiles use retained frames only";
		public int Capacity { get; internal init; }
		public int RetainedFrames { get; internal init; }
		public long TotalFrames { get; internal init; }
		public long DroppedFrames => TotalFrames - RetainedFrames;
		public RenderFrameDistribution FrameInterval { get; internal init; } = new();
		public RenderFrameDistribution RenderDuration { get; internal init; } = new();
		public RenderFrameDistribution Compose { get; internal init; } = new();
		public RenderFrameDistribution InputDispatch { get; internal init; } = new();
		public RenderFrameDistribution PresentCall { get; internal init; } = new();
	}

	// Main-thread-only. Constructed only for a benchmark, never by the normal rendering path.
	// Recording has fixed storage and performs no allocation, sorting, logging or clock reads.
	public sealed class RenderFrameSampler
	{
		public const int MaximumCapacity = 32768;
		readonly Frame[] frames;
		readonly double millisecondsPerTick;
		bool enabled;
		object world;
		long generation;
		long previousPresentTimestamp;
		bool hasPreviousPresent;
		int count;
		long total;

		public long PairedFrames { get; private set; }

		readonly struct Frame
		{
			public readonly double Interval;
			public readonly double RenderDuration;
			public readonly double Compose;
			public readonly double InputDispatch;
			public readonly double PresentCall;

			public Frame(double interval, double renderDuration, double compose, double inputDispatch, double presentCall)
			{
				Interval = interval;
				RenderDuration = renderDuration;
				Compose = compose;
				InputDispatch = inputDispatch;
				PresentCall = presentCall;
			}
		}

		public RenderFrameSampler(int capacity, long timestampFrequency)
		{
			if (capacity < 1 || capacity > MaximumCapacity)
				throw new ArgumentOutOfRangeException(nameof(capacity));
			if (timestampFrequency <= 0)
				throw new ArgumentOutOfRangeException(nameof(timestampFrequency));

			frames = new Frame[capacity];
			millisecondsPerTick = 1000d / timestampFrequency;
		}

		public bool Enabled
		{
			get => enabled;
			set
			{
				if (enabled == value)
					return;

				enabled = value;
				BreakContinuity();
			}
		}

		void BreakContinuity()
		{
			++generation;
			hasPreviousPresent = false;
		}

		public void Reset()
		{
			count = 0;
			total = 0;
			PairedFrames = 0;
			world = null;
			BreakContinuity();
		}

		public RenderFrameMeasurement BeginFrame(long timestamp, object renderedWorld)
		{
			if (!enabled || renderedWorld == null)
			{
				BreakContinuity();
				return default;
			}

			if (!ReferenceEquals(world, renderedWorld))
			{
				Reset();
				world = renderedWorld;
			}

			return new RenderFrameMeasurement(++generation, timestamp, renderedWorld);
		}

		public void EndFrame(RenderFrameMeasurement measurement, long endTimestamp, RenderFrameTimings timings, object renderedWorld)
			=> EndFrame(measurement, endTimestamp, timings, renderedWorld, false);

		public void EndFrame(RenderFrameMeasurement measurement, long endTimestamp, RenderFrameTimings timings,
			object renderedWorld, bool pairLateFrame)
		{
			if (!enabled || !measurement.IsValid || measurement.Generation != generation)
				return;

			if (!ReferenceEquals(measurement.World, renderedWorld))
			{
				Reset();
				return;
			}

			if (timings.PresentReturnTimestamp < measurement.StartTimestamp || endTimestamp < timings.PresentReturnTimestamp ||
				timings.ComposeTicks < 0 || timings.InputDispatchTicks < 0 || timings.PresentCallTicks < 0)
			{
				BreakContinuity();
				return;
			}

			var interval = hasPreviousPresent && timings.PresentReturnTimestamp >= previousPresentTimestamp ?
				(timings.PresentReturnTimestamp - previousPresentTimestamp) * millisecondsPerTick : double.NaN;
			previousPresentTimestamp = timings.PresentReturnTimestamp;
			hasPreviousPresent = true;
			++generation; // A frame can only be submitted once, including after storage fills.
			++total;
			if (pairLateFrame)
				++PairedFrames;

			if (count == frames.Length)
				return;

			frames[count++] = new Frame(interval, (endTimestamp - measurement.StartTimestamp) * millisecondsPerTick,
				timings.ComposeTicks * millisecondsPerTick, timings.InputDispatchTicks * millisecondsPerTick,
				timings.PresentCallTicks * millisecondsPerTick);
		}

		// Called only when writing the report, after sampling stops. Allocation is intentional here.
		public RenderFrameSummary Snapshot() => new()
		{
			Capacity = frames.Length,
			RetainedFrames = count,
			TotalFrames = total,
			FrameInterval = RenderFrameDistribution.Create(frames.Take(count).Select(f => f.Interval).Where(v => !double.IsNaN(v)).ToArray()),
			RenderDuration = RenderFrameDistribution.Create(frames.Take(count).Select(f => f.RenderDuration).ToArray()),
			Compose = RenderFrameDistribution.Create(frames.Take(count).Select(f => f.Compose).ToArray()),
			InputDispatch = RenderFrameDistribution.Create(frames.Take(count).Select(f => f.InputDispatch).ToArray()),
			PresentCall = RenderFrameDistribution.Create(frames.Take(count).Select(f => f.PresentCall).ToArray())
		};
	}
}
