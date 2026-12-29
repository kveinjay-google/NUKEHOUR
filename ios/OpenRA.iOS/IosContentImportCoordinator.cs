using OpenRA.Mods.RA2.Content;
using Foundation;
using UIKit;

namespace OpenRA.iOS;

public enum IosContentImportState
{
	Checking,
	NeedsBase,
	NeedsMaps,
	MapsPending,
	Importing,
	NeedsYuriOptional,
	Ready,
	DemoReady,
	Error,
}

public sealed record IosContentWizardModel(
	IosContentImportState State,
	string Title,
	string Message,
	RetailContentStatus? Status,
	GameProfile? DemoProfile = null)
{
	public string? SupportPath { get; init; }
	public RetailImportResult? ImportResult { get; init; }
	public Action<bool>? SelectClassicYuri { get; init; }
}

public sealed partial class IosContentImportCoordinator
{
	readonly ViewController viewController;
	readonly string supportPath;
	readonly string contentRoot;
	readonly string mapRoot;
	readonly string classicMapRoot;
	readonly Action startGame;
	readonly IosNativeStrings strings;
	readonly RetailContentCatalog catalog = new();
	readonly RetailContentImporter importer = new();
	readonly IosRetailContentPicker picker = new();
	int didStartGame;
	bool managementMode;
	bool automaticLaunch;
	bool retailResourcesChanged;
	bool importBusy;
	bool demoStageBusy;
	GameProfile? demoProfile;
	IosDemoViewController? demoView;
	RetailImportResult? lastImportResult;

	public IosContentImportCoordinator(
		ViewController viewController,
		string supportPath,
		Action startGame,
		IosNativeStrings strings)
	{
		this.viewController = viewController;
		this.supportPath = supportPath;
		contentRoot = Path.Combine(supportPath, "Content");
		mapRoot = Path.Combine(supportPath, "maps", "ra2", "nukehour-storage-v1");
		classicMapRoot = Path.Combine(supportPath, "maps", "ra2", Manifest.ClassicYuriStorageVersion);
		this.startGame = startGame;
		this.strings = strings ?? throw new ArgumentNullException(nameof(strings));
	}

	const string ClassicYuriPreference = "NukeHour.Launcher.UseClassicYuri";

	void SelectClassicYuri(bool classic)
	{
		if (managementMode || didStartGame != 0 || importBusy)
			return;

		// Save imports use the selected profile even before the first engine launch.
		automaticLaunch = false;
		Game.UseClassicYuri = classic;
		NSUserDefaults.StandardUserDefaults.SetBool(classic, ClassicYuriPreference);

		// Only a private map from a shared classic save can change map readiness.
		if (Directory.Exists(classicMapRoot))
			CheckReadiness();
		else
			viewController.SelectImporterPage(IosLauncherPages.Home);
	}

	public void Start()
	{
		managementMode = false;
		// Resolve the process profile before inspecting maps or importing saves.
		automaticLaunch = Environment.GetEnvironmentVariable("OPENRA_IOS_AUTOTEST_ENTER_GAME") == "1" ||
			!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OPENRA_IOS_AUTOTEST_SKIRMISH")) ||
			!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("OPENRA_IOS_AUTOTEST_SAVE")) ||
			Environment.GetEnvironmentVariable("OPENRA_IOS_MULTIPLAYER_SMOKE_ROLE") is "host" or "client";
		if (automaticLaunch)
			Game.UseClassicYuri = Environment.GetEnvironmentVariable("OPENRA_IOS_AUTOTEST_CLASSIC_YURI") == "1";
		else
			Game.UseClassicYuri = NSUserDefaults.StandardUserDefaults.BoolForKey(ClassicYuriPreference);
		Show(IosContentImportState.Checking, strings.CheckingMessage);
		try
		{
			RetailContentImporter.NormalizeInstalledContent(contentRoot);
		}
		catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
		{
			Console.Error.WriteLine($"iOS retail content filename migration failed: {e}");
			Show(IosContentImportState.Error, strings.ImportError(RetailImportError.IoFailure));
			return;
		}

