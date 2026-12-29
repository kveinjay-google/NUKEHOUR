#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is
 * made available under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version.
 */
#endregion

using System;

namespace OpenRA
{
	public sealed class HangDiagnosticsSnapshot
	{
		public string Stage { get; init; }
		public string StallReason { get; init; }
		public long StaleMilliseconds { get; init; }
		public long HeartbeatStaleMilliseconds { get; init; }
		public long LogicStaleMilliseconds { get; init; }
		public int LogicFrame { get; init; }
		public int RenderFrame { get; init; }
		public int NetworkFrame { get; init; }
		public string ConnectionState { get; init; }
		public string TickStatus { get; init; }
		public int MissingOrderCount { get; init; }
		public int FirstMissingClient { get; init; }
		public string[] Breadcrumbs { get; init; }
	}

	public sealed class HangDiagnosticsState
	{
		readonly object sync = new();
		readonly Breadcrumb[] breadcrumbs;
		readonly int capacity;
		int breadcrumbStart;
		int breadcrumbCount;

		string stage = "not-started";
		string connectionState = "unknown";
		string tickStatus = "inactive";
		int missingOrderCount;
		int firstMissingClient = -1;
		long lastHeartbeatMilliseconds;
		long lastLogicProgressMilliseconds;
		long lastReportMilliseconds = long.MinValue;
		long sampledHeartbeat = long.MinValue;
		long lastSample = long.MinValue;
		int logicFrame;
		int renderFrame;
		int networkFrame;
		bool logicProgressExpected;
		bool paused;
		bool hasRecordedHeartbeat;
		int slowStages;
		int peakFrame;
		long peakMs;
		string peakStage;
		long syncMaxMs;
		long worldMaxMs;
		long renderMaxMs;
		long presentMaxMs;
		string mapContext = "map=unknown";

		public void SetMap(string context)
		{
			lock (sync)
			{
				mapContext = context;
				ResetWindow();
				hasRecordedHeartbeat = false;
			}
		}

		void ResetWindow()
		{
			slowStages = peakFrame = 0;
			peakStage = null;
			syncMaxMs = worldMaxMs = renderMaxMs = presentMaxMs = peakMs = 0;
		}

		// Attribute the elapsed interval to its preceding entry, never to the exit.
		// Reuse the breadcrumb lock. Only the watchdog formats the aggregate.
		void ObserveStage(long elapsed)
		{
			if (elapsed <= 0)
				return;

			switch (stage)
			{
				case "logic.sync-hash.enter":
					syncMaxMs = Math.Max(syncMaxMs, elapsed);
					break;
				case "logic.world-tick.enter":
					worldMaxMs = Math.Max(worldMaxMs, elapsed);
					break;
				case "logic.world-render-state.enter":
				case "render.prepare.enter":
				case "render.world-draw.enter":
				case "render.ui-draw.enter":
					renderMaxMs = Math.Max(renderMaxMs, elapsed);
					break;
				case "render.present.enter":
					presentMaxMs = Math.Max(presentMaxMs, elapsed);
					break;
				case "save.capture.enter":
				case "save.package.enter":
				case "save.write.enter":
				case "logic.order-readiness.enter":
				case "logic.order-generator.enter":
				case "logic.delayed-actions.enter":
				case "logic.network-receive.enter":
					break;
				default:
					return;
			}

			if (elapsed >= 40)
				slowStages++;
			if (elapsed > peakMs)
			{
				peakMs = elapsed;
				peakStage = stage;
				peakFrame = logicFrame;
			}
		}

		public string TakePerformanceWindow(long now)
		{
			lock (sync)
			{
				if (paused || !hasRecordedHeartbeat)
					return null;

				var text = $"{mapContext} logic={logicFrame} render={renderFrame} stage={stage} tick={tickStatus} " +
					$"heartbeatMs={Math.Max(0, now - lastHeartbeatMilliseconds)} slowStages={slowStages} peak={peakStage ?? "none"} " +
					$"peakMs={peakMs} peakFrame={peakFrame} syncMaxMs={syncMaxMs} worldMaxMs={worldMaxMs} " +
					$"renderMaxMs={renderMaxMs} presentMaxMs={presentMaxMs}";
				ResetWindow();
				return text;
			}
		}

		public HangDiagnosticsState(int capacity)
		{
			if (capacity < 1)
				throw new ArgumentOutOfRangeException(nameof(capacity));

			this.capacity = capacity;
			breadcrumbs = new Breadcrumb[capacity];
		}

