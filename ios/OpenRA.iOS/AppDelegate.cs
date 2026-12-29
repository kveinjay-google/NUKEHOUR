using Foundation;
using AVFoundation;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using OpenRA;
using OpenRA.Mods.Cnc.FileSystem;
using OpenRA.Mods.Common.FileSystem;
using OpenRA.Mods.RA2.Content;
using OpenRA.Network;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Support;
using UIKit;

namespace OpenRA.iOS;

[Register("AppDelegate")]
public sealed class AppDelegate : UIApplicationDelegate
{
    internal UIWindow? GameLauncherWindow { get; private set; }
	UIWindow? gameWindow;
	long nextLandscapeRequest;
	OpenRA.Primitives.Size lastGamePointSize;
	float gameUiScale;
	IosContentImportCoordinator? contentImportCoordinator;
	UnhandledExceptionEventHandler? unhandledExceptionHandler;
	IosDisplayRefreshController? displayRefreshController;
	IosFailureDiagnostics? failureDiagnostics;
	IosMouseConnectionMonitor? mouseMonitor;
	IosBackgroundTaskLease? localSessionBackgroundTask;
	Action? startGameOnActivation;

	Task PresentSaveShare(string path)
	{
		var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		BeginInvokeOnMainThread(() =>
		{
			try
			{
				var presenter = gameWindow?.RootViewController;
				if (presenter?.View?.Window == null || presenter.PresentedViewController != null ||
					gameWindow?.WindowScene?.ActivationState != UISceneActivationState.ForegroundActive)
					throw new InvalidOperationException("Game window unavailable for sharing.");

				var sheet = new UIActivityViewController(new NSObject[] { NSUrl.FromFilename(path) }, null);
				if (sheet.PopoverPresentationController is { } popover)
				{
					popover.SourceView = presenter.View;
					var bounds = presenter.View.Bounds;
					popover.SourceRect = new CoreGraphics.CGRect(bounds.GetMidX(), bounds.GetMidY(), 1, 1);
					popover.PermittedArrowDirections = 0;
				}

				sheet.CompletionWithItemsHandler = (_, _, _, error) =>
				{
					if (error == null)
						completion.TrySetResult(true); // Includes dismissing the sheet without sharing.
					else
						completion.TrySetException(new IOException(error.LocalizedDescription));
				};
				presenter.PresentViewController(sheet, true, null);
			}
			catch (Exception e)
			{
				completion.TrySetException(e);
			}
		});
		return completion.Task;
	}

