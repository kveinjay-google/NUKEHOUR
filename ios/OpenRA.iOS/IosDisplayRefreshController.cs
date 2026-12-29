using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using CoreAnimation;
using Foundation;
#if NET10_0_OR_GREATER
using ObjCRuntime;
#endif
using UIKit;
using OpenRA.Graphics;
using OpenRA.Support;
using OpenRA.Mods.RA2.Content;
using OpenRA.Mods.RA2.LoadScreens;

namespace OpenRA.iOS;

sealed class IosGraphicsUnavailableException : Exception
{
	public IosGraphicsUnavailableException(string message, Exception? inner = null)
		: base(message, inner) { }
}

sealed class IosDisplayRefreshController : IDisposable
{
	const double SamplingWindowSeconds = 2;
	const int MaximumPromotionRestarts = 2;
#if NET10_0_OR_GREATER
	sealed class SceneDisplayLinkTarget : NSObject
	{
		readonly Action onRefresh;

		public SceneDisplayLinkTarget(Action onRefresh)
		{
			this.onRefresh = onRefresh;
		}

		[Export("handleRefresh:")]
		public void HandleRefresh(CADisplayLink link) => onRefresh();
	}

	readonly SceneDisplayLinkTarget sceneDisplayLinkTarget;
#endif
	readonly Func<UIWindowScene> activeScene;
	UIScreen Screen => activeScene().Screen;
	UIScreen? linkScreen;
	nint linkMaximumFramesPerSecond;
	readonly bool detailedDiagnostics =
		Environment.GetEnvironmentVariable("OPENRA_IOS_REFRESH_DIAGNOSTICS") == "1";
	readonly bool idleProbe =
		Environment.GetEnvironmentVariable("OPENRA_IOS_REFRESH_IDLE_PROBE") == "1";
	Action? frameCallback;
	Action<Exception>? failureCallback;
	long gpuWaitStartedAt;
	long lastSnapshotEventPump;
	CADisplayLink? displayLink;
	long sampleStartedAt;
	long sampleCallbackWorkTicks;
	long maximumCallbackWorkTicks;
	int sampleCallbacks;
	int sampleCallbackWorkCount;
	int promotionRestarts;
	double lastReportedCadence = -1;
	bool paused;
	bool frameInProgress;
	bool pumpRunning;
	bool promotionRestartPending;
	readonly bool allowDueFrame = Environment.GetEnvironmentVariable("OPENRA_IOS_DUE_FRAME") != "0";
	NSTimer? dueTimer;
	World? dueWorld;
	int dueTick;
	int dueRender;
	int scheduled;
	int cancelled;
	int skipped;
	int busy;
	int ran;
	long dueWorkTicks;

	public IosDisplayRefreshController(Func<UIWindowScene> activeScene)
	{
		this.activeScene = activeScene;
#if NET10_0_OR_GREATER
		sceneDisplayLinkTarget = new SceneDisplayLinkTarget(OnDisplayRefresh);
#endif
	}

	public void RunGameInitialization(Action initialize)
	{
		// Loading screens present frames before the display link starts. SDL
		// must not dispatch UIKit lifecycle callbacks inside those frames.
		OpenRA_iOS_SetManagedDisplayLinkRunning(1);
		var previousRunner = BrandSplashLoadScreen.ImportWorkRunner;
		BrandSplashLoadScreen.ImportWorkRunner = (work, progress) => ResponsiveImportWork.Run(
			work, progress,
			() => NSRunLoop.Main.RunUntil(NSDate.FromTimeIntervalSinceNow(0.01)),
			() => activeScene()?.ActivationState == UISceneActivationState.ForegroundActive);
		try
		{
			initialize();
		}
		finally
		{
			BrandSplashLoadScreen.ImportWorkRunner = previousRunner;
			OpenRA_iOS_SetManagedDisplayLinkRunning(0);
		}
	}

