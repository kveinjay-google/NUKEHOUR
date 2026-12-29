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
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using OpenRA.Network;
using OpenRA.Support;

namespace OpenRA
{
	public static class HangDiagnostics
	{
		const int BreadcrumbCapacity = 64;
		const long StaleThresholdMilliseconds = 8000;
		const long LoadingStaleThresholdMilliseconds = 30000;
		const long RepeatIntervalMilliseconds = 30000;

		static readonly Stopwatch Clock = Stopwatch.StartNew();
		static readonly HangDiagnosticsState State = new(BreadcrumbCapacity);
		static readonly object lifecycleSync = new();

		static Thread watchdogThread;
		static CancellationTokenSource cancellation;
		static string supportDirectory;
		static string reportPath;
		static string pendingSnapshotReason;
		static IosSessionJournal session;

		public static void RecordSession(string kind) => session?.Record(kind);

		internal static void MapLoaded(World world)
		{
			if (!Platform.IsIOS || session == null)
				return;

			var map = world.Map;
			var imported = Path.GetFileName(map.Package?.Name)?.StartsWith("third-party-", StringComparison.OrdinalIgnoreCase) == true;
			var context = $"map={map.Uid} thirdParty={imported} size={map.MapSize.X}x{map.MapSize.Y} " +
				$"type={world.Type} initialActors={world.Actors.Count()}";
			State.SetMap(context);
			session.Record("map-loaded", context);
		}

		public static void Start(string supportDirectoryOverride = null)
		{
			if (!Platform.IsIOS)
				return;

			lock (lifecycleSync)
			{
				if (watchdogThread?.IsAlive == true)
					return;
				cancellation?.Dispose();
				cancellation = null;
				watchdogThread = null;
				Interlocked.Exchange(ref pendingSnapshotReason, null);

				try
				{
					supportDirectory = string.IsNullOrWhiteSpace(supportDirectoryOverride) ?
						Platform.SupportDir : supportDirectoryOverride;
					var logDirectory = Path.Combine(supportDirectory, "Logs");
					Directory.CreateDirectory(logDirectory);
					session ??= new IosSessionJournal(logDirectory);
					reportPath = Path.Combine(logDirectory, "hang-diagnostic.log");
					if (File.Exists(reportPath) && new FileInfo(reportPath).Length > 0)
					{
						var archive = Path.Combine(logDirectory, $"hang-diagnostic-{DateTime.UtcNow:yyyyMMdd-HHmmss}.log");
						File.Move(reportPath, archive);
					}

					File.WriteAllText(reportPath,
						$"OpenRA iOS hang diagnostics started {DateTime.UtcNow:u}{Environment.NewLine}", Encoding.UTF8);
				}
				catch (Exception e)
				{
					Console.WriteLine($"Failed to initialize iOS hang diagnostics: {e}");
					supportDirectory = null;
					reportPath = null;
					return;
				}

				cancellation = new CancellationTokenSource();
				State.Pause();
				watchdogThread = new Thread(Watch)
				{
					Name = "OpenRA iOS Hang Watchdog",
					IsBackground = true
				};
				try
				{
					watchdogThread.Start(cancellation.Token);
				}
				catch (Exception e)
				{
					// Optional diagnostics must not abort the game when native thread creation fails.
					watchdogThread = null;
					cancellation.Dispose();
					cancellation = null;
					Console.WriteLine($"Failed to start iOS hang watchdog: {e}");
				}
			}
		}

		public static void Stop()
		{
			lock (lifecycleSync)
			{
				if (watchdogThread == null)
					return;

				cancellation.Cancel();
				if (!watchdogThread.Join(2000))
					return; // Keep the canceled worker and its token alive until it exits.
				cancellation.Dispose();
				cancellation = null;
				watchdogThread = null;
				Interlocked.Exchange(ref pendingSnapshotReason, null);
			}
		}

		public static void Pause() => State.Pause();
		public static void Resume() => State.Resume(Clock.ElapsedMilliseconds);
		public static void SaveSnapshot(string reason = "manual")
		{
			if (!Platform.IsIOS)
				return;

			// Coalesce requests onto the existing watchdog. Diagnostics must not ask
			// the runtime to create additional pool threads during resource pressure.
			lock (lifecycleSync)
				if (watchdogThread?.IsAlive == true && !cancellation.IsCancellationRequested)
					Interlocked.Exchange(ref pendingSnapshotReason,
						string.IsNullOrEmpty(reason) ? "manual" : reason.Substring(0, Math.Min(reason.Length, 128)));
		}

