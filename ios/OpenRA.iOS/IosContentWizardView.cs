using CoreGraphics;
using Foundation;
using OpenRA.Mods.RA2.Content;
using UIKit;

namespace OpenRA.iOS;

sealed partial class IosContentWizardView : UIView
{
	readonly IosImporterShell shell;
	readonly UIScrollView scroll = new() { ClipsToBounds = true };
	readonly UIView body = new();
	readonly UIScrollView footer = new() { ClipsToBounds = true, ShowsVerticalScrollIndicator = true };
	Func<nfloat, nfloat>? layoutFooter;
	readonly List<Action<nfloat>> layouts = new();
	readonly IosContentWizardModel model;
	readonly IosNativeStrings strings;
	readonly bool chinese, importing, management;
	readonly Action chooseFiles, showDetails, continueGame;
	readonly Func<string?, Task>? switchVersion;
	readonly Action? importRepublicFromComputer, chooseSaves;
	readonly Action? chooseMaps, showMapReport, computerImport, exportDiagnostics, tryDemo, launchDemo;
	UILabel? phaseLabel;
	UIProgressView? progress;
	NSTimer? rollTimer;
	UIScrollView? supporterScroll;
	int page, pageGeneration, licenseSection;
	bool disposed;
	nfloat cursor;
	string phase;
	string T(string zh, string en) => chinese ? zh : en;
	bool Pad => shell.Tablet;

	public IosContentWizardView(IosContentWizardModel model, IosNativeStrings strings, string displayVersion,
		Action chooseFiles, Action showContentDetails, Action showLicense, Action showAcknowledgements,
		Action continueGame, bool managementMode, Action? tryDemo, Action? launchDemo,
		Action? chooseMaps = null, Action? showMapReport = null, Action? computerImport = null, Action? exportDiagnostics = null, Func<string?, Task>? switchVersion = null, Action? importRepublicFromComputer = null, Action? chooseSaves = null)
	{
		this.chooseSaves = chooseSaves;
		this.switchVersion = switchVersion; this.importRepublicFromComputer = importRepublicFromComputer;
		this.model = model; this.strings = strings; this.chooseFiles = chooseFiles; showDetails = showContentDetails;
		this.continueGame = continueGame; management = managementMode;
		this.tryDemo = tryDemo; this.launchDemo = launchDemo; this.chooseMaps = chooseMaps;
		this.showMapReport = showMapReport; this.computerImport = computerImport; this.exportDiagnostics = exportDiagnostics;
		chinese = strings == IosNativeStrings.ForLanguage(LanguageSelectionPolicy.SimplifiedChinese);
		importing = model.State is IosContentImportState.Checking or IosContentImportState.Importing;
		phase = model.Message;
		shell = new IosImporterShell(chinese, enabled: !importing);
		shell.Navigate = ShowPage;
		scroll.AddSubview(body); shell.Content.AddSubviews(scroll, footer);
		shell.ContentLayout = LayoutPage;
		AddSubview(shell);
		ShowPage(management || importing || model.State == IosContentImportState.Error ? IosLauncherPages.Resources : IosLauncherPages.Home);
	}

