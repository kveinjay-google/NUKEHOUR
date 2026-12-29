using Foundation;
using UIKit;

namespace OpenRA.iOS;

// Deliberately native and independent of game artwork, textures, and the renderer.
sealed class IosFailureView : UIView
{
	readonly UIScrollView scroll = new();
	readonly UIStackView stack = new() { Axis = UILayoutConstraintAxis.Vertical, Spacing = 12 };
	readonly UITextView details = new();
	readonly UILabel feedback = new();
	readonly IosFailureReport report;
	readonly bool chinese;
	readonly UIViewController presenter;
	readonly string diagnosticsDirectory;

	public IosFailureView(IosFailureReport report, bool chinese, UIViewController presenter, string diagnosticsDirectory)
	{
		this.report = report;
		this.chinese = chinese;
		this.presenter = presenter;
		this.diagnosticsDirectory = diagnosticsDirectory;
		BackgroundColor = UIColor.FromRGB(20, 22, 25);
		Layer.BorderWidth = 2;
		Layer.BorderColor = UIColor.Black.CGColor;
		ClipsToBounds = true;

		var title = report.Phase switch
		{
			"gameplay" => Text("对局意外中断", "Match interrupted"),
			"loading" => Text("对局加载失败", "Match could not load"),
			"menu" => Text("游戏发生错误", "Game error"),
			_ => Text("NUKE HOUR 无法启动", "NUKE HOUR could not start")
		};
		AddLabel(title, UIFontTextStyle.Title2);
		AddLabel(Text("错误代码：", "Error code: ") + report.Failure.Code, UIFontTextStyle.Headline);
		AddLabel(Text("具体异常：", "Exception: ") + report.Reason, UIFontTextStyle.Body);
		AddLabel(Advice(report.Failure.Category), UIFontTextStyle.Body);
		AddLabel(Text("故障编号：", "Report ID: ") + report.Id, UIFontTextStyle.Footnote);
		AddLabel(Text("一次导出包含故障摘要与运行日志的诊断包；缺失或截断会明确标注。发送前请检查内容，不会自动上传。",
			"Export one package with the failure report and runtime logs. Missing or truncated data is marked. Review before sharing; nothing is uploaded automatically."), UIFontTextStyle.Footnote);
		AddButton(Text("导出完整诊断包…", "Export Full Diagnostics…"), ExportReport);
		AddButton(Text("复制错误摘要", "Copy error summary"), CopyReport);
		var expand = AddButton(Text("展开详细日志", "Show diagnostic details"), () => { });
		expand.TouchUpInside += (_, _) =>
		{
			details.Hidden = !details.Hidden;
			expand.SetTitle(details.Hidden ? Text("展开详细日志", "Show diagnostic details") : Text("收起详细日志", "Hide diagnostic details"), UIControlState.Normal);
			if (!details.Hidden && string.IsNullOrEmpty(details.Text))
				details.Text = report.Text;
		};
		details.Editable = false;
		details.Selectable = true;
		details.Hidden = true;
		details.TextColor = UIColor.White;
		details.BackgroundColor = UIColor.FromRGB(8, 10, 12);
		details.Font = UIFont.GetPreferredFontForTextStyle(UIFontTextStyle.Footnote);
		details.AdjustsFontForContentSizeCategory = true;
		details.TranslatesAutoresizingMaskIntoConstraints = false;
		var detailHeight = details.HeightAnchor.ConstraintEqualTo(240);
		detailHeight.Priority = 999;
		detailHeight.Active = true;
		stack.AddArrangedSubview(details);
		feedback.Lines = 0;
		feedback.TextColor = UIColor.FromRGB(246, 202, 92);
		feedback.Font = UIFont.GetPreferredFontForTextStyle(UIFontTextStyle.Body);
		feedback.AdjustsFontForContentSizeCategory = true;
		stack.AddArrangedSubview(feedback);
		AddLabel(Text("请重新打开应用。反馈时一并说明发生错误前的操作。", "Restart the app. When reporting, describe what happened immediately before the failure."), UIFontTextStyle.Body);

		AddSubview(scroll);
		scroll.AddSubview(stack);
		scroll.AlwaysBounceVertical = true;
		scroll.TranslatesAutoresizingMaskIntoConstraints = false;
		stack.TranslatesAutoresizingMaskIntoConstraints = false;
		NSLayoutConstraint.ActivateConstraints(new[]
		{
			scroll.LeadingAnchor.ConstraintEqualTo(SafeAreaLayoutGuide.LeadingAnchor, 16),
			scroll.TrailingAnchor.ConstraintEqualTo(SafeAreaLayoutGuide.TrailingAnchor, -16),
			scroll.TopAnchor.ConstraintEqualTo(SafeAreaLayoutGuide.TopAnchor, 12),
			scroll.BottomAnchor.ConstraintEqualTo(SafeAreaLayoutGuide.BottomAnchor, -12),
			stack.LeadingAnchor.ConstraintEqualTo(scroll.ContentLayoutGuide.LeadingAnchor),
			stack.TrailingAnchor.ConstraintEqualTo(scroll.ContentLayoutGuide.TrailingAnchor),
			stack.TopAnchor.ConstraintEqualTo(scroll.ContentLayoutGuide.TopAnchor),
			stack.BottomAnchor.ConstraintEqualTo(scroll.ContentLayoutGuide.BottomAnchor),
			stack.WidthAnchor.ConstraintEqualTo(scroll.FrameLayoutGuide.WidthAnchor)
		});
	}