    internal UIWindow ConnectGameScene(UIWindowScene scene)
    {
		if (GameLauncherWindow is { } existing)
		{
			if (existing.WindowScene != scene)
				existing.WindowScene = scene;
			SynchronizeGameWindowGeometry(existing);
			if (gameWindow != null)
			{
				if (gameWindow.WindowScene != scene)
					gameWindow.WindowScene = scene;
				SynchronizeGameWindowGeometry(gameWindow);
			}
			var foregroundWindow = gameWindow ?? existing;
			if (!foregroundWindow.IsKeyWindow)
				foregroundWindow.MakeKeyAndVisible();

			nextLandscapeRequest = 0;
			EnsureGameWindowLandscape();
			return existing;
		}

		var application = UIApplication.SharedApplication;
		// RTS sessions and device audits can run for a long time without touch input.
		// Keep the display active so iOS does not suspend the simulation mid-session.
		application.IdleTimerDisabled = true;
		Platform.OverrideHostPlatform(PlatformType.iOS);
		GameSaveBrowserLogic.PresentSaveShare = PresentSaveShare;
		mouseMonitor = new IosMouseConnectionMonitor();
		IosLoadStageJournal.ResourceSampler = IosProcessResources.Capture;
		IosMemoryPolicy.PhysicalMemoryBytes = 0;
		try { IosMemoryPolicy.PhysicalMemoryBytes = NSProcessInfo.ProcessInfo.PhysicalMemory; }
		catch (Exception error) { Console.WriteLine("Physical memory probe unavailable: " + error.GetType().Name); }
		// Native importer art loads before the engine reads graphics settings.
		IosMemoryPolicy.StartSession(true, IosMemoryMode.Automatic);
		Console.WriteLine($"Launcher memory: physicalBytes={IosMemoryPolicy.PhysicalMemoryBytes}; automaticLow={IosMemoryPolicy.Current.LowMemory}");
		RankedCredentialStoreFactory.RegisterPlatformFactory(() => new IosRankedCredentialStore());
		AppDomain.CurrentDomain.SetData(ModMetadata.HostProductVersionKey, IosProductVersion.DisplayVersion);
		var supportPath = Path.Combine(
			Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "OpenRA");
		Directory.CreateDirectory(supportPath);
		var nativeLanguage = IosNativeLanguage.Resolve(Path.Combine(supportPath, "settings.yaml"));
		var nativeStrings = IosNativeStrings.ForLanguage(nativeLanguage.EffectiveLanguage);
		failureDiagnostics = new IosFailureDiagnostics();
		failureDiagnostics.Observe(force: true);
		RegisterUnhandledExceptionHandler(supportPath);
		RuntimeResourceSampler.ThermalStateProvider =
			() => NSProcessInfo.ProcessInfo.ThermalState.ToString();
		GeneratedAotObjectRegistryRegistration.RegisterAll();
		var audioSession = AVAudioSession.SharedInstance();
		audioSession.SetCategory(AVAudioSessionCategory.Playback, AVAudioSessionCategoryOptions.MixWithOthers);
		audioSession.SetActive(true);

        var rootViewController = new ViewController(nativeStrings);
        GameLauncherWindow = new UIWindow(scene)
        {
            RootViewController = rootViewController
		};
		GameLauncherWindow.MakeKeyAndVisible();
		var refreshController = new IosDisplayRefreshController(() => GameLauncherWindow.WindowScene ?? scene);
		displayRefreshController = refreshController;

        var bundlePath = NSBundle.MainBundle.ResourcePath;
        if (string.IsNullOrEmpty(bundlePath))
            throw new InvalidOperationException("OpenRA iOS bundle resource path is unavailable.");

		HangDiagnostics.Start(supportPath);
		HangDiagnostics.Resume();
		IosMetricKitDiagnostics.Start(supportPath);
		NearbyGameNetworking.InstallService(new OpenRA.Platforms.Default.IosNearbyGameService());

        Game.PlatformFactoryOverride = _ => new OpenRA.Platforms.Default.IosPlatform();
        ObjectCreator.LoaderFactoryOverride = format => format switch
        {
            "Mix" => new MixLoader(),
            "AudioBag" => new AudioBagLoader(),
            "ContentInstallerFileSystem" => new IosContentFileSystemLoader(),
            _ => null
        };
		void HandleGameFailure(Exception e)
		{
			displayRefreshController?.StopFramePump();
			HangDiagnostics.RecordSession("game-failure");
			// Preserve the original failure and recent match state before cleanup destroys it.
			var report = failureDiagnostics.CaptureFailure(e);
			failureDiagnostics.CancelPendingMemoryWarning();
			report.TryPersist(Path.Combine(supportPath, "Diagnostics", "Failures"), out _);
			// Snapshot logs before cleanup/restart can overwrite the fault's evidence.
			var logsFlushed = false;
			try { logsFlushed = Log.TryFlush(); } catch { }
			IosFailureArchive.TryPersist(report, supportPath, out _, logsFlushed);
			try
			{
				// A stuck GPU must not be synchronously drained again by renderer
				// disposal. Leave it quiescent and show UIKit's recovery/error view.
				if (e is not IosGraphicsUnavailableException)
					Game.AbortExternalLoop();
			}
			catch (Exception cleanupError)
			{
				try { Console.WriteLine($"OpenRA iOS external loop cleanup failed: {cleanupError}"); } catch { }
			}

			try { Console.WriteLine($"OpenRA iOS failed: {e}"); } catch { }
			try { ExceptionHandler.HandleFatalError(e); } catch { }
			try { IosSmokeTestJournal.RecordFailure(e); } catch { }
			GameLauncherWindow.MakeKeyAndVisible();
			rootViewController.ShowFailure(report);
		}

		// Initialize on the UIKit thread so SDL creates and owns its OpenGL context
		// there, then return to the run loop. The system CADisplayLink restores SDL's
		// EAGL context before advancing each non-blocking engine frame.
		void StartGame()
		{
			// The import UI can finish dismissing after the scene loses focus.
			// Create SDL's window and drawable only once the scene is active.
			if (GameLauncherWindow.WindowScene?.ActivationState != UISceneActivationState.ForegroundActive)
			{
				startGameOnActivation = StartGame;
				return;
			}

			failureDiagnostics.CancelPendingMemoryWarning();
			try
			{
				// Every build loads its menu world from writable storage, including
				// personal installations with no map cache yet.
				ReleaseEditionPolicy.Configure(NSBundle.MainBundle.BundleIdentifier ?? "",
					NSBundle.MainBundle.ObjectForInfoDictionary("NukeHourRestrictedModes") is NSNumber restricted && restricted.BoolValue,
					NSBundle.MainBundle.ObjectForInfoDictionary("CFBundleVersion")?.ToString());
				RuntimeShellmapInstaller.EnsureInstalled(supportPath);
				IosLaunchPreflight.EnsureComplete(bundlePath);
				var sceneSize = rootViewController.View!.Bounds.Size;
				var width = Math.Max(1, (int)Math.Round(sceneSize.Width));
				var height = Math.Max(1, (int)Math.Round(sceneSize.Height));
				var display = IosDisplayLayout.ForScene(width, height);
				gameUiScale = display.UiScale;
				lastGamePointSize = default;
				var launchArguments = new List<string>
				{
					$"Engine.EngineDir={bundlePath}",
					$"Engine.SupportDir={supportPath}",
					$"Engine.SystemLanguage={nativeLanguage.SystemLanguageTag}",
					$"Engine.LaunchPath={NSBundle.MainBundle.ExecutablePath}",
					"Game.Mod=ra2",
					"Game.EnableRanked=true",
					"Game.RankedLobbyUrl=https://lobby.superaitest.com/",
					"Game.RankedRegion=cn-hangzhou",
					"Game.UseClassicMouseStyle=true",
					"Graphics.Mode=Fullscreen",
					// Migrate the half-resolution value saved by early ProMotion builds.
					// Shroud tile corners must be rasterized before the final scene is scaled.
					"Graphics.WorldDownscaleFactor=1",
					$"Graphics.FullscreenSize={display.Width},{display.Height}",
					$"Graphics.UIScale={display.UiScale.ToString("0.####", CultureInfo.InvariantCulture)}"
				};
#if PUBLIC_CLEAN
				launchArguments.Add($"Engine.ModSearchPaths={bundlePath}/mods");
				launchArguments.Add("Engine.PublicClean=true");
				launchArguments.Add("Game.AllowDownloading=false");
#else
				launchArguments.Add(Game.UseClassicYuri
					? $"Engine.ModSearchPaths={bundlePath}/mods"
					: $"Engine.ModSearchPaths={bundlePath}/mods,{supportPath}/mods");
#endif
				var skirmishTarget = Environment.GetEnvironmentVariable("OPENRA_IOS_AUTOTEST_SKIRMISH");
				var skirmishArgument = IosDevelopmentLaunch.BuildSkirmishArgument(skirmishTarget);
				if (skirmishArgument != null)
				{
					launchArguments.Add(skirmishArgument);
					Console.WriteLine($"OpenRA iOS automatic skirmish target: {skirmishTarget}");
				}

				var saveTarget = Environment.GetEnvironmentVariable("OPENRA_IOS_AUTOTEST_SAVE");
				if (!string.IsNullOrWhiteSpace(saveTarget) && Path.GetFileName(saveTarget) == saveTarget &&
					saveTarget.EndsWith(".orasav", StringComparison.OrdinalIgnoreCase))
					launchArguments.Add($"Game.LaunchInto=loadsave {saveTarget}");

				var benchmarkPrefix = Environment.GetEnvironmentVariable("OPENRA_IOS_PERF_PREFIX");
				if (!string.IsNullOrWhiteSpace(benchmarkPrefix))
					launchArguments.Add($"Launch.Benchmark={benchmarkPrefix}");

				Console.WriteLine($"OpenRA iOS scene: {display.Width}x{display.Height} points; " +
					$"adaptive UI: {display.EffectiveWidth}x{display.EffectiveHeight} at {display.UiScale:0.###}x");
				AotPreserve.Touch();
				var windowsBeforeGame = GameLauncherWindow.WindowScene?.Windows ?? Array.Empty<UIWindow>();
				refreshController.RunGameInitialization(() => Game.InitializeForExternalLoop(launchArguments.ToArray()));
				var newWindows = GameLauncherWindow.WindowScene?.Windows.Where(
					window => !windowsBeforeGame.Contains(window)).ToArray() ?? Array.Empty<UIWindow>();
				gameWindow = newWindows.FirstOrDefault(window => window.IsKeyWindow)
					?? newWindows.FirstOrDefault(window => !window.Hidden && window.WindowLevel == UIWindowLevel.Normal);
				EnsureGameWindowLandscape();
				Console.WriteLine($"iOS memory profile: requested={IosMemoryPolicy.Current.Mode}; low={IosMemoryPolicy.Current.LowMemory}; physicalBytes={IosMemoryPolicy.PhysicalMemoryBytes}");
				failureDiagnostics.Observe(force: true);
#if DEBUG
				// Deterministic simulator smoke hook: exercises the same main-thread handler
				// as UIKit without exhausting the host or claiming a physical RAM limit.
				var warningFrame = int.TryParse(Environment.GetEnvironmentVariable("OPENRA_IOS_TEST_MEMORY_WARNING_FRAME"), out var testFrame)
					? Math.Clamp(testFrame, 0, 10000) : 0;
#endif
				var initialRenderFrame = Game.RenderFrame;
				var awaitingFirstFrame = true;
				var saveSoak = IosSaveSoak.Create();
				var skirmishCapture = IosSkirmishCapture.Create(NSBundle.MainBundle.BundleIdentifier);
				displayRefreshController?.StartFramePump(() =>
				{
					try
					{
#if DEBUG
						if (warningFrame > 0 && --warningFrame == 0)
						{
							Console.WriteLine("iOS memory smoke: injecting delegate memory warning on main thread.");
							ReceiveMemoryWarning(application);
						}
#endif
						if (!PublishGameMetrics())
							return;
						if (!Game.RunExternalLoopFrame())
							displayRefreshController?.StopFramePump();
						else if (!failureDiagnostics.ObservePendingMemoryWarning())
							failureDiagnostics.Observe();
						else
							IosLoadStageJournal.Record("memory-warning");

						saveSoak?.Tick();
						if (skirmishCapture?.FinishedAfterFrame() == true)
							skirmishCapture = null;

						if (awaitingFirstFrame && Game.RenderFrame != initialRenderFrame)
						{
							awaitingFirstFrame = false;
							rootViewController.DismissGameLaunchCover(rendered: true);
						}
					}
					catch (Exception e)
					{
						HandleGameFailure(e);
					}
				}, HandleGameFailure);
			}
			catch (Exception e)
			{
				HandleGameFailure(e);
			}
		}

		rootViewController.StartInLandscape(() =>
		{
			Game.OpenMouseSettings = () => rootViewController.BeginInvokeOnMainThread(() =>
			{
				UIViewController presenter = rootViewController;
				while (presenter.PresentedViewController != null) presenter = presenter.PresentedViewController;
				presenter.PresentViewController(new IosMouseSettingsViewController { ModalPresentationStyle = UIModalPresentationStyle.FullScreen }, true, null);
			});
			Game.OpenSpecialThanks = () =>
				rootViewController.BeginInvokeOnMainThread(rootViewController.ShowAcknowledgements);
			Game.OpenSupportPage = () =>
				rootViewController.BeginInvokeOnMainThread(rootViewController.OpenSupportPage);
			Game.OpenRecommendedProject = url =>
				rootViewController.BeginInvokeOnMainThread(() => rootViewController.OpenRecommendedProject(url));
			Game.OpenSupportersPage = () =>
				rootViewController.BeginInvokeOnMainThread(rootViewController.OpenSupportersPage);
			contentImportCoordinator = new IosContentImportCoordinator(
				rootViewController, supportPath, StartGame, nativeStrings);
			Game.OpenContentManagement = () =>
				rootViewController.BeginInvokeOnMainThread(contentImportCoordinator.OpenManager);
			// Both builds select their content before the engine or save importer runs.
			contentImportCoordinator.Start();
		});

        return GameLauncherWindow;
    }

