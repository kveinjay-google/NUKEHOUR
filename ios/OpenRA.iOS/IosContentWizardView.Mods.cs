using OpenRA.Mods.RA2.Content;
using OpenRA.Mods;
using UIKit;

namespace OpenRA.iOS;

sealed partial class IosContentWizardView
{
	readonly IosRetailContentPicker modPicker = new();
	IReadOnlyList<ManagedMod>? managedMods;
	IReadOnlyList<ModPackage> standardMods = Array.Empty<ModPackage>();
	string? activeModId;
	string modStatus = "";
	bool modBusy, modLoadFailed;

	ModManagement ModManager() => new(Path.Combine(model.SupportPath ?? throw new InvalidOperationException("Missing private storage."), "Mods"));

	void Mods()
	{
		Text(T("Mod 管理", "Mods"), true);
		var classic = Game.UseClassicYuri;
		var currentId = classic ? null : management ? (Game.ModData?.RuntimeMapOverlay as LegacyModRuntimeOverlay)?.SelectedModId : activeModId;
		var currentName = CurrentVersionName(currentId);
		VersionStatusCard(currentName,
			managedMods == null ? T("读取中…", "Loading…") : (managedMods.Count + standardMods.Count + 1).ToString(System.Globalization.CultureInfo.InvariantCulture));
		if (modBusy) { Text(modStatus, color: UIColor.FromRGB(237, 196, 126)); return; }
		if (managedMods == null) { Text(T("正在读取版本列表…", "Loading versions…")); _ = RefreshMods(); return; }
		if (modLoadFailed) { if (!string.IsNullOrWhiteSpace(modStatus)) Text(modStatus); return; }
		if (classic)
			Text(management
				? T("重启应用并选择核爆时刻MOD，即可启用外部 Mod。", "Restart and choose NukeHour MOD to enable external mods.")
				: T("在首页选择核爆时刻MOD，即可启用外部 Mod。", "Choose NukeHour MOD on Home to enable external mods."));
		foreach (var package in standardMods)
		{
			var name = package.Name.TryGetValue("zh-Hans", out var zh) && T("中", "en") == "中" ? zh :
				package.Name.TryGetValue("en", out var en) ? en : package.Name.OrderBy(p => p.Key, StringComparer.Ordinal).First().Value;
			Text(name + " · " + package.Version, true);
			Text(package.Author + " · " + (package.InstalledBytes / 1048576d).ToString("0.0") + " MB");
			var description = package.Description.TryGetValue(T("zh-Hans", "en"), out var text) ? text : package.Description.Values.FirstOrDefault();
			if (!string.IsNullOrWhiteSpace(description)) Text(description);
			if (!classic) Text(T("在遭遇战或自定义联机房间选择此 Mod。", "Select this Mod in skirmish or a custom multiplayer room."));
		}
		Text(T("已安装版本", "INSTALLED VERSIONS"), true);
		var canSwitch = !classic && !modBusy && (management || ReadyToLaunch);
		var baseButton = Action(VersionTitle(classic) + (currentId == null ? T(" · 使用中", " · In Use") : ""),
			() => _ = SelectVersion(null), "arrow.uturn.backward", currentId == null, canSwitch && (currentId != null || !management));
		baseButton.Selected = currentId == null;
		Row(baseButton);
		if (!string.IsNullOrWhiteSpace(modStatus)) Text(modStatus, color: UIColor.FromRGB(237, 196, 126));
		if (managedMods.Count == 0) Text(T("暂无其他已安装版本。", "No other versions installed."));
		foreach (var mod in managedMods)
		{
			var disabledAfterCheck = mod.Reports?.Any(r => r?.StartsWith("Disabled after compatibility validation failure:", StringComparison.Ordinal) == true) == true;
			var isCurrent = mod.Id == currentId;
			var versionButton = Action(isCurrent ? mod.Name + T(" · 使用中", " · In Use") : T("切换至 ", "Switch to ") + mod.Name,
				() => _ = SelectVersion(mod.Id), isCurrent ? "checkmark" : "arrow.triangle.2.circlepath", isCurrent,
				canSwitch && !isCurrent && (mod.Rules?.Length ?? 0) > 0);
			versionButton.Selected = mod.Id == currentId;
			versionButton.AccessibilityIdentifier = "MOD_SWITCH_" + mod.Id;
			var showReport = (mod.Reports?.Length ?? 0) > 0;
			UIButton? reportButton = null;
			if (showReport)
			{
				reportButton = Action("", () => ShowModReport(mod), "doc.text");
				reportButton.AccessibilityLabel = T("查看报告", "View report");
			}
			UIButton? deleteButton = null;
			if (!isCurrent && mod.Id != activeModId)
			{
				deleteButton = Action("", () => ConfirmDelete(mod), "trash", enabled: !modBusy);
				deleteButton.AccessibilityLabel = T("删除 Mod", "Delete Mod");
			}
			ModVersionRow(versionButton, reportButton, deleteButton);
			Text(T($"规则 {(mod.Rules?.Length ?? 0)} 项 · 地图 {(mod.Maps?.Length ?? 0)} 张",
				$"{(mod.Rules?.Length ?? 0)} rule files · {(mod.Maps?.Length ?? 0)} maps"));
			if (disabledAfterCheck) Text(T("兼容性检查失败，已自动停用。", "Compatibility failed; disabled automatically."), color: UIColor.FromRGB(237, 140, 115));
		}
		Separator();
		Row(Action(T("导入共和国之辉 Mod", "Import Republic Mod"), ShowRepublicImport, "folder", true, !modBusy),
			Action(T("导入其他 Mod", "Import Other Mod"), () => ChooseMod(false), "folder", enabled: !modBusy));
		Row(Action(T("刷新版本列表", "Refresh List"), () => { managedMods = null; modStatus = ""; ShowPage(6); }, "arrow.clockwise", enabled: !modBusy));
		Text(T("Mod 资源单独保存，不覆盖原版。共和国之辉兼容性仍在验证中。", "Mod resources are stored separately. Republic compatibility is still being verified."));
	}