		public static void Record(string stage)
		{
			if (!Platform.IsIOS || !PerformanceBenchmarkPolicy.RecordFrameDiagnostics)
				return;

			var orderManager = Game.OrderManager;
			var connectionState = orderManager?.Connection is NetworkConnection connection ?
				connection.ConnectionState.ToString() : orderManager?.Connection?.GetType().Name ?? "none";
			var world = orderManager?.World;
			var expectsLogicProgress = orderManager?.GameStarted == true && world != null &&
				world.Type == WorldType.Regular && !world.Paused && !world.IsLoadingGameSave &&
				(!world.IsReplay || world.ReplayTimestep != 0);
			var tickStatus = orderManager?.DiagnosticTickStatus ?? "inactive";
			State.Record(stage, Clock.ElapsedMilliseconds, orderManager?.LocalFrameNumber ?? -1,
				Game.RenderFrame, orderManager?.NetFrameNumber ?? -1, connectionState,
				expectsLogicProgress, tickStatus, orderManager?.DiagnosticMissingOrderCount ?? 0,
				orderManager?.DiagnosticFirstMissingClient ?? -1);
		}

		public static long SelectStaleThreshold(bool hasLoadingScope) =>
			hasLoadingScope ? LoadingStaleThresholdMilliseconds : StaleThresholdMilliseconds;

		static void Watch(object value)
		{
			var token = (CancellationToken)value;
			var nextSample = Clock.ElapsedMilliseconds + 10000;
			while (!token.WaitHandle.WaitOne(1000))
			{
				var now = Clock.ElapsedMilliseconds;
				if (now >= nextSample)
				{
					nextSample = now + 10000;
					var window = State.TakePerformanceWindow(now);
					if (window != null)
						session?.Sample(window, IosLoadStageJournal.ResourceSampler);
				}

				var hasLoadingScope = !DiagnosticTrace.TryIsScopeActive("Game.StartGame", out var scopeActive) ||
					scopeActive;
				var requestedReason = Interlocked.Exchange(ref pendingSnapshotReason, null);
				HangDiagnosticsSnapshot snapshot;
				if (requestedReason != null)
					snapshot = State.Snapshot(Clock.ElapsedMilliseconds);
				else if (!State.TryCreateReport(Clock.ElapsedMilliseconds, SelectStaleThreshold(hasLoadingScope),
					RepeatIntervalMilliseconds, out snapshot))
				{
					if (!hasLoadingScope && State.TrySampleHeartbeat(Clock.ElapsedMilliseconds, out var sample))
					{
						try { WriteSlowSample(sample, reportPath); }
						catch (Exception e) { Console.WriteLine($"Slow heartbeat log failed: {e.Message}"); }
					}

					continue;
				}

				try
				{
					WriteReport(snapshot, requestedReason ?? "watchdog-hang");
				}
				catch (Exception e)
				{
					Console.WriteLine($"Failed to write iOS hang diagnostics: {e}");
				}
			}
		}

		static long TraceNow() => Stopwatch.GetTimestamp() * 1000 / Stopwatch.Frequency;

		static void WriteSlowSample(HangDiagnosticsSnapshot sample, string path)
		{
			var trace = DiagnosticTrace.Buffer.ActiveOnly();
			var now = TraceNow();
			var scopes = string.Join(" | ", trace.ActiveScopes.Take(8).Select(s =>
				$"T{s.ThreadId} {s.Path} ({Math.Max(0, now - s.StartedMilliseconds)} ms)"));
			File.AppendAllText(path, $"SLOW {DateTime.UtcNow:u} heartbeat={sample.HeartbeatStaleMilliseconds} ms " +
				$"stage={sample.Stage} frame={sample.LogicFrame} tick={sample.TickStatus} trace={trace.Available} " +
				$"scopes={scopes.Substring(0, Math.Min(scopes.Length, 2048))}{Environment.NewLine}", Encoding.UTF8);
		}

