using OpenRA.Mods.RA2.Content;
using OpenRA.Network;
using UIKit;

namespace OpenRA.iOS;

public sealed partial class IosContentImportCoordinator
{
	void ChooseSaves()
	{
		if (importBusy) return;
		picker.Present(viewController.ContentManagementPresenter, ImportSavesAsync, () => { }, filesOnly: true);
	}

	async Task ImportSavesAsync(IReadOnlyList<string> paths)
	{
		if (importBusy) return;
		importBusy = true;
		Show(IosContentImportState.Importing, ChineseMaps ? "正在导入存档…" : "Importing saves…", InspectInstalledContent());
		RetailImportResult result;
		try
		{
			// Keep the picker's security-scoped access until validation and publication finish.
			result = await Task.Run(async () =>
			{
				if (paths.Count == 0 || paths.Any(path => !GameSavePackage.IsCandidate(path)))
					throw new InvalidDataException(ChineseMaps
						? "请选择 .orasav 存档或分享的存档 ZIP 包。"
						: "Choose an .orasav save or a shared save ZIP package.");
				return await importer.ImportAsync(new RetailImportRequest(paths, contentRoot), CancellationToken.None,
					(copied, total) => viewController.BeginInvokeOnMainThread(() => viewController.UpdateImportProgress(copied, total)));
			});
		}
		catch (Exception error) when (error is not OutOfMemoryException)
		{
			Console.Error.WriteLine($"Save import failed: {error}");
			result = new RetailImportResult(false, RetailImportError.IoFailure, error.Message, null, null);
		}
		finally { importBusy = false; }

		var completed = result;
		viewController.BeginInvokeOnMainThread(() =>
		{
			lastImportResult = completed;
			retailResourcesChanged |= completed.Published && managementMode;
			CheckReadiness();
			viewController.SelectImporterPage(IosLauncherPages.Resources);
			var imported = completed.Files.Count(file => file.State == RetailImportFileState.Imported);
			var failed = completed.Files.Where(file => file.State == RetailImportFileState.Failed).ToArray();
			var title = ChineseMaps ? "存档导入失败" : "Save import failed";
			var message = completed.Message;
			if (completed.Published)
			{
				title = failed.Length == 0
					? (ChineseMaps ? "存档导入成功" : "Saves imported")
					: (ChineseMaps ? "部分存档已导入" : "Some saves were imported");
				message = ChineseMaps
					? $"已导入 {imported} 个存档。进入游戏后，在“读取存档”中选择。分享包中的原地图会一并导入；单独的 .orasav 需要已有对应地图。"
					: $"Imported {imported} save(s). Enter the game and choose Load Game. Shared packages include the exact map; standalone .orasav files require the matching map.";
				if (failed.Length > 0)
					message += "\n\n" + string.Join("\n", failed.Select(file => file.FileName + "\n" + file.Message));
			}
			var alert = UIAlertController.Create(title, message, UIAlertControllerStyle.Alert);
			alert.AddAction(UIAlertAction.Create(ChineseMaps ? "好" : "OK", UIAlertActionStyle.Default, null));
			viewController.ContentManagementPresenter.PresentViewController(alert, true, null);
		});
	}
}