	void StopRoll() { rollTimer?.Invalidate(); rollTimer?.Dispose(); rollTimer = null; }
	public override void MovedToWindow()
	{
		base.MovedToWindow();
		StopRoll();
		if (Window != null && page == 4) StartRoll();
	}
	void StartRoll()
	{
		StopRoll();
		rollTimer = NSTimer.CreateRepeatingScheduledTimer(TimeSpan.FromSeconds(.05), _ =>
		{
			if (supporterScroll is not { } s || s.Dragging || s.Decelerating || UIAccessibility.IsVoiceOverRunning) return;
			var max = s.ContentSize.Height - s.Bounds.Height;
			if (max > 0) s.ContentOffset = new CGPoint(0, s.ContentOffset.Y >= max ? 0 : s.ContentOffset.Y + .35);
		});
	}
	internal void NavigateTo(int index) => ShowPage(index);
	void ShowPage(int index)
	{
		if (importing && index != 0) return;
		StopRoll(); supporterScroll = null; phaseLabel = null; progress = null;
		foreach (var v in body.Subviews.Concat(footer.Subviews)) { v.RemoveFromSuperview(); v.Dispose(); }
		layouts.Clear(); layoutFooter = null; pageGeneration++; page = index; shell.Select(index); scroll.ContentOffset = CGPoint.Empty; footer.ContentOffset = CGPoint.Empty;
		switch (index)
		{
			case IosLauncherPages.Home: Home(); break;
			case 0: Resources(); break;
			case 1: Maps(); break;
			case 2: Help(); break;
			case 3: License(); break;
			case 4: Thanks(); break;
			case 5: Diagnostics(); break;
			case 6: Mods(); break;
			case IosLauncherPages.About: About(); break;
		}
		SetNeedsLayout();
	}
	UILabel Text(string text, bool heading = false, UIColor? color = null)
	{
		var label = IosImporterShell.Label(text, heading ? (Pad ? 28 : 19) : (Pad ? 17 : 15), heading);
		if (color != null) label.TextColor = color;
		body.AddSubview(label);
		layouts.Add(width =>
		{
			var h = (nfloat)Math.Ceiling(label.SizeThatFits(new CGSize(width, 10000)).Height);
			label.Frame = new CGRect(0, cursor, width, Math.Max(heading ? 32 : 24, h));
			cursor += label.Frame.Height + (heading ? 12 : 10);
		});
		return label;
	}
	void Separator()
	{
		var v = new UIView { BackgroundColor = UIColor.FromRGB(75, 83, 82) }; body.AddSubview(v);
		layouts.Add(w => { v.Frame = new CGRect(0, cursor + 2, w, 1); cursor += 15; });
	}
	UIButton Action(string label, Action? action, string? icon = null, bool primary = false, bool enabled = true)
	{
		var b = IosImporterShell.Button(label, () => { if (!importing) action?.Invoke(); }, primary, icon);
		b.Enabled = enabled && action != null && !importing;
		return b;
	}
	void Row(params UIButton[] buttons)
	{
		foreach (var b in buttons) body.AddSubview(b);
		layouts.Add(w =>
		{
			// Keep readable native hit areas on narrow split-screen and portrait windows.
			var columns = w < 400 ? 1 : buttons.Length;
			var cell = (w - 10 * (columns - 1)) / columns;
			for (var i = 0; i < buttons.Length; i++)
				buttons[i].Frame = new CGRect(i % columns * (cell + 10), cursor + i / columns * (shell.ButtonHeight + 10), cell, shell.ButtonHeight);
			cursor += (nfloat)((buttons.Length + columns - 1) / columns * (shell.ButtonHeight + 10));
		});
	}
	void HeadingActions(params UIButton[] buttons)
	{
		var titleLayout = layouts[^1];
		layouts.RemoveAt(layouts.Count - 1);
		var title = body.Subviews[^1];
		foreach (var button in buttons) body.AddSubview(button);
		layouts.Add(w =>
		{
			if (w < 620) { titleLayout(w); }
			else
			{
				var top = cursor;
				titleLayout(w * .49f);
				cursor = top;
				var cell = (w * .49f - 10 * (buttons.Length - 1)) / buttons.Length;
				for (var i = 0; i < buttons.Length; i++) buttons[i].Frame = new CGRect(w * .51f + i * (cell + 10), top, cell, shell.ButtonHeight);
				cursor = top + (nfloat)Math.Max(title.Frame.Height, shell.ButtonHeight) + 10;
				return;
			}
			var width = (w - 10 * (buttons.Length - 1)) / buttons.Length;
			for (var i = 0; i < buttons.Length; i++) buttons[i].Frame = new CGRect(i * (width + 10), cursor, width, shell.ButtonHeight);
			cursor += (nfloat)shell.ButtonHeight + 10;
		});
	}
	void FooterRow(params UIButton[] buttons)
	{
		foreach (var b in buttons) footer.AddSubview(b);
		layoutFooter = w =>
		{
			var columns = w < 400 ? 1 : buttons.Length;
			var cell = (w - 10 * (columns - 1)) / columns;
			for (var i = 0; i < buttons.Length; i++) buttons[i].Frame = new CGRect(i % columns * (cell + 10), i / columns * (shell.ButtonHeight + 10), cell, shell.ButtonHeight);
			return (nfloat)(((buttons.Length + columns - 1) / columns) * (shell.ButtonHeight + 10) - 10);
		};
	}

