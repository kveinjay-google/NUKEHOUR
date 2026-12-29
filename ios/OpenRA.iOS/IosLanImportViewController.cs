using CoreGraphics;
using Foundation;
using OpenRA.Mods.RA2.Content;
using UIKit;
using WebKit;

namespace OpenRA.iOS;

public sealed class IosLanImportViewController : UIViewController
{
	readonly LanImportServer receiver;
	readonly bool chinese;
	readonly Action stopReceiving;
	readonly UIScrollView scroll = new();
	readonly UIView panel = new();
	IosImporterShell shell = null!;
	readonly UILabel title = new();
	readonly UILabel introduction = new();
	readonly UILabel address = new();
	readonly UILabel status = new();
	readonly UILabel reminder = new();
	readonly UIProgressView progress = new(UIProgressViewStyle.Default);
	UIButton copy = null!;
	UIButton stop = null!;
	NSTimer? timer;
	NSObject? foregroundObserver;
	bool previousIdleTimerDisabled;
	bool idleTimerCaptured;
	bool stopping;
	bool restored;
	DateTime transferStart = DateTime.UtcNow;

	public IosLanImportViewController(LanImportServer receiver, bool chinese, Action stopReceiving)
	{
		this.receiver = receiver;
		this.chinese = chinese;
		this.stopReceiving = stopReceiving;
		ModalPresentationStyle = UIModalPresentationStyle.FullScreen;
		ModalInPresentation = true;
	}

	public override UIInterfaceOrientationMask GetSupportedInterfaceOrientations() => UIInterfaceOrientationMask.Landscape;

	public override void ViewDidLoad()
	{
		base.ViewDidLoad();
		View!.BackgroundColor = UIColor.FromRGB(10, 16, 24);
		panel.BackgroundColor = UIColor.Clear;
		panel.Layer.BorderWidth = 2;
		panel.Layer.BorderColor = UIColor.FromRGB(2, 6, 10).CGColor;
		shell = new IosImporterShell(chinese, actions: new (string, string, string, Action)[]
		{
			(chinese ? "查看帮助" : "Help", "book", "lan-import-help", ShowCopyHelp),
			(chinese ? "返回" : "Back", "chevron.left", "lan-import-back", stopReceiving),
		});
		View.AddSubview(shell);
		shell.Content.AddSubview(panel);
		panel.AddSubview(scroll);
		foreach (var label in new[] { title, introduction, address, status, reminder })
		{
			label.Lines = 0;
			label.TextColor = UIColor.FromRGB(220, 226, 228);
			label.Font = UIFont.SystemFontOfSize(15);
			if (label == introduction || label == status || label == reminder) scroll.AddSubview(label);
			else panel.AddSubview(label);
		}
		title.Font = UIFont.BoldSystemFontOfSize(25);
		title.Text = receiver.IsRepublic ? (chinese ? "导入共和国之辉" : "Import Republic Mod") : (chinese ? "从电脑导入" : "Import from Computer");
		introduction.Text = chinese
			? "电脑和本设备连接同一个 Wi-Fi，也可以让电脑连接本手机的个人热点；使用 iPad 时，让电脑与 iPad 都连接同一部手机的热点。先连接网络，再开启本页。在电脑浏览器打开下方完整地址，选择文件夹或多个文件后开始导入。"
			: "Connect your computer and this device to the same Wi-Fi, or connect your computer to this phone’s Personal Hotspot. For iPad, connect both devices to the same phone hotspot. Connect first, then open this page. Open the complete address below in a computer browser, then select a folder or multiple files.";
		if (!receiver.IsRepublic) introduction.Text += chinese ? "\n此入口用于原版资源。共和国之辉请从 Mod 管理 → 导入共和国之辉 Mod → 从电脑导入进入。" : "\nThis entry imports base resources. For Republic, open Mods → Import Republic Mod → From Computer.";
		if (receiver.IsRepublic) introduction.Text += chinese ? "\n请选择完整 GHra2 文件夹（包含 expand01.mix）。文件独立存入 Mod 目录；成功后到 Mod 管理选择使用。" : "\nSelect the complete GHra2 folder including expand01.mix. Files stay in separate Mod storage; select it in Mods after import.";
		address.Font = UIFont.SystemFontOfSize(23, UIFontWeight.Semibold);
		address.TextColor = UIColor.FromRGB(225, 200, 132);
		address.Text = receiver.ShareUrl;
		address.AccessibilityIdentifier = "lan-import-url";
		reminder.Text = chinese
			? "保持程序在前台运行，屏幕亮起。复制地址去微信发送后，记得返回本应用，再让电脑开始上传。请允许本应用访问“本地网络”。"
			: "Keep NUKE HOUR in the foreground with the screen awake while receiving. After sharing the address through WeChat, return to this app before starting the upload. Allow Local Network access when prompted.";
		reminder.TextColor = UIColor.FromRGB(255, 218, 146);
		reminder.BackgroundColor = UIColor.FromRGB(49, 40, 25);
		reminder.Font = UIFont.SystemFontOfSize(15, UIFontWeight.Semibold);
		copy = IosImporterShell.Button(chinese ? "复制地址" : "Copy Address", () =>
		{
			UIPasteboard.General.String = receiver.ShareUrl;
			status.Text = chinese ? "地址已复制。发到微信后请返回这里。" : "Address copied. Return here after sharing it.";
		}, icon: "doc.on.doc");
		stop = IosImporterShell.Button(chinese ? "停止接收" : "Stop Receiving", stopReceiving, icon: "stop.circle");
		copy.AccessibilityIdentifier = "lan-import-copy";
		stop.AccessibilityIdentifier = "lan-import-stop";
		panel.AddSubviews(copy, stop);
		progress.ProgressTintColor = UIColor.FromRGB(212, 185, 118);
		panel.AddSubview(progress);
		previousIdleTimerDisabled = UIApplication.SharedApplication.IdleTimerDisabled;
		idleTimerCaptured = true;
		UIApplication.SharedApplication.IdleTimerDisabled = true;
		timer = NSTimer.CreateRepeatingScheduledTimer(TimeSpan.FromSeconds(.5), _ => UpdateStatus());
		foregroundObserver = NSNotificationCenter.DefaultCenter.AddObserver(UIApplication.WillEnterForegroundNotification, _ =>
		{
			// Sharing in WeChat preserves this exact URL and token. iOS may suspend network
			// work in the background; receiving resumes when the user returns here.
			UpdateStatus();
		});
		UpdateStatus();
	}