	void ModVersionRow(UIButton version, UIButton? report, UIButton? delete)
	{
		var trailing = new[] { report, delete }.Where(button => button != null).Cast<UIButton>().ToArray();
		body.AddSubview(version);
		foreach (var button in trailing) body.AddSubview(button);
		layouts.Add(width =>
		{
			var slot = (nfloat)shell.ButtonHeight;
			var gap = (nfloat)8;
			var reserved = trailing.Length * slot + trailing.Length * gap;
			version.Frame = new CGRect(0, cursor, Math.Max((nfloat)100, width - reserved), slot);
			for (var i = 0; i < trailing.Length; i++)
				trailing[i].Frame = new CGRect(width - (trailing.Length - i) * (slot + gap), cursor, slot, slot);
			cursor += slot + 8;
		});
	}

	string CurrentVersionName(string? id)
	{
		if (id == null) return VersionTitle(Game.UseClassicYuri);
		return managedMods?.FirstOrDefault(mod => mod.Id == id)?.Name ?? T("正在读取…", "Loading…");
	}

	void VersionStatusCard(string currentName, string installedCount)
	{
		var card = new UIView { BackgroundColor = UIColor.FromRGB(29, 35, 37), ClipsToBounds = true };
		card.Layer.CornerRadius = 9;
		card.Layer.BorderWidth = 1;
		card.Layer.BorderColor = UIColor.FromRGB(78, 89, 88).CGColor;
		var currentLabel = IosImporterShell.Label(T("当前使用", "CURRENT VERSION"), 12, true);
		currentLabel.TextColor = UIColor.FromRGB(152, 165, 164);
		var currentValue = IosImporterShell.Label(currentName, Pad ? 19 : 16, true);
		currentValue.Lines = 1; currentValue.LineBreakMode = UILineBreakMode.TailTruncation;
		var countLabel = IosImporterShell.Label(T("已安装版本", "INSTALLED"), 12, true);
		countLabel.TextColor = UIColor.FromRGB(152, 165, 164);
		var countValue = IosImporterShell.Label(installedCount, Pad ? 19 : 16, true);
		countValue.Lines = 1;
		card.AddSubviews(currentLabel, currentValue, countLabel, countValue);
		body.AddSubview(card);
		layouts.Add(width =>
		{
			var height = (nfloat)66;
			card.Frame = new CGRect(0, cursor, width, height);
			var inset = (nfloat)12;
			var gap = (nfloat)10;
			var split = Math.Max((nfloat)100, width * .70f);
			currentLabel.Frame = new CGRect(inset, 7, split - inset * 2, 17);
			currentValue.Frame = new CGRect(inset, 29, split - inset * 2, 26);
			var countX = split + gap;
			countLabel.Frame = new CGRect(countX, 7, Math.Max(0, width - countX - inset), 17);
			countValue.Frame = new CGRect(countX, 29, Math.Max(0, width - countX - inset), 26);
			cursor += height + 10;
		});
	}

	void ShowModReport(ManagedMod mod)
	{
		var reports = (mod.Reports ?? Array.Empty<string>()).Take(32).Select(line => line?.Length > 240 ? line[..240] : line).ToArray();
		var alert = UIAlertController.Create(T("导入报告 · ", "Import Report · ") + mod.Name,
			reports.Length == 0 ? T("没有额外报告。", "No additional report.") : string.Join("\n", reports), UIAlertControllerStyle.Alert);
		alert.AddAction(UIAlertAction.Create(T("关闭", "Close"), UIAlertActionStyle.Cancel, null));
		Window?.RootViewController?.PresentViewController(alert, true, null);
	}