	bool ReadyToLaunch => model.State is IosContentImportState.Ready or IosContentImportState.NeedsYuriOptional or IosContentImportState.MapsPending;

	string VersionTitle(bool classic) => classic
		? T("尤里复仇原版", "Yuri’s Revenge")
		: T("核爆时刻MOD", "NukeHour MOD");

	UIButton VersionChoice(bool classic)
	{
		var selected = Game.UseClassicYuri == classic;
		var button = Action(VersionTitle(classic), () =>
		{
			if (management || selected || modBusy || model.SelectClassicYuri == null) return;
			model.SelectClassicYuri(classic);
		}, selected ? "checkmark" : null);
		button.Selected = selected;
		button.AccessibilityIdentifier = classic ? "launcher-version-yuri" : "launcher-version-mod";
		return button;
	}

	void Home()
	{
		var ready = ReadyToLaunch;
		var classic = Game.UseClassicYuri;
		var needsYuri = !management && ready && classic && model.Status?.CanLaunchYuriGame != true;
		var canEnter = management || (ready && !needsYuri);
		var title = management ? T("返回游戏", "Return to Game")
			: needsYuri ? T("导入尤里资源", "Import Yuri Files")
			: ready ? T("进入游戏", "Enter Game") : T("导入游戏", "Import Game");
		var enter = Action(title, canEnter ? continueGame : chooseFiles,
			canEnter ? "play.fill" : "square.and.arrow.down", primary: true);
		enter.AccessibilityIdentifier = canEnter ? "launcher-enter-game" : "launcher-import-game";
		var choices = !management && model.SelectClassicYuri != null
			? new[] { VersionChoice(true), VersionChoice(false) } : Array.Empty<UIButton>();
		foreach (var choice in choices) body.AddSubview(choice);

		var note = management ? VersionTitle(classic) + T(" · 重启应用可切换", " · Restart to switch")
			: needsYuri ? T("尤里复仇原版需要完整的尤里资源", "Yuri’s Revenge requires its game files.")
			: classic && ready ? T("加入现有联机房间请选择核爆时刻MOD", "Choose NukeHour MOD for existing online rooms.")
			: "";
		var hint = IosImporterShell.Label(note, Pad ? 16 : 14, true);
		hint.TextAlignment = UITextAlignment.Center;
		hint.ShadowColor = UIColor.Black;
		hint.ShadowOffset = new CGSize(0, 1);
		hint.Hidden = note.Length == 0;
		body.AddSubview(hint);
		body.AddSubview(enter);
		layouts.Add(w =>
		{
			var height = (nfloat)(Pad ? 60 : 50);
			var margin = (nfloat)(Pad ? 20 : 12);
			var gap = (nfloat)(Pad ? 12 : 8);
			var width = (nfloat)Math.Max(1, Math.Min(w - margin * 2, Pad ? 432 : 360));
			var x = w - margin - width;
			var rowHeight = (nfloat)shell.ButtonHeight;
			var columns = width < (chinese ? 292 : 340) ? 1 : 2;
			var rows = choices.Length / columns;
			var cell = (width - gap * (columns - 1)) / columns;
			var noteHeight = hint.Hidden ? 0 : (nfloat)Math.Ceiling(hint.SizeThatFits(new CGSize(width, 1000)).Height);
			var stack = height + rows * (rowHeight + gap) + (hint.Hidden ? 0 : noteHeight + gap);
			var top = (nfloat)Math.Max(margin, scroll.Bounds.Height - stack - margin);
			hint.Frame = new CGRect(x, top, width, noteHeight);
			if (!hint.Hidden) top += noteHeight + gap;
			for (var i = 0; i < choices.Length; i++)
				choices[i].Frame = new CGRect(x + i % columns * (cell + gap), top + i / columns * (rowHeight + gap), cell, rowHeight);
			enter.Frame = new CGRect(x, top + rows * (rowHeight + gap), width, height);
			cursor = enter.Frame.Bottom + margin;
		});
	}