		CheckReadiness();
	}

	public void OpenManager()
	{
		managementMode = true;
		Show(IosContentImportState.Checking, strings.CheckingMessage);
		CheckReadiness();
	}

	void CheckReadiness()
	{
		try { demoProfile = DemoPackageInstaller.LoadInstalledProfile(contentRoot); }
		catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidDataException)
		{
			demoProfile = null;
			Console.Error.WriteLine($"Demo profile validation failed: {e.Message}");
		}
		var status = InspectInstalledContent();
		if (!status.CanLaunchBaseGame)
		{
			Show(demoProfile == null ? IosContentImportState.NeedsBase : IosContentImportState.DemoReady,
				demoProfile == null ? strings.NeedsBaseMessage : ChineseMaps ? "原创演示已准备好，点击“启动演示”。" : "Demo is ready. Choose Launch Demo.", status);
			return;
		}

		if (!status.CanEnterGame)
		{
#if !PUBLIC_CLEAN
			// Personal builds can start with base files and an empty map cache.
			if (!managementMode)
			{
				ShowLaunchOptions(status);
				return;
			}
#endif
			if (ThirdPartyMapImporter.HasPending(supportPath))
			{
				Show(IosContentImportState.MapsPending, ChineseMaps
					? "地图已暂存。点击“进入游戏并检查地图”；只有通过当前引擎检查的地图才会显示。"
					: "Maps are staged. Choose Enter Game & Check Maps; only maps that pass engine checks will be listed.", status);
				return;
			}
			Show(IosContentImportState.NeedsMaps, strings.NeedsMapsMessage, status);
			return;
		}

		try
		{
			RuntimeShellmapInstaller.EnsurePlayableMapInstalled(supportPath);
			status = InspectInstalledContent();
		}
		catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is InvalidDataException)
		{
			Console.Error.WriteLine($"iOS playable map generation failed: {e}");
			Show(IosContentImportState.Error, strings.ImportError(RetailImportError.IoFailure), status);
			return;
		}

		ShowLaunchOptions(status);
	}

	void ShowLaunchOptions(RetailContentStatus status)
	{
		if (!managementMode && automaticLaunch && (!Game.UseClassicYuri || status.CanLaunchYuriGame))
		{
			StartGameOnce();
			return;
		}

		if (!status.CanLaunchYuriGame)
		{
			Show(IosContentImportState.NeedsYuriOptional, strings.NeedsYuriMessage, status);
			return;
		}

		Show(IosContentImportState.Ready, strings.ReadyMessage, status);
	}

	RetailContentStatus InspectInstalledContent()
	{
		var retailRoot = Path.Combine(contentRoot, "ra2");
		var retailFiles = Directory.Exists(retailRoot) ?
			Directory.EnumerateFiles(retailRoot, "*", SearchOption.AllDirectories) : Enumerable.Empty<string>();
		var mapFiles = Directory.Exists(mapRoot) ?
			Directory.EnumerateFiles(mapRoot, "*", SearchOption.AllDirectories) : Enumerable.Empty<string>();
		// Match Manifest.ApplyClassicYuri: both versions use the shared maps;
		// only the classic version also mounts maps from classic save packages.
		if (Game.UseClassicYuri && Directory.Exists(classicMapRoot))
			mapFiles = mapFiles.Concat(Directory.EnumerateFiles(classicMapRoot, "*.oramap", SearchOption.TopDirectoryOnly));
		return catalog.Inspect(retailFiles.Concat(mapFiles));
	}

	void ChooseFiles()
	{
		picker.Present(viewController.ContentManagementPresenter, ImportSelectionAsync, () =>
			HandleImportResult(new RetailImportResult(false, RetailImportError.Cancelled,
				strings.CancelledMessage, null, null)));
	}

	async Task ImportSelectionAsync(IReadOnlyList<string> selectedPaths)
	{
		if (importBusy)
			return;
		importBusy = true;
		Show(IosContentImportState.Importing, strings.ImportingMessage, InspectInstalledContent());
		try
		{
			var files = await Task.Run(() => ExpandSelection(selectedPaths).ToArray());
			var result = await Task.Run(() => importer.ImportAsync(
				new RetailImportRequest(files, contentRoot), CancellationToken.None,
				(copied, total) => viewController.BeginInvokeOnMainThread(() =>
					viewController.UpdateImportProgress(copied, total)),
				phase => viewController.BeginInvokeOnMainThread(() => viewController.UpdateImportPhase(phase))));
			viewController.BeginInvokeOnMainThread(() => HandleImportResult(result));
		}
		catch (Exception e)
		{
			Console.Error.WriteLine($"iOS retail content selection failed: {e}");
			var result = new RetailImportResult(false, RetailImportError.IoFailure,
				e.ToString(), null, null, files: selectedPaths.Select(path => new RetailImportFileResult(
					Path.GetFileName(path), path, RetailImportFileState.Failed, e.ToString())));
			viewController.BeginInvokeOnMainThread(() => HandleImportResult(result));
		}
		finally { importBusy = false; }
	}

	async Task TryDemoAsync()
	{
		if (importBusy || demoStageBusy || demoView != null)
			return;
		demoStageBusy = true;
		string? staged = null;
		Show(IosContentImportState.Importing, ChineseMaps ? "正在准备原创演示…" : "Preparing original demo…", InspectInstalledContent());
		try
		{
			staged = await DemoPackageInstaller.StageBundledPackageAsync(
				Path.Combine(NSBundle.MainBundle.BundlePath, "demo", "NukeHourDemo.zip"),
				contentRoot, CancellationToken.None);
			// Bundled and manually selected packages share this exact production path.
			await ImportSelectionAsync(new[] { staged });
		}
		catch (Exception e)
		{
			Show(IosContentImportState.Error, $"Demo import failed: {e.Message}", InspectInstalledContent());
		}
		finally
		{
			demoStageBusy = false;
			if (staged != null)
				DemoPackageInstaller.CleanupIncoming(staged);
		}
	}

	void LaunchDemo()
	{
		if (demoView != null || importBusy || demoStageBusy)
			return;
		DemoRuntime? session = null;
		try
		{
			demoProfile = DemoPackageInstaller.LoadInstalledProfile(contentRoot);
			if (demoProfile == null)
				throw new InvalidDataException("Import the demo package before launching.");
			session = RuntimeRegistry.Launch(demoProfile);
			demoView = new IosDemoViewController(demoProfile, session, () =>
			{
				var finished = demoView;
				demoView = null;
				finished?.DismissViewController(true, () =>
				{
					finished.Dispose();
					CheckReadiness();
				});
			});
			viewController.ContentManagementPresenter.PresentViewController(demoView, true, null);
		}
		catch (Exception e)
		{
			session?.Dispose();
			demoView?.Dispose();
			demoView = null;
			Show(IosContentImportState.Error, $"Demo launch failed: {e.Message}", InspectInstalledContent());
		}
	}

	public void BackgroundDemo() => demoView?.BackgroundSession();
	public void ForegroundDemo() => demoView?.ForegroundSession();
	public void StopDemo() => demoView?.StopSession();

	static IEnumerable<string> ExpandSelection(IEnumerable<string> paths)
	{
		foreach (var path in paths)
		{
			if (Directory.Exists(path))
			{
				foreach (var file in ExpandFolderSelection(path))
					yield return file;
			}
			else if (File.Exists(path))
				yield return path;
		}
	}

	static IEnumerable<string> ExpandFolderSelection(string path)
	{
		// Forward every file so the shared importer can apply the same filtering to
		// folder and explicit multi-file selections, and report each ignored item.
		foreach (var file in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
			yield return file;
	}

	void HandleImportResult(RetailImportResult result)
	{
		lastImportResult = result;
		if (result.Error == RetailImportError.Cancelled)
		{
			CheckReadiness();
			return;
		}

		if (!result.Published)
		{
			Console.Error.WriteLine($"iOS retail content import failed ({result.Error}): {result.Message}");
			var status = result.Status ?? InspectInstalledContent();
			var message = strings.ImportFailureMessage(result.Error, result.Message);
			Show(IosContentImportState.Error, message, status, result);
			var report = new IosContentWizardModel(IosContentImportState.Error, strings.WizardTitle(IosContentImportState.Error), message, status, demoProfile)
			{
				SupportPath = supportPath,
				ImportResult = result,
			};
			viewController.BeginInvokeOnMainThread(() => ShowContentDetails(report));
			return;
		}
		if (result.Profile != null)
		{
			demoProfile = result.Profile;
			Show(IosContentImportState.DemoReady, ChineseMaps ? "原创演示已准备好，点击“启动演示”。" : "Demo is ready. Choose Launch Demo.", InspectInstalledContent());
			return;
		}

		retailResourcesChanged |= managementMode;
		CheckReadiness();
	}

	void Show(IosContentImportState state, string message, RetailContentStatus? status = null, RetailImportResult? importResult = null)
	{
		// Publication can retain valid files while rejecting others. Preserve that
		// result on the readiness page and its Details action, including LAN imports.
		if (importResult == null && state != IosContentImportState.Importing && state != IosContentImportState.Checking &&
			lastImportResult is { Published: true } published && published.Files.Any(file => file.State == RetailImportFileState.Failed))
			importResult = published;
		if (importResult is { Published: true } partial && partial.Files.Any(file => file.State == RetailImportFileState.Failed))
		{
			var saved = partial.Files.Count(file => file.State == RetailImportFileState.Imported);
			var rejected = partial.Files.Count(file => file.State == RetailImportFileState.Failed);
			message += ChineseMaps
				? $"\n已保存 {saved} 个有效文件，{rejected} 个文件未导入。请查看资源详情了解原因。"
				: $"\nSaved {saved} valid files; {rejected} files were not imported. See resource details for reasons.";
		}

		if (status != null && state != IosContentImportState.Importing)
			message = strings.WithCompatibilityProfile(message, status);

		// Demo explanation has its own localized section in the resource manager.
		var model = new IosContentWizardModel(state,
			state == IosContentImportState.DemoReady ? "Nuke Hour Demo" : strings.WizardTitle(state), message, status, demoProfile)
		{
			SupportPath = supportPath,
			ImportResult = importResult,
			SelectClassicYuri = managementMode ? null : SelectClassicYuri,
		};
		viewController.ShowContentImportWizard(
			model,
			ChooseFiles,
			() => ShowContentDetails(model),
			ShowLicense,
			ShowAcknowledgements,
			managementMode ? CloseManager : StartGameOnce,
			managementMode,
			() => _ = TryDemoAsync(),
			LaunchDemo,
			ChooseCustomMaps,
			ShowLastMapImportReport,
			ShowComputerImport,
			ExportImportDiagnostics,
			SwitchVersionAsync,
			() => ShowComputerImport(true),
			chooseSaves: ChooseSaves);
	}

	Task SwitchVersionAsync(string? id)
	{
		if (Game.UseClassicYuri)
			throw new InvalidOperationException(ChineseMaps
				? "使用外部 Mod 请先在启动器选择核爆时刻MOD。"
				: "Choose NukeHour MOD in the launcher to use external mods.");

		var manager = new ModManagement(Path.Combine(supportPath, "Mods"));
		if (!managementMode)
		{
			// Before first engine startup there is nothing to reload yet.
			if (id == null) manager.Deactivate(); else manager.Activate(id);
			StartGameOnce();
			return Task.CompletedTask;
		}

		if (!CanSwitchVersion())
			throw new InvalidOperationException(ChineseMaps ? "请先退出对局或联机房间，再切换版本。" : "Leave the match or lobby before switching versions.");

		var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		Game.RunAfterTick(() =>
		{
			if (!CanSwitchVersion())
			{
				completion.SetException(new InvalidOperationException(ChineseMaps ? "请先返回主菜单。" : "Return to the main menu first."));
				return;
			}
			try
			{
				manager.SwitchVersion(id, () =>
				{
					Game.InitializeMod("ra2", new Arguments());
					if ((Game.ModData?.RuntimeMapOverlay as LegacyModRuntimeOverlay)?.SelectedModId != id || !CanSwitchVersion())
						throw new InvalidOperationException(ChineseMaps ? "该版本未能通过兼容性检查。" : "This version failed compatibility validation.");
				});
				retailResourcesChanged = false;
				CloseManager();
				completion.SetResult();
			}
			catch (Exception error)
			{
				// SwitchVersion restored the prior selection. Reload it after any
				// partial engine teardown so the previous menu remains usable.
				try { Game.InitializeMod("ra2", new Arguments()); }
				catch (Exception recovery) { completion.SetException(new AggregateException(error, recovery)); return; }
				completion.SetException(error);
			}
		});
		return completion.Task;
	}

	static bool CanSwitchVersion() => Game.ModData?.Manifest.Id == "ra2" &&
		Game.OrderManager?.Connection is OpenRA.Network.EchoConnection &&
		// Disconnect creates a fresh local OrderManager without a World while
		// the existing shellmap renderer continues to own the menu background.
		(Game.OrderManager.World == null || Game.OrderManager.World.Type == WorldType.Shellmap);

	void CloseManager()
	{
		if (retailResourcesChanged)
		{
			Game.RunAfterTick(() =>
			{
				try
				{
					Game.InitializeMod("ra2", new Arguments());
					retailResourcesChanged = false;
					CloseManager();
				}
				catch (Exception error)
				{
					Console.Error.WriteLine($"Imported resource reload failed: {error}");
					Show(IosContentImportState.Error, ChineseMaps ? "资源重新载入失败，请重试。" : "Could not reload imported resources. Please retry.", InspectInstalledContent());
				}
			});
			return;
		}
		managementMode = false;
		viewController.HideContentImportWizard();
	}

	void ShowContentDetails(IosContentWizardModel model)
	{
		var details = new IosContentDetailsViewController(model, strings, ExportImportDiagnostics)
		{
			Navigate = viewController.SelectImporterPage,
			ModalPresentationStyle = UIModalPresentationStyle.OverFullScreen,
			ModalTransitionStyle = UIModalTransitionStyle.CrossDissolve,
		};
		viewController.ContentManagementPresenter.PresentViewController(details, true, null);
	}

	void ShowLicense()
	{
		var license = new IosLicenseViewController(strings, viewController.OpenOfficialWebsite)
		{
			ModalPresentationStyle = UIModalPresentationStyle.OverFullScreen,
			ModalTransitionStyle = UIModalTransitionStyle.CrossDissolve,
		};
		viewController.ContentManagementPresenter.PresentViewController(license, true, null);
	}

	void ShowAcknowledgements()
		=> viewController.ShowAcknowledgements();

	void StartGameOnce()
	{
		if (Interlocked.Exchange(ref didStartGame, 1) == 0)
			viewController.BeginGameLaunch(startGame);
	}
}