	public void StartFramePump(Action callback, Action<Exception>? onFailure = null)
	{
		if (pumpRunning)
			throw new InvalidOperationException("The iOS display-link frame pump is already running.");

		frameCallback = callback;
		failureCallback = onFailure;
		pumpRunning = true;
		Game.ServiceSnapshotLoadEvents = ServiceSnapshotLoadEvents;
		paused = false;
		frameInProgress = false;
		sampleStartedAt = 0;
		sampleCallbackWorkTicks = 0;
		maximumCallbackWorkTicks = 0;
		sampleCallbacks = 0;
		sampleCallbackWorkCount = 0;
		scheduled = cancelled = skipped = busy = ran = 0;
		dueWorkTicks = 0;
		promotionRestarts = 0;
		lastReportedCadence = -1;
		promotionRestartPending = false;
		try
		{
			CreateDisplayLink();
		}
		catch
		{
			StopFramePump();
			throw;
		}

		WriteDiagnostic($"OpenRA iOS display refresh: requested up to {Screen.MaximumFramesPerSecond} Hz " +
			$"through the UIKit display link; low power mode " +
			$"{(NSProcessInfo.ProcessInfo.LowPowerModeEnabled ? "enabled" : "disabled")}.");
	}

	static void WriteDiagnostic(string message)
	{
		Console.WriteLine(message);
		Log.Write("graphics", message);
	}

	public void StopFramePump()
	{
		CancelDueFrame();
		displayLink?.Invalidate();
		displayLink?.Dispose();
		displayLink = null;

		pumpRunning = false;
		Game.ServiceSnapshotLoadEvents = null;
		frameCallback = null;
		failureCallback = null;
		paused = false;
		promotionRestartPending = false;
	}

	public void Pause()
	{
		CancelDueFrame();
		paused = true;
		displayLink?.Invalidate();
		displayLink?.Dispose();
		displayLink = null;
		gpuWaitStartedAt = 0;
	}

	public void Resume()
	{
		if (!pumpRunning || !paused)
			return;

		paused = false;
		sampleStartedAt = 0;
		sampleCallbacks = 0;
		sampleCallbackWorkTicks = 0;
		maximumCallbackWorkTicks = 0;
		sampleCallbackWorkCount = 0;
		scheduled = cancelled = skipped = busy = ran = 0;
		dueWorkTicks = 0;
		promotionRestarts = 0;
		lastReportedCadence = -1;
		gpuWaitStartedAt = 0;
		CreateDisplayLink();
		Console.WriteLine("OpenRA iOS lifecycle: recreated foreground frame pump.");
	}

	void ServiceSnapshotLoadEvents()
	{
		// The display-link reentrancy guard keeps simulation and rendering out of
		// the partially restored world while UIKit acknowledges lifecycle events.
		if (!frameInProgress || !pumpRunning)
			return;
		var now = Stopwatch.GetTimestamp();
		if (now - lastSnapshotEventPump < Stopwatch.Frequency / 4)
			return;
		lastSnapshotEventPump = now;
		NSRunLoop.Main.RunUntil(NSDate.FromTimeIntervalSinceNow(0.001));
	}

	void OnDisplayRefresh()
	{
		if (paused || !pumpRunning || frameInProgress ||
			activeScene().ActivationState != UISceneActivationState.ForegroundActive)
			return;

		if (Screen.Handle != linkScreen?.Handle || Screen.MaximumFramesPerSecond != linkMaximumFramesPerSecond)
		{
			Pause();
			Resume();
			return;
		}

		TrackCadence();
		CancelDueFrame();
		if (!idleProbe)
			RunFrame(false);
	}

	static bool PowerAllowsWake() => !NSProcessInfo.ProcessInfo.LowPowerModeEnabled &&
		NSProcessInfo.ProcessInfo.ThermalState is NSProcessInfoThermalState.Nominal or NSProcessInfoThermalState.Fair;

	void CancelDueFrame()
	{
		if (dueTimer == null)
			return;

		cancelled++;
		var timer = dueTimer;
		dueTimer = null;
		dueWorld = null;
		timer.Invalidate();
		timer.Dispose();
	}

	void OnDueFrame(NSTimer timer)
	{
		if (timer != dueTimer)
			return;

		var world = dueWorld;
		dueTimer = null;
		dueWorld = null;
		timer.Dispose();
		if (paused || !pumpRunning || frameInProgress || world == null ||
			activeScene().ActivationState != UISceneActivationState.ForegroundActive ||
			Screen.Handle != linkScreen?.Handle || Screen.MaximumFramesPerSecond != linkMaximumFramesPerSecond ||
			!Game.IsExternalFrameDue(world, dueTick, dueRender) || !PowerAllowsWake())
		{
			skipped++;
			return;
		}

		RunFrame(true);
	}

