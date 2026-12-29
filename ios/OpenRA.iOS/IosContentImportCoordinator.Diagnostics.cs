using System.IO.Compression;
using Foundation;
using OpenRA.Mods.RA2.Content;
using UIKit;

namespace OpenRA.iOS;

public sealed partial class IosContentImportCoordinator
{
	bool exportingDiagnostics;
	async void ExportImportDiagnostics()
	{
		if (importBusy || exportingDiagnostics) return;
		var presenter = viewController.ContentManagementPresenter;
		if (presenter.PresentedViewController != null) return;
		exportingDiagnostics = true;
		var handedToShare = false;
		var archive = Path.Combine(Path.GetTempPath(), "nukehour-import-diagnostics-" + Guid.NewGuid().ToString("N") + ".zip");
		bool CanPresent() => !importBusy && viewController.IsContentImportVisible &&
			presenter == viewController.ContentManagementPresenter && presenter.PresentedViewController == null && presenter.View?.Window != null;
		try
		{
			var inventory = InspectInstalledContent();
			var importReport = lastImportResult;
			var osVersion = UIDevice.CurrentDevice.SystemVersion;
			await Task.Run(() =>
			{
				using var output = File.Create(archive);
				using var zip = new ZipArchive(output, ZipArchiveMode.Create);
				using (var writer = new StreamWriter(zip.CreateEntry("resource-status.txt").Open()))
				{
					writer.WriteLine(IosProductVersion.DisplayVersion);
					writer.WriteLine(DateTimeOffset.UtcNow.ToString("O"));
					foreach (var file in inventory.Files) writer.WriteLine(strings.ContentFileStatusLine(file, false));
				}
				if (importReport != null)
				{
					using (var writer = new StreamWriter(zip.CreateEntry("import-report.txt").Open()))
					{
						writer.WriteLine("NUKE HOUR Import Report");
						writer.WriteLine($"Product version: {IosProductVersion.DisplayVersion}");
						writer.WriteLine($"OS version: {osVersion}");
						writer.WriteLine($"Generated UTC: {DateTimeOffset.UtcNow:O}");
						writer.WriteLine($"Result: {(importReport.Published ? "success" : "failure")}");
						writer.WriteLine($"Error: {importReport.Error}");
						writer.WriteLine($"Message: {importReport.Message}");
						writer.WriteLine($"Content root: {contentRoot}");
						writer.WriteLine();
						writer.WriteLine("Installed resource inventory:");
						foreach (var file in inventory.Files)
							writer.WriteLine($"{(file.Imported ? "present" : "missing")}\t{file.FileName}");
						foreach (var invalid in inventory.InvalidFiles)
							writer.WriteLine($"invalid\t{invalid}");
						writer.WriteLine();
						writer.WriteLine("Selected files:");
						foreach (var file in importReport.Files)
						{
							writer.WriteLine($"State: {file.State}");
							writer.WriteLine($"Name: {file.FileName}");
							writer.WriteLine($"Source: {file.SourcePath}");
							writer.WriteLine($"Bytes: {file.Bytes}");
							writer.WriteLine($"SHA-256: {file.Sha256}");
							writer.WriteLine($"Details: {file.Message}");
							writer.WriteLine();
						}
					}
				}
				var logs = new[] { "Logs", "logs", "Diagnostics" }.Select(n => Path.Combine(supportPath, n)).Where(Directory.Exists)
					.SelectMany(dir => Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
					.Where(f => f.EndsWith(".log", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".json", StringComparison.OrdinalIgnoreCase));
				DiagnosticLogExporter.Export(zip, supportPath,
					new[] { ThirdPartyMapImporter.GetReportPath(supportPath) }.Where(File.Exists).Concat(logs));
				// The same single export also carries the latest pre-restart fault snapshot.
				var failures = Path.Combine(supportPath, "Diagnostics", "Failures");
				var latestFailure = Directory.Exists(failures) ? Directory.EnumerateFiles(failures, "ios-failure-*.zip")
					.OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault() : null;
				if (latestFailure != null)
				{
					if (new FileInfo(latestFailure).Length <= 20 * 1024 * 1024)
						zip.CreateEntryFromFile(latestFailure, "latest-failure.zip");
					else
					{
						using var note = new StreamWriter(zip.CreateEntry("latest-failure-omitted.txt").Open());
						note.WriteLine("Latest failure archive exceeded the 20 MiB safety limit.");
					}
				}
			});
			if (!CanPresent()) return;
			var share = new UIActivityViewController(new NSObject[] { NSUrl.FromFilename(archive) }, null);
			if (share.PopoverPresentationController is { } popover)
			{
				popover.SourceView = presenter.View!;
				popover.SourceRect = presenter.View!.Bounds;
			}
			share.CompletionWithItemsHandler = (_, _, _, _) =>
			{
				exportingDiagnostics = false;
				try { File.Delete(archive); } catch (IOException) { }
			};
			presenter.PresentViewController(share, true, null);
			handedToShare = true;
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException)
		{
			if (CanPresent()) Show(IosContentImportState.Error, ChineseMaps ? "无法导出日志：" + e.Message : "Could not export diagnostics: " + e.Message, InspectInstalledContent());
		}
		finally
		{
			if (!handedToShare)
			{
				exportingDiagnostics = false;
				try { File.Delete(archive); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
			}
		}
	}
}