	static void SynchronizeGameWindowGeometry(UIWindow? window)
	{
		if (window?.WindowScene is not { } scene)
			return;

		var frame = scene.CoordinateSpace.Bounds;
		if (frame.Width > 0 && frame.Height > 0 && window.Frame != frame)
		{
			window.Frame = frame;
			window.LayoutIfNeeded();
			window.RootViewController?.View?.LayoutIfNeeded();
		}
	}

	bool EnsureGameWindowLandscape()
	{
		if (gameWindow?.WindowScene is not { } scene ||
			UIDevice.CurrentDevice.UserInterfaceIdiom != UIUserInterfaceIdiom.Phone)
			return true;

		var bounds = scene.CoordinateSpace.Bounds;
		var renderView = gameWindow.RootViewController?.View;
		// SDL may still have the old UIScreen frame after the scene has rotated.
		// Only resize its full-window root view once UIKit has finished transforming it.
		if (bounds.Width > bounds.Height && gameWindow.Bounds.Size == bounds.Size &&
			renderView?.Superview is { } host && renderView.Window == gameWindow &&
			host.Bounds.Size == bounds.Size && renderView.Transform.IsIdentity &&
			renderView.Frame != host.Bounds)
		{
			renderView.Frame = host.Bounds;
			renderView.SetNeedsLayout();
			renderView.LayoutIfNeeded();
		}

		var viewBounds = renderView?.Bounds;
		if (bounds.Width >= bounds.Height && !(viewBounds is { } view && view.Width < view.Height))
		{
			nextLandscapeRequest = 0;
			return true;
		}

		// UIKit settles rotation asynchronously. Retry if the scene became key
		// during a transition and UIKit deferred or rejected the first request.
		var now = Environment.TickCount64;
		if (scene.ActivationState == UISceneActivationState.ForegroundActive && now >= nextLandscapeRequest)
		{
			nextLandscapeRequest = now + 2000;
			Console.WriteLine($"OpenRA requesting landscape: scene={bounds.Size}, view={viewBounds?.Size}");
			if (OperatingSystem.IsIOSVersionAtLeast(16))
			{
				gameWindow.RootViewController?.SetNeedsUpdateOfSupportedInterfaceOrientations();
				scene.RequestGeometryUpdate(new UIWindowSceneGeometryPreferencesIOS(UIInterfaceOrientationMask.Landscape),
					error => Console.WriteLine($"OpenRA landscape request failed: {error.LocalizedDescription}"));
			}
			else
				UIViewController.AttemptRotationToDeviceOrientation();
		}
		return false;
	}

