using System.Globalization;
using System.Runtime.InteropServices;
using OpenRA;
using OpenRA.Graphics;
using OpenRA.Mods.Cnc.Traits;
using OpenRA.Mods.Common.Traits;
using OpenRA.Support;
using UIKit;

namespace OpenRA.iOS;

// Sample only on the game/UIKit thread, at a low fixed frequency. Keep values,
// never World/Actor references, so diagnostics cannot retain a disposed match.
sealed class IosFailureDiagnostics
{
	const int Capacity = 30;
	readonly IosFailureReport emergencyReport = new(
		Guid.NewGuid().ToString("N"), DateTimeOffset.UtcNow,
		new IosStartupFailureInfo("NH-IOS-START-0001", IosStartupFailureCategory.General),
		"Diagnostic capture failed / 无法生成完整诊断。原始错误原因未能保存。",
		"Emergency fallback report. Original exception, occurrence timestamp, phase and memory are unavailable. " +
		"The report ID and timestamp were reserved at application launch. This is not evidence of an out-of-memory failure.", "unavailable");
	// Outer throttle owns the 2-second cadence; forced warning samples must be fresh.
	readonly RuntimeResourceSampler sampler = new(1);
	readonly string?[] recent = new string?[Capacity];
	readonly string build = IosProductVersion.DisplayVersion;
	readonly string device = HardwareModel();
	readonly string system = UIDevice.CurrentDevice.SystemName + " " + UIDevice.CurrentDevice.SystemVersion;
	int next;
	int count;
	long nextSample;
	long? peakResident;
	long? peakManaged;
	int memoryWarnings;
	int sampleFailures;
	string? sampleError;
	bool pendingMemoryWarning;
	string phase = "startup";
	string? map;
	string? counts;
	string? sampledAt;

	[DllImport("libc", SetLastError = true)]
	static extern int sysctlbyname(string name, byte[] oldp, ref nuint oldlenp, IntPtr newp, nuint newlen);

	static string HardwareModel()
	{
		try
		{
			var bytes = new byte[128];
			nuint length = (nuint)bytes.Length;
			if (sysctlbyname("hw.machine", bytes, ref length, IntPtr.Zero, 0) == 0 && length > 1 && length <= (nuint)bytes.Length)
				return System.Text.Encoding.UTF8.GetString(bytes, 0, (int)length - 1);
		}
		catch { }

		return UIDevice.CurrentDevice.Model;
	}