	void RunFrame(bool extra)
	{
		var callbackStartedAt = Stopwatch.GetTimestamp();
		frameInProgress = true;
		try
		{
			// Each backend owns its GPU completion and readiness contract.
			var nativeMetal = Game.Renderer?.GraphicsBackend == GraphicsBackend.Metal;
			var ready = nativeMetal ? (Game.Renderer.IsExternalFrameReady ? 1 : 0) :
				OpenRA_iOS_MetalFrameReady();
			if (ready < 0)
				throw new IosGraphicsUnavailableException("The iOS GPU reported a failed frame after presentation.");
			if (ready == 0)
			{
				if (extra)
				{
					busy++;
					return;
				}

				if (gpuWaitStartedAt == 0)
					gpuWaitStartedAt = Stopwatch.GetTimestamp();
				if ((Stopwatch.GetTimestamp() - gpuWaitStartedAt) / (double)Stopwatch.Frequency > 5)
					throw new IosGraphicsUnavailableException("The iOS GPU did not resume within five foreground seconds.",
						new TimeoutException());
				return;
			}

			gpuWaitStartedAt = 0;
			// SDL_PollEvent calls UIKit_PumpEvents. Mark this as an animation
			// callback so SDL drains its queues without recursively entering the
			// UIKit run loop and dispatching this display link a second time.
			OpenRA_iOS_SetManagedDisplayLinkRunning(1);
			if (!nativeMetal)
				OpenRA_iOS_RestoreCurrentContext();
			var world = !extra && allowDueFrame && linkMaximumFramesPerSecond == 60 ? Game.DueFrameWorld : null;
			var tick = world?.WorldTick ?? 0;
			var render = Game.RenderFrame;
			var link = displayLink;
			frameCallback?.Invoke();

			// Never loop or chain timers. Give input, lifecycle and the real display
			// link priority. A new refresh cancels a wake that has not fired yet.
			if (extra)
				ran++;
			else if (world != null && pumpRunning && !paused && link == displayLink &&
				DisplayLinkRenderPolicy.IsHeavyRefresh((Stopwatch.GetTimestamp() - callbackStartedAt) * 1000d / Stopwatch.Frequency) &&
				Game.IsExternalFrameDue(world, unchecked(tick + 1), unchecked(render + 1)) && PowerAllowsWake() &&
				activeScene().ActivationState == UISceneActivationState.ForegroundActive)
			{
				dueWorld = world;
				dueTick = world.WorldTick;
				dueRender = Game.RenderFrame;
				dueTimer = NSTimer.CreateTimer(0.001, OnDueFrame);
				NSRunLoop.Main.AddTimer(dueTimer, NSRunLoopMode.Common);
				scheduled++;
			}
		}
		catch (Exception error)
		{
			var handler = failureCallback;
			StopFramePump();
			if (handler == null)
				throw;
			handler(error);
		}
		finally
		{
			OpenRA_iOS_SetManagedDisplayLinkRunning(0);
			if (detailedDiagnostics)
			{
				var callbackWorkTicks = Stopwatch.GetTimestamp() - callbackStartedAt;
				if (extra)
					dueWorkTicks += callbackWorkTicks;
				else
				{
					sampleCallbackWorkTicks += callbackWorkTicks;
					maximumCallbackWorkTicks = Math.Max(maximumCallbackWorkTicks, callbackWorkTicks);
					sampleCallbackWorkCount++;
				}
			}

			frameInProgress = false;
		}
	}

	void CreateDisplayLink()
	{
#if NET10_0_OR_GREATER
		if (OperatingSystem.IsIOSVersionAtLeast(27))
			displayLink = activeScene().CreateDisplayLink(sceneDisplayLinkTarget, new Selector("handleRefresh:"));
#endif
		displayLink ??= CADisplayLink.Create(OnDisplayRefresh);
		linkScreen = Screen;
		linkMaximumFramesPerSecond = linkScreen.MaximumFramesPerSecond;
		OpenRA_iOS_SetMaximumFramesPerSecond(linkMaximumFramesPerSecond);
		var maximumFramesPerSecond = Math.Max(1, linkMaximumFramesPerSecond);
		if (UIDevice.CurrentDevice.CheckSystemVersion(15, 0))
		{
			var minimumFramesPerSecond = maximumFramesPerSecond > 60 ?
				Math.Max(60, maximumFramesPerSecond * 2 / 3) : maximumFramesPerSecond;
			displayLink.PreferredFrameRateRange = CAFrameRateRange.Create(
				minimumFramesPerSecond, maximumFramesPerSecond, maximumFramesPerSecond);
		}
		else
			displayLink.PreferredFramesPerSecond = maximumFramesPerSecond;

		displayLink.Paused = paused;
		displayLink.AddToRunLoop(NSRunLoop.Main, NSRunLoopMode.Common);
	}

