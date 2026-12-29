using CoreGraphics;
using Foundation;
using GameController;
using UIKit;
using OpenRA;

namespace OpenRA.iOS;

sealed class IosMouseConnectionMonitor : IDisposable
{
	readonly NSObject connected;
	readonly NSObject disconnected;
	public IosMouseConnectionMonitor()
	{
		connected = GCMouse.Notifications.ObserveDidConnect((_, _) => Refresh());
		disconnected = GCMouse.Notifications.ObserveDidDisconnect((_, _) => Refresh());
		Refresh();
	}
	public void Refresh() => ExternalMousePolicy.Connected = GCMouse.Mice.Length != 0;
	public void Dispose() { connected.Dispose(); disconnected.Dispose(); ExternalMousePolicy.Connected = false; }
}

sealed class IosMouseSettingsViewController : UIViewController
{
	readonly List<UIButton> buttons = new();
	readonly List<Func<string>> labels = new();
	readonly UIScrollView scroll = new();
	readonly UILabel heading = new();
	readonly UIButton back = new(UIButtonType.System);
	readonly bool chinese = IosNativeLanguage.Resolve(Path.Combine(Platform.SupportDir, "settings.yaml")).EffectiveLanguage.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
	string T(string cn, string en) => chinese ? cn : en;
	GameSettings Settings => Game.Settings.Game;
	public override bool PrefersStatusBarHidden() => true;
	public override UIInterfaceOrientationMask GetSupportedInterfaceOrientations() => UIInterfaceOrientationMask.Landscape;
	public override void ViewDidLoad()
	{
		base.ViewDidLoad();
		View!.BackgroundColor = UIColor.FromRGB(25, 29, 33);
		heading.Text = T("键鼠 · 鼠标设置", "Keyboard & Mouse · Mouse settings");
		heading.Font = UIFont.BoldSystemFontOfSize(26); heading.TextColor = UIColor.FromRGB(242, 213, 160);
		View.AddSubviews(heading, scroll, back);
		back.SetTitle(T("返回", "Back"), UIControlState.Normal); back.TouchUpInside += (_, _) => DismissViewController(true, null);
		Add(() => T("操作模式：", "Input mode: ") + new[] { T("自动检测", "Automatic"), T("触控", "Touch"), T("鼠标", "Mouse") }[Math.Clamp(Settings.ExternalMouseMode, 0, 2)], () => Settings.ExternalMouseMode = (Math.Clamp(Settings.ExternalMouseMode, 0, 2) + 1) % 3);
		Add(() => T("左键：", "Left button: ") + ButtonName(Settings.ExternalMouseLeft), () => CycleButton(1));
		Add(() => T("右键：", "Right button: ") + ButtonName(Settings.ExternalMouseRight), () => CycleButton(3));
		Add(() => T("中键：", "Middle button: ") + ButtonName(Settings.ExternalMouseMiddle), () => CycleButton(2));
		Add(() => T("操作习惯：", "Control scheme: ") + (Settings.UseClassicMouseStyle ? T("经典左键操作", "Classic left-click") : T("现代右键操作", "Modern right-click")), () => Settings.UseClassicMouseStyle = !Settings.UseClassicMouseStyle);
		Add(() => T("滚轮方向：", "Wheel direction: ") + (Settings.ExternalMouseInvertWheel ? T("反向", "Reversed") : T("正常", "Normal")), () => Settings.ExternalMouseInvertWheel = !Settings.ExternalMouseInvertWheel);
		Add(() => T("边缘卷屏：", "Edge scrolling: ") + (Settings.ViewportEdgeScroll ? T("开启", "On") : T("关闭", "Off")), () => Settings.ViewportEdgeScroll = !Settings.ViewportEdgeScroll);
		Add(() => T("卷屏速度：", "Scroll speed: ") + Settings.ViewportEdgeScrollStep, () => Settings.ViewportEdgeScrollStep = Settings.ViewportEdgeScrollStep >= 40 ? 10 : Settings.ViewportEdgeScrollStep + 10);
		Add(() => T("重置按键与检测模式", "Reset buttons and detection"), () => { Settings.ExternalMouseMode = 0; Settings.ExternalMouseLeft = 1; Settings.ExternalMouseMiddle = 2; Settings.ExternalMouseRight = 3; Settings.ExternalMouseInvertWheel = false; });
		Add(() => T("侧键 4 / 5：返回快捷键列表，选择功能后按下侧键进行绑定。", "Side buttons 4 / 5: choose a command in the hotkey list, then press a side button."), () => { });
	}
	void CycleButton(int physical)
	{
		var values = new[] { Settings.ExternalMouseLeft, Settings.ExternalMouseMiddle, Settings.ExternalMouseRight };
		var index = physical - 1;
		var previous = values[index];
		var next = Math.Clamp(previous, 1, 3) % 3 + 1;
		for (var i = 0; i < values.Length; i++)
			if (i != index && values[i] == next) values[i] = previous;
		values[index] = next;
		Settings.ExternalMouseLeft = values[0]; Settings.ExternalMouseMiddle = values[1]; Settings.ExternalMouseRight = values[2];
	}
	string ButtonName(int value) => value switch { 2 => T("中键功能", "Middle-click"), 3 => T("右键功能", "Right-click"), _ => T("左键功能", "Left-click") };
	void Add(Func<string> label, Action change)
	{
		var b = new UIButton(UIButtonType.System); b.BackgroundColor = UIColor.FromRGB(43, 49, 55); b.SetTitleColor(UIColor.White, UIControlState.Normal);
		b.TitleLabel!.Font = UIFont.SystemFontOfSize(18); b.TitleLabel.Lines = 2; b.TitleLabel.TextAlignment = UITextAlignment.Center;
		b.TouchUpInside += (_, _) => { change(); Game.RunAfterTick(() => Game.Settings.Save()); Refresh(); };
		buttons.Add(b); labels.Add(label); scroll.AddSubview(b); Refresh();
	}
	void Refresh() { for (var i = 0; i < buttons.Count; i++) buttons[i].SetTitle(labels[i](), UIControlState.Normal); }
	public override void ViewDidLayoutSubviews()
	{
		base.ViewDidLayoutSubviews(); var b = View!.Bounds; var inset = View.SafeAreaInsets;
		heading.Frame = new CGRect(inset.Left + 20, inset.Top + 12, b.Width - inset.Left - inset.Right - 130, 42);
		back.Frame = new CGRect(b.Width - inset.Right - 110, inset.Top + 12, 90, 42);
		scroll.Frame = new CGRect(inset.Left + 20, inset.Top + 66, b.Width - inset.Left - inset.Right - 40, b.Height - inset.Top - inset.Bottom - 80);
		var cols = scroll.Bounds.Width > 800 ? 3 : 2; var w = (scroll.Bounds.Width - 12 * (cols - 1)) / cols;
		for (var i = 0; i < buttons.Count; i++) buttons[i].Frame = new CGRect(i % cols * (w + 12), i / cols * 82, w, 70);
		scroll.ContentSize = new CGSize(scroll.Bounds.Width, (buttons.Count + cols - 1) / cols * 82);
	}
}