		public void Record(string newStage, long nowMilliseconds, int newLogicFrame,
			int newRenderFrame, int newNetworkFrame, string newConnectionState,
			bool newLogicProgressExpected = false, string newTickStatus = "inactive",
			int newMissingOrderCount = 0, int newFirstMissingClient = -1)
		{
			lock (sync)
			{
				if (!newLogicProgressExpected || !logicProgressExpected || newLogicFrame != logicFrame)
					lastLogicProgressMilliseconds = nowMilliseconds;

				if (!paused && hasRecordedHeartbeat)
					ObserveStage(nowMilliseconds - lastHeartbeatMilliseconds);
				hasRecordedHeartbeat |= !paused;
				stage = newStage;
				lastHeartbeatMilliseconds = nowMilliseconds;
				logicFrame = newLogicFrame;
				renderFrame = newRenderFrame;
				networkFrame = newNetworkFrame;
				connectionState = newConnectionState;
				tickStatus = newTickStatus;
				missingOrderCount = newMissingOrderCount;
				firstMissingClient = newFirstMissingClient;
				logicProgressExpected = newLogicProgressExpected;

				var index = (breadcrumbStart + breadcrumbCount) % capacity;
				breadcrumbs[index] = new Breadcrumb(nowMilliseconds, newStage);
				if (breadcrumbCount < capacity)
					breadcrumbCount++;
				else
					breadcrumbStart = (breadcrumbStart + 1) % capacity;
			}
		}

		public void Pause()
		{
			lock (sync)
			{
				paused = true;
				hasRecordedHeartbeat = false;
			}
		}

		public void Resume(long nowMilliseconds)
		{
			lock (sync)
			{
				paused = false;
				lastHeartbeatMilliseconds = nowMilliseconds;
				lastLogicProgressMilliseconds = nowMilliseconds;
			}
		}

		// A short freeze must not consume the full watchdog report allowance.
		public bool TrySampleHeartbeat(long now, out HangDiagnosticsSnapshot snapshot)
		{
			lock (sync)
			{
				snapshot = null;
				var age = now - lastHeartbeatMilliseconds;
				if (paused || !hasRecordedHeartbeat || age < 2000 || age >= 8000 ||
					sampledHeartbeat == lastHeartbeatMilliseconds ||
					(lastSample != long.MinValue && now - lastSample < 10000))
					return false;

				sampledHeartbeat = lastHeartbeatMilliseconds;
				lastSample = now;
				snapshot = CreateSnapshot(age, "slow-heartbeat", age, now - lastLogicProgressMilliseconds);
				return true;
			}
		}

		public bool TryCreateReport(long nowMilliseconds, long staleThresholdMilliseconds,
			long repeatIntervalMilliseconds, out HangDiagnosticsSnapshot snapshot)
		{
			lock (sync)
			{
				var heartbeatStale = nowMilliseconds - lastHeartbeatMilliseconds;
				var logicStale = nowMilliseconds - lastLogicProgressMilliseconds;
				var heartbeatHung = heartbeatStale >= staleThresholdMilliseconds;
				var logicHung = logicProgressExpected && logicStale >= staleThresholdMilliseconds;
				if (paused || !hasRecordedHeartbeat || (!heartbeatHung && !logicHung) ||
					(lastReportMilliseconds != long.MinValue && nowMilliseconds - lastReportMilliseconds < repeatIntervalMilliseconds))
				{
					snapshot = null;
					return false;
				}

				lastReportMilliseconds = nowMilliseconds;
				var reason = heartbeatHung ? "main-heartbeat" : "logic-progress";
				var stale = heartbeatHung ? heartbeatStale : logicStale;
				snapshot = CreateSnapshot(stale, reason, heartbeatStale, logicStale);
				return true;
			}
		}

		public HangDiagnosticsSnapshot Snapshot(long nowMilliseconds)
		{
			lock (sync)
				return CreateSnapshot(
					nowMilliseconds - lastHeartbeatMilliseconds,
					"snapshot",
					nowMilliseconds - lastHeartbeatMilliseconds,
					nowMilliseconds - lastLogicProgressMilliseconds);
		}

		HangDiagnosticsSnapshot CreateSnapshot(long staleMilliseconds, string stallReason,
			long heartbeatStaleMilliseconds, long logicStaleMilliseconds)
		{
			return new HangDiagnosticsSnapshot
			{
				Stage = stage,
				StallReason = stallReason,
				StaleMilliseconds = staleMilliseconds,
				HeartbeatStaleMilliseconds = heartbeatStaleMilliseconds,
				LogicStaleMilliseconds = logicStaleMilliseconds,
				LogicFrame = logicFrame,
				RenderFrame = renderFrame,
				NetworkFrame = networkFrame,
				ConnectionState = connectionState,
				TickStatus = tickStatus,
				MissingOrderCount = missingOrderCount,
				FirstMissingClient = firstMissingClient,
				Breadcrumbs = SnapshotBreadcrumbs()
			};
		}

		string[] SnapshotBreadcrumbs()
		{
			var result = new string[breadcrumbCount];
			for (var i = 0; i < breadcrumbCount; i++)
			{
				var breadcrumb = breadcrumbs[(breadcrumbStart + i) % capacity];
				result[i] = $"{breadcrumb.TimeMilliseconds} {breadcrumb.Stage}";
			}

			return result;
		}

		readonly struct Breadcrumb
		{
			public readonly long TimeMilliseconds;
			public readonly string Stage;

			public Breadcrumb(long timeMilliseconds, string stage)
			{
				TimeMilliseconds = timeMilliseconds;
				Stage = stage;
			}
		}
	}
}