	void TrackCadence()
	{
		var now = Stopwatch.GetTimestamp();
		if (sampleStartedAt == 0)
		{
			sampleStartedAt = now;
			sampleCallbacks = 0;
			return;
		}

		sampleCallbacks++;
		var elapsed = (double)(now - sampleStartedAt) / Stopwatch.Frequency;
		if (elapsed < SamplingWindowSeconds)
			return;

		var measuredCadence = sampleCallbacks / elapsed;
		if (detailedDiagnostics || lastReportedCadence < 0 ||
			Math.Abs(measuredCadence - lastReportedCadence) >= 5)
		{
			var callbackWork = string.Empty;
			if (detailedDiagnostics && sampleCallbackWorkCount > 0)
			{
				var averageMilliseconds = sampleCallbackWorkTicks * 1000d /
					(Stopwatch.Frequency * sampleCallbackWorkCount);
				var maximumMilliseconds = maximumCallbackWorkTicks * 1000d / Stopwatch.Frequency;
				callbackWork = $"; callback work avg {averageMilliseconds:0.00} ms, " +
					$"max {maximumMilliseconds:0.00} ms";
			}

			WriteDiagnostic($"OpenRA iOS display refresh: measured {measuredCadence:0.0} Hz " +
				$"(screen maximum {Screen.MaximumFramesPerSecond} Hz){callbackWork}.");
			if (detailedDiagnostics)
				WriteDiagnostic($"OpenRA iOS due frame: enabled={(allowDueFrame ? 1 : 0)} scheduled={scheduled} " +
					$"cancelled={cancelled} skipped={skipped} busy={busy} ran={ran} work={dueWorkTicks * 1000d / Stopwatch.Frequency:0.00} ms.");
			lastReportedCadence = measuredCadence;
		}

		if (Screen.MaximumFramesPerSecond > 60 && measuredCadence < 70 &&
			!NSProcessInfo.ProcessInfo.LowPowerModeEnabled)
			RestartDisplayLinkAfterMissedCadence();

		sampleStartedAt = now;
		sampleCallbacks = 0;
		sampleCallbackWorkTicks = 0;
		maximumCallbackWorkTicks = 0;
		sampleCallbackWorkCount = 0;
		scheduled = cancelled = skipped = busy = ran = 0;
		dueWorkTicks = 0;
	}

	void RestartDisplayLinkAfterMissedCadence()
	{
		if (!pumpRunning || promotionRestartPending ||
			promotionRestarts >= MaximumPromotionRestarts)
			return;

		// A multi-second map load can make ProMotion demote the original display
		// link to 60 Hz. Recreate it after the current callback returns so UIKit
		// re-evaluates the explicit 80-120 Hz range against normal frame work.
		promotionRestartPending = true;
		UIApplication.SharedApplication.BeginInvokeOnMainThread(() =>
		{
			promotionRestartPending = false;
			if (!pumpRunning || paused)
				return;

			displayLink?.Invalidate();
			displayLink?.Dispose();
			displayLink = null;
			CreateDisplayLink();

			promotionRestarts++;
			WriteDiagnostic($"OpenRA iOS display refresh: restarted the display link " +
				$"after a 60 Hz demotion (attempt {promotionRestarts}/{MaximumPromotionRestarts}).");
		});
	}

	[DllImport("__Internal")]
	static extern int OpenRA_iOS_MetalFrameReady();

	[DllImport("__Internal")]
	static extern void OpenRA_iOS_RestoreCurrentContext();

	[DllImport("__Internal")]
	static extern void OpenRA_iOS_SetManagedDisplayLinkRunning(int running);

	[DllImport("__Internal")]
	static extern void OpenRA_iOS_SetMaximumFramesPerSecond(nint maximumFramesPerSecond);

	public void Dispose()
	{
		StopFramePump();
#if NET10_0_OR_GREATER
		sceneDisplayLinkTarget.Dispose();
#endif
	}
}
