using Foundation;
using OpenRA.Mods.RA2.Content;
using System.Text;
using System.Text.Json;
using UIKit;

namespace OpenRA.iOS;

public sealed partial class IosContentImportCoordinator
{
	bool ChineseMaps => strings == IosNativeStrings.ForLanguage(LanguageSelectionPolicy.SimplifiedChinese);

	void ChooseCustomMaps()
	{
		if (importBusy) return;
		picker.Present(viewController.ContentManagementPresenter, ImportCustomMapsAsync, CheckReadiness);
	}

	async Task ImportCustomMapsAsync(IReadOnlyList<string> paths)
	{
		if (importBusy) return;
		importBusy = true;
		Show(IosContentImportState.Importing, ChineseMaps
			? "正在检查并暂存地图。只有通过游戏兼容性检查的地图才会加入列表。"
			: "Checking and staging maps. Only maps that pass game compatibility checks enter the map list.", InspectInstalledContent());
		string? failure = null;
		ThirdPartyMapImportResult? result = null;
		try
		{
			// The picker keeps security-scoped access alive until this awaited task completes.
			result = await Task.Run(() => ThirdPartyMapImporter.Stage(paths, supportPath));
		}
		catch (Exception e)
		{
			failure = e.Message;
			Console.Error.WriteLine($"Custom map intake failed: {e}");
		}
		finally { importBusy = false; }
		var message = failure;
		viewController.BeginInvokeOnMainThread(() =>
		{
			// iOS engine frames and UIKit callbacks share the main thread. Validate only
			// from the menu; never change the active match's map/rules.
			// The local menu may have no World after Disconnect. Use the same
			// menu guard as version switching, excluding live matches/network rooms.
			if (message == null && CanSwitchVersion())
			{
				try
				{
					var admittedMaps = new List<string>();
					result = ThirdPartyMapAdmission.ProcessPending(Game.ModData, supportPath, onAdmitted: admittedMaps.Add) ?? result;
					ThirdPartyMapAdmission.RefreshAccepted(Game.ModData, admittedMaps);
				}
				catch (Exception e) when (e is not OutOfMemoryException)
				{
					message = e.Message;
					Console.Error.WriteLine($"Custom map menu validation failed: {e}");
				}
			}
			CheckReadiness();
			ShowMapImportReport(IosMapReportPreview.Format(result, message, ChineseMaps));
		});
	}

	void ShowLastMapImportReport() => ShowMapImportReport(IosMapReportPreview.History(supportPath, ChineseMaps));

	void ShowMapImportReport(string body)
	{
		var report = new IosMapImportReportController(body, ThirdPartyMapImporter.GetReportPath(supportPath), ChineseMaps) { Navigate = viewController.SelectImporterPage };
		viewController.ContentManagementPresenter.PresentViewController(report, true, null);
	}
}

static class IosMapReportPreview
{
	const int MaxReportBytes = 512 * 1024;
	const int MaxCharacters = 16 * 1024;
	const int MaxFiles = 64;
	const int MaxChanges = 8;
	const int MaxField = 256;

	static string ExportHint(bool chinese) => chinese
		? "\n仅显示部分内容，请导出地图检查日志查看完整报告。"
		: "\nPreview truncated. Export the map report for full details.";

	static string Summary(string value, bool chinese) => !chinese ? value :
		value.Replace("Pending: ", "待检查 ").Replace("Accepted: ", "已通过 ")
			.Replace("Duplicate: ", "重复 ").Replace("Rejected: ", "未通过 ").Replace("; ", "，");

	// Only an explicit history request needs disk access. Large reports put
	// their summary before Files, so a bounded prefix suffices for a preview.
	public static string History(string supportPath, bool chinese)
	{
		try
		{
			var path = new FileInfo(ThirdPartyMapImporter.GetReportPath(supportPath));
			if (!path.Exists) return Format(null, null, chinese);
			if (path.Length <= MaxReportBytes)
				return Format(ThirdPartyMapImporter.ReadLatestReport(supportPath), null, chinese);

			using var stream = path.OpenRead();
			Span<byte> prefix = stackalloc byte[4096];
			var length = stream.ReadAtLeast(prefix, prefix.Length, throwOnEndOfStream: false);
			var reader = new Utf8JsonReader(prefix[..length], isFinalBlock: false, state: default);
			while (reader.Read())
				if (reader.CurrentDepth == 1 && reader.TokenType == JsonTokenType.PropertyName &&
					reader.ValueTextEquals("Summary") && reader.Read() && reader.TokenType == JsonTokenType.String &&
					reader.ValueSpan.Length <= MaxField)
					return Summary(reader.GetString()!, chinese) + ExportHint(chinese);

			return (chinese ? "报告过大，无法完整预览。" : "Report too large to preview.") + ExportHint(chinese);
		}
		catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
		{
			return Format(null, chinese ? "无法读取上次报告。" : "Cannot read the last report.", chinese);
		}
	}

