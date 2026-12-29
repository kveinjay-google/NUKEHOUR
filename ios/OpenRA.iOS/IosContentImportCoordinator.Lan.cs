using System.Net.NetworkInformation;
using OpenRA.Mods.RA2.Content;
using UIKit;

namespace OpenRA.iOS;

public sealed partial class IosContentImportCoordinator
{
	LanImportServer? lanReceiver;
	IosLanImportViewController? lanView;
	RetailImportResult? lanResult;
	bool lanStopping;

	public void ShowComputerImport() => ShowComputerImport(false);

	public void ShowComputerImport(bool republic)
	{
		if (lanReceiver != null || lanStopping || importBusy || demoStageBusy)
			return;
		try
		{
			// en0 is Wi-Fi; bridge100 exposes a hosted Personal Hotspot.
			// Do not advertise cellular or VPN interfaces.
			var address = IosLanImportNetwork.Select(NetworkInterface.GetAllNetworkInterfaces()
				.SelectMany(n => n.GetIPProperties().UnicastAddresses.Select(a =>
					(n.Name, n.OperationalStatus == OperationalStatus.Up, a.Address))));
			if (address == null)
				throw new IOException(ChineseMaps ? "请连接 Wi-Fi，或开启个人热点并让电脑连接，再开启电脑导入。" : "Connect to Wi-Fi, or enable Personal Hotspot and connect your computer, before starting import.");
			lanResult = null;
			lanReceiver = new LanImportServer(Path.Combine(supportPath, "Incoming"), address, republic ? ImportRepublicComputerFilesAsync : ImportComputerFilesAsync, importRepublic: republic);
			lanReceiver.Start();
			lanView = new IosLanImportViewController(lanReceiver, ChineseMaps, StopComputerImport);
			viewController.ContentManagementPresenter.PresentViewController(lanView, true, null);
		}
		catch (Exception e)
		{
			Console.Error.WriteLine($"LAN import startup failed: {e}");
			var failed = lanReceiver;
			lanReceiver = null;
			if (failed != null) _ = failed.DisposeAsync();
			Show(IosContentImportState.Error, (ChineseMaps ? "无法开启电脑导入：" : "Could not start computer import: ") + e.Message, InspectInstalledContent());
		}
	}

	async Task<LanImportOutcome> ImportRepublicComputerFilesAsync(IReadOnlyList<string> paths, CancellationToken token, Action<long, long, string> progress)
	{
		importBusy = true;
		try
		{
			token.ThrowIfCancellationRequested();
			var directory = Path.GetDirectoryName(paths[0])!;
			while (paths.Any(path => !path.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
				directory = Path.GetDirectoryName(directory) ?? throw new IOException("Invalid Mod upload paths.");
			progress(0, 1, ChineseMaps ? "正在校验共和国之辉 Mod" : "Validating Republic Mod");
			var mod = await Task.Run(() => new ModManagement(Path.Combine(supportPath, "Mods")).ImportRepublic(directory), token).ConfigureAwait(false);
			progress(1, 1, ChineseMaps ? "共和国之辉已导入，原版未改动" : "Republic imported; base data unchanged");
			return new LanImportOutcome(true, ChineseMaps ? "共和国之辉导入完成。停止接收后，在 Mod 管理中选择共和国之辉。" : "Republic imported. Stop receiving, then select it in Mods.");
		}
		catch (InvalidDataException error) { return new LanImportOutcome(false, error.Message); }
		finally { importBusy = false; }
	}

	async Task<LanImportOutcome> ImportComputerFilesAsync(IReadOnlyList<string> paths, CancellationToken token, Action<long, long, string> progress)
	{
		// The full-screen receiver owns the importer until it has stopped and joined.
		importBusy = true;
		try
		{
			long done = 0, total = 0;
			string phase = ChineseMaps ? "正在校验资源" : "Validating game data";
			var result = await importer.ImportAsync(new RetailImportRequest(paths, contentRoot), token,
				(copied, all) => { done = copied; total = all; progress(done, total, phase); },
				current => { phase = current; progress(done, total, phase); }).ConfigureAwait(false);
			lanResult = result;
			if (!result.Published) Console.Error.WriteLine($"LAN content validation failed ({result.Error}): {result.Message}");
			if (result.Published)
				viewController.BeginInvokeOnMainThread(() =>
				{
					// Refresh the wizard underneath the result page immediately. Keep the
					// receiver alive so the browser can read completion until the user closes it.
					if (ReferenceEquals(lanResult, result)) HandleImportResult(result);
				});
			return new LanImportOutcome(result.Published, result.Published
				? (ChineseMaps ? "校验与导入完成，请返回设备继续。" : "Validation and import completed. Return to your device to continue.")
				: strings.ImportFailureMessage(result.Error, result.Message));
		}
		finally { importBusy = false; }
	}

	public async void StopComputerImport()
	{
		if (lanStopping || lanReceiver == null) return;
		lanStopping = true;
		var receiver = lanReceiver;
		var republic = receiver.IsRepublic;
		var receiverView = lanView;
		receiverView?.ShowStopping();
		try { await receiver.DisposeAsync(); }
		catch (Exception e) { Console.Error.WriteLine($"LAN receive cleanup failed: {e}"); }
		finally
		{
			lanReceiver = null;
			lanView = null;
			lanStopping = false;
			void Finished()
			{
				receiverView?.Dispose();
				if (lanResult != null) HandleImportResult(lanResult);
				else CheckReadiness();
				if (republic) viewController.SelectImporterPage(6);
			}
			if (receiverView?.PresentingViewController != null) receiverView.DismissViewController(true, Finished);
			else Finished();
		}
	}
}