	void ShowCopyHelp()
	{
		var guide = new UIViewController { Title = chinese ? "复制与导入帮助" : "Copy & Import Help" };
		var web = new WKWebView(CGRect.Empty, new WKWebViewConfiguration());
		guide.View = web;
		web.LoadHtmlString(LanImportHelpPage.DeviceHtml(chinese), new NSUrl("about:blank"));
		guide.NavigationItem.RightBarButtonItem = new UIBarButtonItem(UIBarButtonSystemItem.Done,
			(_, _) => guide.DismissViewController(true, null));
		var modal = new UINavigationController(guide) { ModalPresentationStyle = UIModalPresentationStyle.FullScreen };
		modal.NavigationBar.BarStyle = UIBarStyle.Black;
		modal.NavigationBar.TintColor = UIColor.FromRGB(239, 236, 224);
		PresentViewController(modal, true, null);
	}

	public override void ViewDidLayoutSubviews()
	{
		base.ViewDidLayoutSubviews();
		shell.Frame = View!.Bounds;
		shell.SetNeedsLayout(); shell.LayoutIfNeeded();
		panel.Frame = shell.Content.Bounds;
		var phone = UIDevice.CurrentDevice.UserInterfaceIdiom == UIUserInterfaceIdiom.Phone;
		var width = panel.Bounds.Width;
		var heading = phone ? 36 : 46;
		title.Font = UIFont.BoldSystemFontOfSize(phone ? 19 : 25);
		title.Frame = new CGRect(0, 0, width, heading);
		address.Font = UIFont.SystemFontOfSize(phone ? 16 : 23, UIFontWeight.Semibold);
		address.Frame = new CGRect(0, heading + 8, width, 44);
		var buttonHeight = phone ? 44 : 52;
		var y = heading + 58;
		var bw = (width - 12) / 2;
		copy.Frame = new CGRect(0, y, bw, buttonHeight);
		stop.Frame = new CGRect(bw + 12, y, bw, buttonHeight);
		y += buttonHeight + 12;
		progress.Frame = new CGRect(0, y, width, 5); y += 15;
		scroll.Frame = new CGRect(0, y, width, Math.Max(1, panel.Bounds.Height - y));
		nfloat cy = 0;
		foreach (var label in new[] { reminder, introduction, status })
		{
			var h = label.SizeThatFits(new CGSize(width, 100000)).Height;
			label.Frame = new CGRect(0, cy, width, h); cy += h + 16;
		}
		scroll.ContentSize = new CGSize(width, cy);
	}

	void UpdateStatus()
	{
		if (stopping) return;
		var state = receiver.GetStatus();
		if (state.ReceivedBytes == 0) transferStart = DateTime.UtcNow;
		var speed = state.ReceivedBytes / Math.Max(1, (DateTime.UtcNow - transferStart).TotalSeconds);
		var eta = state.TotalBytes > 0 && speed > 0 ? Math.Max(0, Math.Ceiling((state.TotalBytes - state.ReceivedBytes) / speed)) : 0;
		if (state.State == "receiving")
			status.Text = chinese
				? $"已接收 {state.Files} 个文件 · {state.ReceivedBytes / 1048576d:F1} MB · {speed / 1048576:F1} MB/s · ETA {eta:F0}s\n{(state.ActiveUploads > 0 ? "正在接收：" + state.Message : "等待电脑上传或开始导入") }"
				: $"{state.Files} files · {state.ReceivedBytes / 1048576d:F1} MB · {speed / 1048576:F1} MB/s · ETA {eta:F0}s\n{(state.ActiveUploads > 0 ? state.Message : "Waiting for uploads or Start Import on computer")}";
		else status.Text = state.Message;
		View?.SetNeedsLayout();
		if (state.TotalBytes > 0) progress.Progress = (float)Math.Clamp((double)(state.State == "receiving" ? state.ReceivedBytes : state.CompletedBytes) / state.TotalBytes, 0, 1);
		if (state.State == "complete")
		{
			progress.Progress = 1;
			stop.SetTitle(chinese ? "完成，返回" : "Done — Return", UIControlState.Normal);
		}
	}

	public void ShowStopping()
	{
		stopping = true;
		copy.Enabled = stop.Enabled = false;
		shell.SetNavigationEnabled(false);
		status.Text = chinese ? "正在停止并清理临时文件…" : "Stopping and cleaning temporary files…";
	}

	protected override void Dispose(bool disposing)
	{
		if (disposing && !restored)
		{
			restored = true;
			timer?.Invalidate(); timer?.Dispose(); timer = null;
			if (foregroundObserver != null) { NSNotificationCenter.DefaultCenter.RemoveObserver(foregroundObserver); foregroundObserver.Dispose(); foregroundObserver = null; }
			if (idleTimerCaptured) UIApplication.SharedApplication.IdleTimerDisabled = previousIdleTimerDisabled;
		}
		base.Dispose(disposing);
	}
}