	public void Observe(bool force = false)
	{
		var now = Environment.TickCount64;
		try
		{
			var world = Game.OrderManager?.World;
			phase = world == null ? "startup" : world.Type != WorldType.Regular ? "menu" :
				world.WorldTick <= 0 || world.IsLoadingGameSave ? "loading" : "gameplay";
			if (!force && now < nextSample)
				return;
			nextSample = now + 2000;
			map = world?.Map == null ? null : world.Map.Title + " [" + world.Map.Uid + "]";
			counts = null;
			if (world != null && world.Type == WorldType.Regular)
			{
				var players = 0;
				var bots = 0;
				foreach (var player in world.Players)
					if (player.Playable && !player.NonCombatant)
					{
						players++;
						if (player.IsBot)
							bots++;
					}

				var units = 0;
				var buildings = 0;
				// Trait registry includes cargo occupants even while absent from World.Actors.
				foreach (var pair in world.ActorsWithTrait<Mobile>())
					if (!pair.Actor.IsDead && !pair.Actor.Disposed)
						units++;
				foreach (var pair in world.ActorsWithTrait<Aircraft>())
					if (!pair.Actor.IsDead && !pair.Actor.Disposed)
						units++;
				foreach (var pair in world.ActorsWithTrait<Building>())
					if (!pair.Actor.IsDead && !pair.Actor.Disposed)
						buildings++;
				counts = $"players={players}; AI={bots}; units={units}; buildings={buildings}; " +
					$"tick={world.WorldTick}; simulationSeconds={world.WorldTick * (long)world.Timestep / 1000}";
			}

			var chrome = ChromeProvider.GetCacheSnapshot();
			var models = world?.WorldActor?.TraitOrDefault<ModelRenderer>();
			var model = models == null ? default : models.GetCacheSnapshot();
			// These are color-pixel estimates, not total GPU RSS: depth/driver overhead is excluded.
			counts = $"{counts} memoryMode={IosMemoryPolicy.Current.Mode}; lowMemory={IosMemoryPolicy.Current.LowMemory}; " +
				$"menuVideoAllowed={IosMemoryPolicy.Current.AllowMenuVideo}; physicalMemoryBytes={IosMemoryPolicy.PhysicalMemoryBytes}; " +
				$"chromeSheets={chrome.Sheets}; chromeSprites={chrome.Sprites}; " +
				$"chromePanelSprites={chrome.PanelSprites}; chromeCollectionAliases={chrome.CollectionAliases}; " +
				$"chrome.colorPixelEstimateBytes={chrome.ColorPixelEstimateBytes}; " +
				$"modelMappedBuffers={model.MappedBuffers}; modelUnmappedBuffers={model.UnmappedBuffers}; " +
				$"modelQueuedRenders={model.QueuedRenders}; model.colorPixelEstimateBytes={model.ColorPixelEstimateBytes}";

			System.Threading.ThreadPool.GetAvailableThreads(out var availableWorkers, out var availableIo);
			System.Threading.ThreadPool.GetMaxThreads(out var maxWorkers, out var maxIo);
			var heap = GC.GetGCMemoryInfo();
			counts += $"; threadPoolThreads={System.Threading.ThreadPool.ThreadCount}; " +
				$"threadPoolPending={System.Threading.ThreadPool.PendingWorkItemCount}; " +
				$"threadPoolWorkersAvailable={availableWorkers}/{maxWorkers}; threadPoolIoAvailable={availableIo}/{maxIo}; " +
				$"gcHeapBytes={heap.HeapSizeBytes}; gcFragmentedBytes={heap.FragmentedBytes}; " +
				$"gcMemoryLoadBytes={heap.MemoryLoadBytes}; gcAvailableBytes={heap.TotalAvailableMemoryBytes}; " +
				$"chromePendingImage={ChromeProvider.PendingImage ?? "none"}";

			counts += "; " + IosProcessResources.Capture(out var nativeTrend);

			var sample = sampler.Sample();
			peakResident = Peak(peakResident, sample.ResidentMemoryBytes);
			peakManaged = Peak(peakManaged, sample.ManagedMemoryBytes);
			sampledAt = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
			recent[next] = $"{sampledAt} phase={phase} residentMiB={MiB(sample.ResidentMemoryBytes)} " +
				$"managedMiB={MiB(sample.ManagedMemoryBytes)} allocatedMiB={MiB(sample.TotalAllocatedBytes)} " +
				$"thermal={sample.ThermalState ?? "?"} " +
				$"gc={sample.Generation0Collections},{sample.Generation1Collections},{sample.Generation2Collections} {nativeTrend}";
			next = (next + 1) % Capacity;
			count = Math.Min(count + 1, Capacity);
		}
		catch (Exception error)
		{
			sampleFailures++;
			sampleError = error.GetType().Name;
			// Partial startup/destruction must not turn optional diagnostics into another failure.
		}
	}

	public void RecordMemoryWarning()
	{
		memoryWarnings++;
		pendingMemoryWarning = true;
	}

	public bool ObservePendingMemoryWarning()
	{
		if (!pendingMemoryWarning)
			return false;

		pendingMemoryWarning = false;
		Observe(force: true);
		return true;
	}

	public void CancelPendingMemoryWarning()
	{
		pendingMemoryWarning = false;
	}

	public IosFailureReport CaptureFailure(Exception error)
	{
		try { return CaptureReport(error); }
		catch { return emergencyReport; }
	}

	IosFailureReport CaptureReport(Exception error)
	{
		// Do not query the damaged world on failure; use the bounded recent snapshot.
		var samples = new System.Text.StringBuilder(8192);
		samples.AppendLine($"sessionPeakResident={Bytes(peakResident)}; sessionPeakManaged={Bytes(peakManaged)}; memoryWarnings={memoryWarnings}; sampleFailures={sampleFailures}; sampleError={sampleError ?? "none"}");
		for (var i = 0; i < count; i++)
			samples.AppendLine(recent[(next - 1 - i + Capacity) % Capacity]);
		return IosFailureReport.Capture(error, new IosFailureReportContext(
			Build: build, Device: device, System: system, Phase: phase, Map: map,
			Counts: counts + $"; faultLoadStage={IosLoadStageJournal.LatestStage}; faultChromePendingImage={ChromeProvider.PendingImage ?? "none"}; " +
				"faultNativeSampleUtc=" + DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture) + "; " + IosProcessResources.Capture(), MemorySamples: samples.ToString(), SampledAt: sampledAt));
	}

	static string MiB(long? value) => value.HasValue ? (value.Value / 1048576).ToString(CultureInfo.InvariantCulture) : "?";

	static long? Peak(long? previous, long? value) => value.HasValue ? Math.Max(previous ?? 0, value.Value) : previous;
	static string Bytes(long? value) => value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) + " bytes" : "unavailable";
}