	public static string Format(ThirdPartyMapImportResult? result, string? failure, bool chinese)
	{
		var truncated = false;
		string Limit(string? value)
		{
			if (value == null) return "";
			if (value.Length <= MaxField) return value;
			truncated = true;
			var end = MaxField - 1;
			if (char.IsHighSurrogate(value[end - 1])) end--;
			return value[..end] + "…";
		}

		var text = new StringBuilder(chinese
			? "支持 .map、.mpr、.yrm、.oramap，以及包含地图的文件夹或 ZIP。\n\n暂存不代表已通过检查。进入游戏时会检查地图兼容性；检查失败或缺少必要资源的地图不会出现在地图列表。正在对局时导入的地图留待下一次启动游戏检查。\n"
			: "Supports .map, .mpr, .yrm, .oramap, folders and ZIP bundles of maps.\n\nStaging is not acceptance. Compatibility is checked when entering the game. Failed maps or maps missing required resources stay out of the map list. Maps imported during a running session are checked on the next game startup.\n");
		if (!string.IsNullOrEmpty(failure)) text.AppendLine().AppendLine(Limit(failure));
		if (result == null)
		{
			if (string.IsNullOrEmpty(failure)) text.AppendLine().AppendLine(chinese ? "尚无地图导入记录。" : "No map import report yet.");
			return text.ToString();
		}

		var hint = ExportHint(chinese);
		truncated |= result.Files.Count > MaxFiles;
		for (var i = 0; i < Math.Min(MaxFiles, result.Files.Count); i++)
		{
			var start = text.Length;
			var file = result.Files[i];
			var status = chinese ? file.Status switch
			{
				ThirdPartyMapStatus.Pending => "待游戏检查（隐藏）",
				ThirdPartyMapStatus.Accepted => "已通过",
				ThirdPartyMapStatus.Duplicate => "重复，已跳过",
				_ => "未通过（隐藏）"
			} : file.Status.ToString();
			text.AppendLine().AppendLine($"{Limit(file.SourceName)} — {status}")
				.AppendLine($"{file.Size:N0} bytes · {Limit(file.Format)} · {Limit(file.Stage)}")
				.AppendLine(Limit(file.Reason));
			var changes = file.CompatibilityChanges;
			truncated |= changes.Count > MaxChanges;
			for (var j = 0; j < Math.Min(MaxChanges, changes.Count); j++)
				text.Append("• ").AppendLine(Limit(changes[j]));

			if (text.Length + hint.Length + MaxField + 2 > MaxCharacters)
			{
				text.Length = start;
				truncated = true;
				break;
			}
		}

		if (truncated) text.Insert(0, Summary(result.Summary, chinese) + "\n\n").Append(hint);
		return text.ToString();
	}
}

sealed class IosMapImportReportController : IosImporterDocumentViewController
{
 readonly string reportPath;
 readonly UIButton export;
 public IosMapImportReportController(string body, string reportPath, bool chinese)
  : base(chinese, chinese ? "地图检查结果" : "Map Check Results", body, 1)
 {
  this.reportPath = reportPath;
  export = AddAction(chinese ? "导出地图检查日志" : "Export Map Report", Export);
  export.Enabled = File.Exists(reportPath);
 }
 void Export()
 {
  if (!File.Exists(reportPath)) return;
  var share = new UIActivityViewController(new NSObject[] { NSUrl.FromFilename(reportPath) }, null);
  if (share.PopoverPresentationController is { } popover) { popover.SourceView = export; popover.SourceRect = export.Bounds; }
  PresentViewController(share, true, null);
 }
}