	void Resources()
	{
		var needsYuri = Game.UseClassicYuri && model.State == IosContentImportState.NeedsYuriOptional;
		var ready = model.State == IosContentImportState.Ready ||
			(!Game.UseClassicYuri && model.State == IosContentImportState.NeedsYuriOptional);
		phaseLabel = Text(T("资源管理", "Resources") + "    ·    " + (needsYuri ? T("缺少尤里资源", "Yuri Files Needed") : ready ? T("✓ 准备就绪", "✓ Ready") : model.Title), true,
			ready ? UIColor.FromRGB(98, 206, 117) : UIColor.FromRGB(237, 196, 126));
		HeadingActions(Action(T("资源检查", "Inspect Resources"), showDetails, "magnifyingglass"),
			Action(T("导入说明", "Import Guide"), OpenImportGuide, "questionmark.circle"));
		if (!ready) Text(needsYuri
			? T("请导入 ra2md.mix 和 langmd.mix。", "Import ra2md.mix and langmd.mix.")
			: model.Message);
		if (importing)
		{
			progress = new UIProgressView(UIProgressViewStyle.Default) { ProgressTintColor = UIColor.FromRGB(102, 213, 117), Hidden = true };
			body.AddSubview(progress); layouts.Add(w => { progress.Frame = new CGRect(0, cursor, w, 6); cursor += 16; });
		}
		Separator();
		var headingEnd = layouts.Count;
		var files = model.Status?.Files ?? RetailContentCatalog.KnownFiles.Select(f => new RetailContentFileStatus(f, false)).ToArray();
		void Group(string name, params string[] names)
		{
			var all = names.All(n => files.Any(f => f.FileName.Equals(n, StringComparison.OrdinalIgnoreCase) && f.Imported));
			var label = IosImporterShell.Label((all ? "✓  " : "○  ") + name + "   ·   " + (all ? T("已导入", "Imported") : T("未齐全", "Incomplete")), Pad ? 17 : 15);
			label.TextColor = all ? UIColor.FromRGB(120, 214, 136) : UIColor.FromRGB(185, 190, 191);
			var line = new UIView { BackgroundColor = UIColor.FromRGB(65, 73, 72) };
			body.AddSubviews(label, line);
			layouts.Add(w => { var h = Math.Max(40, label.SizeThatFits(new CGSize(w, 10000)).Height + 8); label.Frame = new CGRect(0, cursor, w, h); line.Frame = new CGRect(0, cursor + h - 1, w, 1); cursor += (nfloat)h; });
		}
		Group(T("基础游戏资源", "Base Game Resources"), "ra2.mix", "language.mix");
		Group(T("尤里的复仇资源", "Yuri’s Revenge Resources"), "ra2md.mix", "langmd.mix");
		Group(T("遭遇战地图包", "Skirmish Map Archives"), "multi.mix", "multimd.mix");
		Group(T("战役任务包", "Campaign Archives"), "maps01.mix", "maps02.mix", "mapsmd03.mix");
		var statusEnd = layouts.Count;
		var statusViews = body.Subviews.ToHashSet();
		Row(Action(T("选择游戏文件", "Choose Game Files"), chooseFiles, "folder.fill", true),
			Action(T("从电脑导入", "Import from Computer"), computerImport, "desktopcomputer"));
		Row(Action(T("导入存档", "Import Saves"), chooseSaves, "square.and.arrow.down"));

		Separator();
		Text(T("Mod 管理", "Mods"), true);
		Row(Action(T("管理 Mod", "Manage Mods"), () => ShowPage(6), "shippingbox"));
		ArrangeColumns(headingEnd, statusEnd, body.Subviews.Where(v => !statusViews.Contains(v)).ToArray());

	}
	// Reuse native content measurements in two columns, stacking only in narrow windows.
	void ArrangeColumns(int headingEnd, int leftEnd, UIView[] rightViews)
	{
		var left = layouts.Skip(headingEnd).Take(leftEnd - headingEnd).ToArray();
		var right = layouts.Skip(leftEnd).ToArray();
		layouts.RemoveRange(headingEnd, layouts.Count - headingEnd);
		layouts.Add(w =>
		{
			if (w < 620) { foreach (var layout in left.Concat(right)) layout(w); return; }
			var top = cursor;
			var column = (w - 32) / 2;
			foreach (var layout in left) layout(column);
			var bottom = cursor;
			cursor = top;
			foreach (var layout in right) layout(column);
			foreach (var view in rightViews)
			{
				var frame = view.Frame; frame.X += column + 32; view.Frame = frame;
			}
			cursor = (nfloat)Math.Max(bottom, cursor);
		});
	}
	void Maps()
	{
		Text(T("地图管理", "Maps"), true);
		HeadingActions(Action(T("导入地图", "Import Maps"), chooseMaps, "map", true),
			Action(T("检查结果", "Check Results"), showMapReport, "magnifyingglass"));
		Separator();
		Text(T("仅通过兼容性检查的地图会显示在游戏列表中。", "Only maps that pass compatibility checks appear in the game list."));
		Text(T("支持 .map、.mpr、.yrm、.oramap 和地图 ZIP，可一次选择多张地图。", "Select one or more .map, .mpr, .yrm, .oramap files or map ZIP archives."));
		LoadInstalledMaps();
		Text(T("暂存不代表检查通过。待检查及不兼容的地图不会进入可用列表。", "Staging is not acceptance. Pending and incompatible maps stay out of the available list."));
	}
	async void LoadInstalledMaps()
	{
		var generation = pageGeneration;
		var list = Text(T("正在读取已导入地图…", "Loading imported maps…"));
		var result = await Task.Run(() => IosImportedMapInventory.Read(model.SupportPath));
		if (disposed || generation != pageGeneration) return;
		list.Text = result.Count == 0 ? T("尚无已通过检查的第三方地图。", "No accepted custom maps yet.") :
			string.Join("\n\n", result.Select(n => "✓  " + n));
		SetNeedsLayout();
	}
	void License()
	{
		Text(T("许可证", "License"), true);
		var sections = new[] { T("项目许可", "Project License"), T("第三方组件", "Components"), T("资源说明", "Content Notice") };
		Row(sections.Select((label, i) => { var b = Action(label, () => { licenseSection = i; ShowPage(3); }); b.Selected = i == licenseSection; return b; }).ToArray());
		var content = licenseSection == 2 ? strings.LicenseBody : licenseSection == 0 ? ReadLicense("NUKE-HOUR") : "OpenRA\n\n" + ReadLicense("OpenRA") + "\n\nSDL2\n\n" + ReadLicense("SDL2");
		var text = new UITextView { Text = content, Editable = false, Selectable = true, BackgroundColor = UIColor.Clear,
			TextColor = UIColor.FromRGB(238, 235, 224), Font = UIFont.SystemFontOfSize(Pad ? 17 : 15) };
		body.AddSubview(text);
		layouts.Add(w => { var h = Math.Max(140, scroll.Bounds.Height - cursor - 12); text.Frame = new CGRect(0, cursor, w, h); cursor += (nfloat)h + 12; });
		FooterRow(Action(strings.OfficialWebsite, () => Open("https://nukehour.com"), "globe"));
	}
	string ReadLicense(string name)
	{
		try { return File.ReadAllText(Path.Combine(NSBundle.MainBundle.BundlePath, "licenses", name + ".txt")); }
		catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return T("许可文件暂时无法读取，请访问官网查看。", "License file unavailable. Please visit the website."); }
	}
	void Thanks()
	{
		var panel = new UIImageView(IosImporterArtwork.HonorWall) { UserInteractionEnabled = true };
		var panelTitle = IosImporterShell.Label(T("支持者", "Supporters"), Pad ? 24 : 18, true);
		panelTitle.TextAlignment = UITextAlignment.Center;
		var s = new UIScrollView { ClipsToBounds = true, BackgroundColor = UIColor.Clear, ShowsVerticalScrollIndicator = true };
		var labels = IosSupporterRegistry.Supporters.Select(n => IosImporterShell.Label(n.DisplayName, Pad ? 23 : 17)).ToArray();
		foreach (var label in labels) { label.TextAlignment = UITextAlignment.Center; s.AddSubview(label); }
		panel.AddSubviews(panelTitle, s); body.AddSubview(panel); supporterScroll = s;
		layouts.Add(w =>
		{
			var height = Math.Max(150, scroll.Bounds.Height - cursor - 2);
			panel.Frame = new CGRect(0, cursor, w, height);
			var titleHeight = Pad ? 48 : 34;
			panelTitle.Frame = new CGRect(18, 12, w - 36, titleHeight);
			s.Frame = new CGRect(20, titleHeight + 12, w - 40, Math.Max(60, height - titleHeight - 30));
			var columns = Pad && w >= 700 ? 4 : 2;
			var rows = (labels.Length + columns - 1) / columns;
			var rowHeight = Pad ? 56 : 44;
			for (var i = 0; i < labels.Length; i++) labels[i].Frame = new CGRect(i % columns * s.Bounds.Width / columns, i / columns * rowHeight, s.Bounds.Width / columns, rowHeight);
			s.ContentSize = new CGSize(s.Bounds.Width, rows * rowHeight); cursor += (nfloat)height;
		});
		FooterRow(Action(T("支持一下", "Support"), () => Open("https://nukehour.com/supporters#support")));
		if (Window != null) StartRoll();
	}
	void About()
	{
		Text(T("关于 NUKE HOUR", "About NUKE HOUR"), true);
		Text(IosProductVersion.DisplayVersion);
		Row(Action(T("访问官网", "Visit Website"), () => Open("https://nukehour.com/"), "globe"),
			Action(T("许可证", "License"), () => ShowPage(3), "doc.text"));
		Row(Action(T("导出日志", "Export Logs"), () => ShowPage(5), "square.and.arrow.up"));
	}
	void Diagnostics()
	{
		Text(T("导出日志", "Export Logs"), true);
		Text(T("导出诊断文件，便于排查导入或运行问题。", "Export diagnostic files to investigate import or runtime problems."));
		Separator();
		Text(T("资源清单 · 已识别文件及检查结果", "Resource inventory · detected files and validation results"));
		Text(T("导入记录 · 导入过程与失败原因", "Import records · progress and failure details"));
		Text(T("地图检查 · 已记录的兼容性检查结果", "Map checks · recorded compatibility results"));
		Text(T("运行日志 · 已记录的运行信息", "Runtime logs · recorded runtime information"));
		Separator(); FooterRow(Action(T("导出诊断文件", "Export Diagnostics"), exportDiagnostics, "square.and.arrow.up", true));
	}
	static void Open(string url) => UIApplication.SharedApplication.OpenUrl(new NSUrl(url), new UIApplicationOpenUrlOptions(), null);
	public override void LayoutSubviews() { base.LayoutSubviews(); shell.Frame = Bounds; shell.SetNeedsLayout(); shell.LayoutIfNeeded(); }
	void LayoutPage()
	{
		var bounds = shell.Content.Bounds;
		var readingPage = page is IosLauncherPages.Resources or 1 or 2 or IosLauncherPages.About;
		var inset = readingPage ? (nfloat)Math.Min(Pad ? 24 : 16, bounds.Width * .05) : 0;
		var width = (nfloat)Math.Max(1, bounds.Width - 2 * inset);
		var footerHeight = layoutFooter?.Invoke(width) ?? 0;
		// Keep every action reachable even in narrow, short multitasking windows.
		var footerViewport = (nfloat)ImporterShellMetrics.FooterViewport(bounds.Height, footerHeight);
		footer.Frame = new CGRect(inset, bounds.Height - footerViewport, width, footerViewport);
		footer.ContentSize = new CGSize(width, footerHeight);
		scroll.Frame = new CGRect(inset, 0, width, Math.Max(1, bounds.Height - (footerViewport > 0 ? footerViewport + 12 : 0)));
		cursor = 0;
		foreach (var layout in layouts) layout((nfloat)width);
		body.Frame = new CGRect(0, 0, width, cursor); scroll.ContentSize = new CGSize(width, cursor);
	}
	public void UpdateImportPhase(string value) { if (!importing) return; phase = value; if (phaseLabel != null) phaseLabel.Text = value; SetNeedsLayout(); }
	public void UpdateImportProgress(long copied, long total)
	{
		if (!importing || progress == null) return;
		progress.Hidden = total <= 0;
		if (total > 0) { progress.Progress = (float)Math.Clamp(copied / (double)total, 0, 1); if (phaseLabel != null) phaseLabel.Text = $"{phase} · {progress.Progress * 100:0}%"; SetNeedsLayout(); }
	}
	protected override void Dispose(bool disposing) { if (disposing) { disposed = true; pageGeneration++; StopRoll(); } base.Dispose(disposing); }
}