	bool PublishGameMetrics()
	{
		SynchronizeGameWindowGeometry(gameWindow);
		if (!EnsureGameWindowLandscape())
			return false;
		if (gameWindow?.RootViewController?.View is not { } view)
			return true;

		var bounds = view.Bounds;
		if (bounds.Width <= 0 || bounds.Height <= 0)
			return false;
		var size = new OpenRA.Primitives.Size(
			Math.Max(1, (int)Math.Round(bounds.Width)), Math.Max(1, (int)Math.Round(bounds.Height)));
		var insets = view.SafeAreaInsets;
		// A camera cutout can be present on any supported iPhone. Only the
		// dynamic scene scale, below, depends on the newer OS version.
		var isPhone = UIDevice.CurrentDevice.UserInterfaceIdiom == UIUserInterfaceIdiom.Phone;
		IosScreenMetrics.Publish(size,
			new IosSafeAreaInsets(insets.Left, insets.Top, insets.Right, insets.Bottom), respectSafeArea: isPhone);

		if (size == lastGamePointSize)
			return true;

		lastGamePointSize = size;
		Log.Write("graphics", $"iOS scene geometry: view={size.Width}x{size.Height} points, " +
			$"safe area={insets.Left:0.##},{insets.Top:0.##},{insets.Right:0.##},{insets.Bottom:0.##}.");
		if (!isPhone || !OperatingSystem.IsIOSVersionAtLeast(27, 1))
			return true;

		var scale = IosDisplayLayout.ForScene(size.Width, size.Height).UiScale;
		if (scale != gameUiScale)
		{
			Game.Renderer.SetUIScale(scale);
			gameUiScale = scale;
		}
		return true;
	}

