using CoreGraphics;
using UIKit;

namespace OpenRA.iOS;

class IosImporterDocumentViewController : UIViewController
{
	readonly bool chinese;
	readonly string heading, body;
	readonly int selected;
	readonly IosImporterShell shell;
	readonly UILabel title;
	readonly UITextView text = new() { Editable = false, Selectable = true, BackgroundColor = UIColor.Clear };
	readonly List<UIButton> actions = new();
	public Action<int>? Navigate { get; set; }
	public IosImporterDocumentViewController(bool chinese, string heading, string body, int selected)
	{
		this.chinese = chinese; this.heading = heading; this.body = body; this.selected = selected;
		shell = new IosImporterShell(chinese, selected);
		title = IosImporterShell.Label(heading, shell.Tablet ? 24 : 19, true);
		shell.Navigate = index => DismissViewController(true, () => Navigate?.Invoke(index));
		ModalPresentationStyle = UIModalPresentationStyle.FullScreen;
	}
	protected UIButton AddAction(string label, Action action, bool primary = false)
	{
		var b = IosImporterShell.Button(label, action, primary);
		actions.Add(b); return b;
	}
	public override bool PrefersStatusBarHidden() => true;
	public override UIInterfaceOrientationMask GetSupportedInterfaceOrientations() => UIInterfaceOrientationMask.Landscape;
	public override void ViewDidLoad()
	{
		base.ViewDidLoad(); View!.BackgroundColor = UIColor.Black;
		text.Text = body; text.TextColor = UIColor.FromRGB(231, 231, 221);
		text.Font = UIFont.SystemFontOfSize(shell.Tablet ? 18 : 16);
		text.AdjustsFontForContentSizeCategory = true;
		AddAction(chinese ? "返回" : "Back", () => DismissViewController(true, null));
		shell.Content.AddSubviews(title, text);
		foreach (var b in actions) shell.Content.AddSubview(b);
		shell.ContentLayout = () =>
		{
			var w = shell.Content.Bounds.Width; var h = shell.Content.Bounds.Height;
			title.Frame = new CGRect(0, 0, w, 38);
			text.Frame = new CGRect(0, 44, w, Math.Max(1, h - 52 - shell.ButtonHeight));
			var bw = (w - (actions.Count - 1) * 10) / actions.Count;
			for (var i = 0; i < actions.Count; i++) actions[i].Frame = new CGRect(i * (bw + 10), h - shell.ButtonHeight, bw, shell.ButtonHeight);
		};
		View.AddSubview(shell);
	}
	public override void ViewDidLayoutSubviews()
	{
		base.ViewDidLayoutSubviews();
		shell.Frame = View!.Bounds;
		shell.SetNeedsLayout(); shell.LayoutIfNeeded();
	}
}