	// SafeAreaLayoutGuide updates with SafeAreaInsets on rotation and device changes.
	string Text(string zh, string en) => chinese ? zh : en;

	string Advice(IosStartupFailureCategory category) => category switch
	{
		IosStartupFailureCategory.Memory => Text(
			"发生内存分配失败。请重启应用，暂时减少地图规模或参战单位，并提交日志。",
			"A memory allocation failed. Restart the app, try a smaller map or fewer units, and share the report."),
		IosStartupFailureCategory.Graphics => Text(
			"发生图形相关异常。请重启应用，并提交日志中的设备型号和具体异常。",
			"A graphics-related exception occurred. Restart the app and share the report with device details."),
		IosStartupFailureCategory.Map => Text(
			"地图加载出现异常。请尝试另一张地图，并提交出错地图与诊断日志。",
			"Map loading failed. Try another map and report the affected map with these diagnostics."),
		IosStartupFailureCategory.Content => Text(
			"资源读取或内容处理出现异常。请根据具体异常核对资源文件状态，并提交日志。",
			"Resource reading or content processing failed. Check Resource Status using the exception details, and share the report."),
		IosStartupFailureCategory.Network => Text(
			"连接或会话出现异常。请重新建立对局；再次发生时提交诊断日志。",
			"A connection or session error occurred. Start a new session and share diagnostics if it recurs."),
		IosStartupFailureCategory.Runtime => Text(
			"运行时执行出现异常。请重启应用，并提交游戏版本与诊断日志。",
			"A runtime execution error occurred. Restart the app and share the game version and report."),
		_ => Text("尚未识别具体原因。请导出诊断包提供给开发者；此代码不代表内存不足。",
			"The cause has not yet been identified. Copy the diagnostic report for the developer; this code does not establish a memory failure.")
	};

	void AddLabel(string text, UIFontTextStyle style)
	{
		stack.AddArrangedSubview(new UILabel
		{
			Text = text, Lines = 0, TextColor = UIColor.White,
			Font = UIFont.GetPreferredFontForTextStyle(style), AdjustsFontForContentSizeCategory = true
		});
	}

	UIButton AddButton(string title, Action action)
	{
		var button = new UIButton(UIButtonType.System);
		button.SetTitle(title, UIControlState.Normal);
		button.SetTitleColor(UIColor.White, UIControlState.Normal);
		button.BackgroundColor = UIColor.FromRGB(50, 58, 68);
		button.TitleLabel!.Font = UIFont.GetPreferredFontForTextStyle(UIFontTextStyle.Headline);
		button.TitleLabel.AdjustsFontForContentSizeCategory = true;
		button.TitleLabel.Lines = 0;
		button.ContentEdgeInsets = new UIEdgeInsets(12, 12, 12, 12);
		button.HeightAnchor.ConstraintGreaterThanOrEqualTo(48).Active = true;
		button.TouchUpInside += (_, _) => action();
		stack.AddArrangedSubview(button);
		return button;
	}

	void CopyReport()
	{
		try
		{
			UIPasteboard.General.String = report.Text;
			feedback.Text = Text("错误摘要已复制。排查问题请同时使用导出诊断包。", "Report copied. Paste it into your message to the developer.");
		}
		catch
		{
			feedback.Text = Text("复制失败，请尝试导出日志文件。", "Copy failed. Try exporting the report file.");
		}
	}

	void ExportReport()
	{
		try
		{
			var supportDirectory = Path.GetFullPath(Path.Combine(diagnosticsDirectory, "..", ".."));
			if (!IosFailureArchive.TryPersist(report, supportDirectory, out var path) || path == null)
			{
				feedback.Text = Text("无法写入日志文件，请使用复制功能。", "Could not write the report. Use Copy instead.");
				return;
			}

			var share = new UIActivityViewController(new NSObject[] { NSUrl.FromFilename(path) }, null);
			if (share.PopoverPresentationController is { } popover)
			{
				popover.SourceView = this;
				popover.SourceRect = Bounds;
				popover.PermittedArrowDirections = UIPopoverArrowDirection.Any;
			}

			share.CompletionWithItemsHandler = (_, completed, _, error) =>
				feedback.Text = error != null ? Text("导出失败，请使用复制功能。", "Export failed. Use Copy instead.") :
				completed ? Text("日志已导出。", "Report exported.") : Text("已取消导出。", "Export cancelled.");
			presenter.PresentViewController(share, true, null);
		}
		catch
		{
			feedback.Text = Text("无法导出日志，请使用复制功能。", "Could not export the report. Use Copy instead.");
		}
	}
}