	async Task RefreshMods()
	{
		var generation = pageGeneration;
		try
		{
			var result = await Task.Run(() => { var manager = ModManager(); var mods = manager.List(); return (Mods: mods, Standard: ModPackageLibrary.Open(model.SupportPath!).ReadCatalog(), Active: manager.Active?.Id, Errors: manager.CatalogErrors.ToArray()); });
			if (disposed || page != 6 || generation != pageGeneration) return;
			managedMods = result.Mods; standardMods = result.Standard; activeModId = result.Active; modLoadFailed = false;
			if (result.Errors.Length > 0) modStatus = string.Join("\n", result.Errors);
		}
		catch (Exception e) { if (disposed || page != 6 || generation != pageGeneration) return; managedMods = Array.Empty<ManagedMod>(); activeModId = null; modLoadFailed = true; modStatus = T("读取失败：", "Load failed: ") + e.Message; }
		ShowPage(6);
	}

	void ShowRepublicImport()
	{
		if (modBusy) return;
		var alert = UIAlertController.Create(T("导入共和国之辉", "Import Republic"),
			T("选择完整 GHra2 文件夹。文件独立存放，成功后可在 Mod 管理中启用。", "Choose the complete GHra2 folder. Files stay separate; select the version in Mods after import."), UIAlertControllerStyle.Alert);
		alert.AddAction(UIAlertAction.Create(T("从文件导入", "From Files"), UIAlertActionStyle.Default, _ => ChooseMod(true)));
		if (importRepublicFromComputer != null)
			alert.AddAction(UIAlertAction.Create(T("从电脑导入", "From Computer"), UIAlertActionStyle.Default, _ => importRepublicFromComputer()));
		alert.AddAction(UIAlertAction.Create(T("取消", "Cancel"), UIAlertActionStyle.Cancel, null));
		Window?.RootViewController?.PresentViewController(alert, true, null);
	}

	void ConfirmDelete(ManagedMod mod)
	{
		if (modBusy || (Game.ModData?.RuntimeMapOverlay as LegacyModRuntimeOverlay)?.SelectedModId == mod.Id) return;
		var alert = UIAlertController.Create(T("删除 Mod", "Delete Mod"), mod.Name + T("：仅删除此 Mod 的独立目录，原版和其他版本保留。", ": only this Mod directory will be removed. Base and other versions are preserved."), UIAlertControllerStyle.Alert);
		alert.AddAction(UIAlertAction.Create(T("删除", "Delete"), UIAlertActionStyle.Destructive, action => { _ = RunModOperation(() => ModManager().Delete(mod.Id)); }));
		alert.AddAction(UIAlertAction.Create(T("取消", "Cancel"), UIAlertActionStyle.Cancel, null));
		Window?.RootViewController?.PresentViewController(alert, true, null);
	}

	void ChooseMod(bool republic = false)
	{
		if (modBusy) return;
		var presenter = Window?.RootViewController;
		if (presenter == null) return;
		try { modPicker.Present(presenter, async paths =>
		{
			await RunModOperation(() =>
			{
				var manager = ModManager();
				if (paths.Count == 0) throw new InvalidDataException(T("没有选择可导入的文件。", "No import files selected."));
				if (republic && paths.Count != 1) throw new InvalidDataException(T("请选择一个完整 GHra2 文件夹或 ZIP。", "Choose one complete GHra2 folder or ZIP."));
				foreach (var path in paths)
					if (!republic && ModPackageLibrary.IsStandardArchive(path)) ModPackageLibrary.Import(model.SupportPath!, path);
					else if (republic) manager.ImportRepublic(path); else manager.Import(path, Path.GetFileNameWithoutExtension(path.TrimEnd(Path.DirectorySeparatorChar)));
			});
		}, () => { }); }
		catch (Exception e) { modStatus = T("无法打开文件选择器：", "Unable to open file picker: ") + e.Message; ShowPage(6); }
	}

	async Task SelectVersion(string? id)
	{
		if (modBusy || switchVersion == null) return;
		modBusy = true; modStatus = T("正在切换版本…", "Switching version…"); ShowPage(6);
		try { await switchVersion(id); }
		catch (Exception e) { modStatus = T("切换失败：", "Switch failed: ") + e.Message; }
		finally
		{
			modBusy = false; managedMods = null;
			if (!disposed && Window != null && page == 6) ShowPage(6);
		}
	}

	async Task RunModOperation(System.Action operation)
	{
		if (modBusy) return;
		modBusy = true; modStatus = ""; ShowPage(6);
		try { await Task.Run(operation); modStatus = T("操作完成。可选择已导入的版本。", "Done. You can select an imported version."); }
		catch (Exception e) { Console.Error.WriteLine($"Mod import operation failed: {e}"); modStatus = T("操作失败，可重试：", "Operation failed; you can retry: ") + e.Message; }
		finally { modBusy = false; managedMods = null; if (!disposed && page == 6) ShowPage(6); }
	}
}