		static void WriteReport(HangDiagnosticsSnapshot snapshot, string reason)
		{
			var sampledAt = TraceNow();
			var trace = DiagnosticTrace.Snapshot();
			var reportId = $"hang-{DateTime.UtcNow:yyyyMMdd-HHmmssfff}";
			if (string.IsNullOrEmpty(supportDirectory) || string.IsNullOrEmpty(reportPath))
				return;

			var pending = Path.Combine(supportDirectory, "Diagnostics", "Pending", reportId + ".oradiag");
			Directory.CreateDirectory(pending);
			var resources = IosSessionJournal.Resources(IosLoadStageJournal.ResourceSampler);
			var summary = new
			{
				ReportId = reportId,
				CreatedUtc = DateTime.UtcNow,
				Reason = reason,
				LegacyStage = snapshot.Stage,
				snapshot.StallReason,
				snapshot.StaleMilliseconds,
				snapshot.HeartbeatStaleMilliseconds,
				snapshot.LogicStaleMilliseconds,
				snapshot.LogicFrame,
				snapshot.RenderFrame,
				snapshot.NetworkFrame,
				snapshot.ConnectionState,
				snapshot.TickStatus,
				snapshot.MissingOrderCount,
				snapshot.FirstMissingClient,
				MultiplayerTiming = OpenRA.MultiplayerTiming.Enabled ? OpenRA.MultiplayerTiming.Buffer.Snapshot() : null,
				NativeResources = resources,
				ManagedMemoryBytes = GC.GetTotalMemory(false),
				WorkingSetBytes = Environment.WorkingSet,
				TraceAvailable = trace.Available,
				trace.DroppedEvents,
				ActiveScopes = trace.ActiveScopes.Select(s => new { s.ThreadId, s.SpanId, s.StartedMilliseconds, ElapsedMilliseconds = Math.Max(0, sampledAt - s.StartedMilliseconds), s.Path }),
				Heartbeats = trace.Heartbeats.ToDictionary(h => h.Key.ToString(), h => new
				{
					h.Value.TimestampMilliseconds,
					h.Value.Name,
					h.Value.Arg0,
					h.Value.Arg1
				})
			};
			File.WriteAllText(Path.Combine(pending, "summary.json"),
				JsonSerializer.Serialize(summary, new JsonSerializerOptions { WriteIndented = true }), Encoding.UTF8);
			using (var timeline = new StreamWriter(Path.Combine(pending, "timeline.txt"), false, new UTF8Encoding(false)))
				foreach (var e in trace.Events)
					timeline.WriteLine($"{e.Sequence} {e.TimestampMilliseconds} T{e.ThreadId} {e.Subsystem} {e.Phase} span={e.SpanId} parent={e.ParentSpanId} {e.Name} {e.Arg0}/{e.Arg1}");

			using var stream = new FileStream(reportPath, FileMode.Append, FileAccess.Write, FileShare.Read,
				4096, FileOptions.WriteThrough);
			using var writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
			writer.WriteLine();
			writer.WriteLine($"HANG DETECTED {DateTime.UtcNow:u}");
			writer.WriteLine($"Stage: {snapshot.Stage}");
			writer.WriteLine($"StallReason: {snapshot.StallReason}");
			writer.WriteLine($"StaleMilliseconds: {snapshot.StaleMilliseconds}");
			writer.WriteLine($"HeartbeatStaleMilliseconds: {snapshot.HeartbeatStaleMilliseconds}");
			writer.WriteLine($"LogicStaleMilliseconds: {snapshot.LogicStaleMilliseconds}");
			writer.WriteLine($"LogicFrame: {snapshot.LogicFrame}");
			writer.WriteLine($"RenderFrame: {snapshot.RenderFrame}");
			writer.WriteLine($"NetworkFrame: {snapshot.NetworkFrame}");
			writer.WriteLine($"ConnectionState: {snapshot.ConnectionState}");
			writer.WriteLine($"TickStatus: {snapshot.TickStatus}");
			writer.WriteLine($"MissingOrderCount: {snapshot.MissingOrderCount}");
			writer.WriteLine($"FirstMissingClient: {snapshot.FirstMissingClient}");
			writer.WriteLine($"ManagedMemoryBytes: {GC.GetTotalMemory(false)}");
			writer.WriteLine($"NativeResources: {resources}");
			writer.WriteLine($"WorkingSetBytes: {Environment.WorkingSet}");
			writer.WriteLine($"TraceAvailable: {trace.Available}");
			writer.WriteLine($"TraceDroppedEvents: {trace.DroppedEvents}");
			writer.WriteLine("Recent breadcrumbs:");
			foreach (var breadcrumb in snapshot.Breadcrumbs)
				writer.WriteLine(breadcrumb);
			writer.WriteLine("Active diagnostic scopes:");
			foreach (var scope in trace.ActiveScopes)
				writer.WriteLine($"Thread {scope.ThreadId}: {scope.Path} ({Math.Max(0, sampledAt - scope.StartedMilliseconds)} ms)");

			writer.Flush();
			stream.Flush(true);
		}
	}
}