	void RegisterUnhandledExceptionHandler(string supportPath)
	{
		if (unhandledExceptionHandler != null)
			return;

		unhandledExceptionHandler = (sender, args) =>
		{
			HangDiagnostics.RecordSession(args.IsTerminating ? "unhandled-terminating" : "unhandled");
			try
			{
				if (args.ExceptionObject is Exception error && failureDiagnostics != null)
					failureDiagnostics.CaptureFailure(error).TryPersist(Path.Combine(supportPath, "Diagnostics", "Failures"), out _);
			}
			catch { }
			try { ExceptionHandler.HandleFatalError(args.ExceptionObject, supportPath); } catch { }
		};
		AppDomain.CurrentDomain.UnhandledException += unhandledExceptionHandler;
	}

	void UnregisterUnhandledExceptionHandler()
	{
		if (unhandledExceptionHandler == null)
			return;

		AppDomain.CurrentDomain.UnhandledException -= unhandledExceptionHandler;
		unhandledExceptionHandler = null;
	}

	public override void ReceiveMemoryWarning(UIApplication application)
	{
		IosMemoryPolicy.Current.RecordMemoryWarning();
		Console.WriteLine("iOS memory warning: optional menu video disabled for this session; live shared textures retained.");
		failureDiagnostics?.RecordMemoryWarning();
		// UIApplicationDelegate is a protocol model: its generated base callback
		// throws You_Should_Not_Call_base_In_This_Method. Do not call it.
	}

