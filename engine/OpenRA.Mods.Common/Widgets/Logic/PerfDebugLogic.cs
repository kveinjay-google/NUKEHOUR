#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Threading.Tasks;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Network;
using OpenRA.Support;
using OpenRA.Traits;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public sealed class PerformanceUnitCountCache
	{
		readonly Func<(int Total, int Enemies)> count;
		long lastSample;
		(int Total, int Enemies) current;
		bool sampled;

		public PerformanceUnitCountCache(Func<int> count) : this(() => (count(), 0)) { }
		internal PerformanceUnitCountCache(Func<(int Total, int Enemies)> count) { this.count = count; }
		public int Sample(long nowMilliseconds) => SampleBoth(nowMilliseconds).Total;

		internal (int Total, int Enemies) SampleBoth(long nowMilliseconds)
		{
			if (!sampled || nowMilliseconds < lastSample || nowMilliseconds - lastSample >= 500)
			{
				current = count();
				lastSample = nowMilliseconds;
				sampled = true;
			}
			return current;
		}
	}

	// Called only by the rendering thread. One process-wide reader, with no
	// widget, world or player reference, can finish even when the HUD closes.
	sealed class PerformanceResourceCache
	{
		readonly Func<Task<RuntimeResourceSampler.DisplayReading>> request;
		Task<RuntimeResourceSampler.DisplayReading> pending;
		RuntimeResourceSampler.DisplayReading latest;
		long? lastRequest;
		internal bool Requested { get; private set; }

		internal PerformanceResourceCache(Func<Task<RuntimeResourceSampler.DisplayReading>> request) { this.request = request; }

		internal RuntimeResourceSampler.DisplayReading Sample(long now, out bool updated)
		{
			Requested = updated = false;
			var expired = lastRequest.HasValue && (now < lastRequest.Value || now - lastRequest.Value >= 1500);
			if (expired)
				latest = default;

			if (pending != null)
			{
				if (!pending.IsCompleted)
					return latest;

				if (pending.IsCompletedSuccessfully && !expired)
				{
					latest = pending.Result;
					updated = true;
				}
				else
				{
					_ = pending.Exception;
					latest = default;
				}

				pending = null;
			}

			if (!lastRequest.HasValue || now < lastRequest.Value || now - lastRequest.Value >= 500)
			{
				lastRequest = now;
				try
				{
					pending = request();
					Requested = true;
				}
				catch
				{
					// Queue failure must not interrupt drawing or cause a per-frame retry.
					latest = default;
				}
			}

			return latest;
		}
	}

	public class PerfDebugLogic : ChromeLogic
	{
		readonly Stopwatch fpsTimer;
		readonly List<(int Frame, TimeSpan Time)> frameTimings = new(32);
		readonly RuntimeResourceSampler resourceSampler = new();

		static class IosPanel
		{
			// Only CPU, RSS and managed memory are read off-thread. No UIKit calls.
			static readonly Func<RuntimeResourceSampler.DisplayReading> Read = RuntimeResourceSampler.CreateDisplayReader();
			internal static readonly string Probe = Environment.GetEnvironmentVariable("OPENRA_BENCHMARK_PANEL");
			internal static readonly PerformanceResourceCache Cache = new(() =>
				PerformanceBenchmarkPolicy.IsActive && Probe == "sync" ? Task.FromResult(Read()) : Task.Run(Read));
		}

		internal static (int Total, int Enemies) CountUnits(World world, Player player)
		{
			if (world == null)
				return default;

			// Match both PopulationLimits diagnostic queries, including passengers
			// outside the world and excluding production reservations.
			var total = 0;
			var enemies = 0;
			foreach (var actor in world.ActorsHavingTrait<Population>())
			{
				if (actor.IsDead || actor.WillDispose || actor.Owner.NonCombatant)
					continue;

				total++;
				if (player != null && player.RelationshipWith(actor.Owner) == PlayerRelationship.Enemy)
					enemies++;
			}

			return (total, enemies);
		}

		RuntimeResourceSample ReadPanelResources()
		{
			if (!Platform.IsIOS)
				return resourceSampler.Sample();

			var measure = PerformanceBenchmarkPolicy.IsActive && IosPanel.Probe is "sync" or "async";
			var resources = IosPanel.Cache.Sample(Game.RunTime, out var updated);
			if (measure)
			{
				PerfHistory.Increment("panel_sync", IosPanel.Probe == "sync" ? 1 : 0);
				PerfHistory.Increment("panel_requests", IosPanel.Cache.Requested ? 1 : 0);
				PerfHistory.Increment("panel_reads", updated ? 1 : 0);
				PerfHistory.Increment("panel_valid", updated && resources.Resources.ManagedMemoryBytes.HasValue &&
					resources.Resources.ResidentMemoryBytes.HasValue && resources.Resources.CpuPercent.HasValue ? 1 : 0);
			}

			if (measure && updated)
			{
				PerfHistory.Increment("panel_managed", resources.ManagedMs);
				PerfHistory.Increment("panel_process", resources.ProcessMs);
			}

			return resources.Resources;
		}

		public static string FormatPerformanceText(double fps, double? cpuPercent,
			string residentMemory, string managedMemory, int localTick, double tickMilliseconds,
			int renderFrame, double renderMilliseconds, int outputWidth, int outputHeight, int currentUnits)
		{
			var cpu = cpuPercent.HasValue
				? cpuPercent.Value.ToString("0.0", CultureInfo.InvariantCulture) + "%"
				: "暂无";
			var resident = residentMemory == "N/A" ? "暂无" : residentMemory;
			var managed = managedMemory == "N/A" ? "暂无" : managedMemory;
			return $"帧率：{fps.ToString("0", CultureInfo.InvariantCulture)} FPS   处理器：{cpu}\n" +
				$"内存：{resident} 常驻 / {managed} 托管\n" +
				$"逻辑：第 {localTick} 帧 / {tickMilliseconds.ToString("0.0", CultureInfo.InvariantCulture)} ms\n" +
				$"渲染：第 {renderFrame} 帧 / {renderMilliseconds.ToString("0.0", CultureInfo.InvariantCulture)} ms\n" +
				$"输出分辨率：{outputWidth} × {outputHeight}\n" +
				$"当前单位总数：{currentUnits}";
		}

		public static string AppendEnemyUnitCount(string text, int enemies) => text + $"   敌方单位：{enemies}";

		[ObjectCreator.UseCtor]
		public PerfDebugLogic(Widget widget, WorldRenderer worldRenderer, OrderManager orderManager)
		{
			bool SettingsPanelIsClosed() => Ui.CurrentWindow()?.Id != "SETTINGS_PANEL";

			var perfGraph = widget.Get("GRAPH_BG");
			perfGraph.IsVisible = () => Game.Settings.Debug.PerfGraph && SettingsPanelIsClosed();

			var perfText = widget.Get<LabelWidget>("PERF_TEXT");
			perfText.IsVisible = () => Game.Settings.Debug.PerfText && SettingsPanelIsClosed();

			var unitCount = new PerformanceUnitCountCache(() =>
			{
				var world = worldRenderer?.World;
				if (Platform.IsIOS && PerformanceBenchmarkPolicy.IsActive && IosPanel.Probe is "sync" or "async")
				{
					using var sample = new PerfSample("panel_units");
					return CountUnits(world, world?.LocalPlayer);
				}

				return CountUnits(world, world?.LocalPlayer);
			});
			// Reserve the seventh line for live multiplayer telemetry.
			perfText.Bounds.Height = Math.Max(perfText.Bounds.Height, 130);
			fpsTimer = Stopwatch.StartNew();
			frameTimings.Add((Game.RenderFrame, TimeSpan.Zero));
			perfText.GetText = () =>
			{
				// Calculate FPS as a rolling average over the last ~1 second of frames.
				frameTimings.Add((Game.RenderFrame, fpsTimer.Elapsed));
				var cutoffTime = frameTimings[^1].Time - TimeSpan.FromSeconds(1);
				var firstIndexPastCutoff = 0;
				while (frameTimings[firstIndexPastCutoff].Time < cutoffTime)
					firstIndexPastCutoff++;
				if (frameTimings.Count - firstIndexPastCutoff >= 2) // Keep at least 2 items for comparing.
					frameTimings.RemoveRange(0, firstIndexPastCutoff);
				var (oldestFrame, oldestTime) = frameTimings[0];
				var (newestFrame, newestTime) = frameTimings[^1];
				var fps = (newestFrame - oldestFrame) / (newestTime - oldestTime).TotalSeconds;

				var outputSize = Game.Renderer.OutputSize;
				var resources = ReadPanelResources();
				var counts = unitCount.SampleBoth(fpsTimer.ElapsedMilliseconds);
				var text = FormatPerformanceText(fps, resources.CpuPercent,
					RuntimeResourceSampler.FormatMegabytes(resources.ResidentMemoryBytes),
					RuntimeResourceSampler.FormatMegabytes(resources.ManagedMemoryBytes),
					Game.LocalTick, PerfHistory.Items["tick_time"].Average(Game.Settings.Debug.Samples),
					Game.RenderFrame, PerfHistory.Items["render"].Average(Game.Settings.Debug.Samples),
					outputSize.Width, outputSize.Height, counts.Total);
				text = AppendEnemyUnitCount(text, counts.Enemies);
				var world = worldRenderer?.World;
				var manager = orderManager;
				var liveMultiplayer = world?.Type == WorldType.Regular && manager?.Connection is NetworkConnection &&
					(manager.LobbyInfo.GlobalSettings.Multiplayer || manager.LobbyInfo.GlobalSettings.Dedicated);
				var reading = manager?.NetworkLatency.Read(liveMultiplayer, Game.RunTime,
					manager.Connection is NetworkConnection connection && connection.ConnectionState == ConnectionState.Connected)
					?? new LatencyReading(LatencyState.Hidden);
				return reading.State == LatencyState.Hidden ? text : text + "\n" +
					FluentProvider.GetMessage("label-performance-latency", "latency", LatencyText.Format(reading));
			};

			Game.AfterGameStart += OnGameStart;
		}

		void OnGameStart()
		{
			// Reset timings so our average doesn't include loading time.
			frameTimings.Clear();
			frameTimings.Add((Game.RenderFrame, fpsTimer.Elapsed));
		}

		bool disposed;
		protected override void Dispose(bool disposing)
		{
			if (disposing && !disposed)
			{
				disposed = true;
				Game.AfterGameStart -= OnGameStart;
			}

			base.Dispose(disposing);
		}
	}
}