	internal void SceneWillResignActive(UIApplication application)
	{
		Game.NotifyLocalSessionInactive();
		contentImportCoordinator?.BackgroundDemo();
		// Stop GPU submissions before UIKit backgrounds or locks the drawable.
		displayRefreshController?.Pause();
		HangDiagnostics.Pause();
		HangDiagnostics.RecordSession("inactive");
	}

	internal void SceneDidEnterBackground(UIApplication application)
	{
		Game.NotifyApplicationBackgrounded();
		Game.NotifyLocalSessionInactive();
		if (Game.HasActiveLocalSession)
		{
			// A finite grace period lets already queued local transport work drain.
			// The display pump stays paused; this never runs the simulation or GPU
			// in the background and never grants permanent background execution.
			localSessionBackgroundTask ??= new IosBackgroundTaskLease(UIApplication.BackgroundTaskInvalid,
				expired => application.BeginBackgroundTask("Preserve local game", expired),
				application.EndBackgroundTask,
				() => Log.Write("client", $"[{DateTime.UtcNow:O}] Local session background allowance expired; retaining suspended world for foreground recovery."));
			localSessionBackgroundTask.Begin();
		}
		contentImportCoordinator?.BackgroundDemo();
		displayRefreshController?.Pause();
		HangDiagnostics.Pause();
		NearbyGameNetworking.Suspend();
		HangDiagnostics.RecordSession("background");
	}

	internal void SceneDidBecomeActive(UIApplication application)
	{
		HangDiagnostics.RecordSession("active");
		localSessionBackgroundTask?.End();
		Game.NotifyLocalSessionActivated();
		Game.NotifyApplicationForegrounded();
		mouseMonitor?.Refresh();
		contentImportCoordinator?.ForegroundDemo();
		displayRefreshController?.Resume();
		HangDiagnostics.Resume();
		NearbyGameNetworking.Resume();
		var pendingStart = startGameOnActivation;
		startGameOnActivation = null;
		pendingStart?.Invoke();
	}

	public override void WillTerminate(UIApplication application)
	{
		HangDiagnostics.RecordSession("will-terminate");
		localSessionBackgroundTask?.End();
		mouseMonitor?.Dispose();
		Game.OpenMouseSettings = () => { };
		contentImportCoordinator?.StopDemo();
		contentImportCoordinator?.StopComputerImport();
		Game.OpenContentManagement = () => { };
		Game.OpenSpecialThanks = () => { };
		Game.OpenSupportPage = () => { };
		Game.OpenSupportersPage = () => { };
		Game.OpenRecommendedProject = _ => { };
		displayRefreshController?.Dispose();
		displayRefreshController = null;
		NearbyGameNetworking.Shutdown();
		IosMetricKitDiagnostics.Stop();
		UnregisterUnhandledExceptionHandler();
	}
}
