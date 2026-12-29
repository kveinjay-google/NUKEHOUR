using System.Diagnostics;
using CoreAnimation;
using CoreGraphics;
using UIKit;
using OpenRA.Mods.RA2.Widgets;

namespace OpenRA.iOS;

public readonly record struct IosSupporter(string DisplayName, string Honor);

public static class IosSupporterRegistry
{
	// Add public display names here only after the supporter has granted permission.
	public static IReadOnlyList<IosSupporter> Supporters { get; } = new IosSupporter[]
	{
		new("装殓殇", "SUPPORTER"),
		new("麦麦", "SUPPORTER"),
		new("Imply-", "SUPPORTER"),
		new("Imply_", "SUPPORTER"),
		new("dick", "SUPPORTER"),
		new("咕咕嘎嘎", "SUPPORTER"),
		new("H", "SUPPORTER"),
		new("幸福门窗", "SUPPORTER"),
		new("驴兄", "SUPPORTER"),
		new("djh", "SUPPORTER"),
		new("Ralnw", "SUPPORTER"),
		new("VELPROO", "SUPPORTER"),
		new("小易", "SUPPORTER"),
		new("风月", "SUPPORTER"),
		new("抽象男", "SUPPORTER"),
		new("红色大长嘴", "SUPPORTER"),
		new("平原", "SUPPORTER"),
		new("江衍", "SUPPORTER"),
		new("我热爱的", "SUPPORTER"),
		new("cwx", "SUPPORTER"),
		new("Zhc", "SUPPORTER"),
		new("yanbing2017", "SUPPORTER"),
		new("铲子888", "SUPPORTER"),
		new("Yolo", "SUPPORTER"),
		new("Boris", "SUPPORTER"),
		new("Yuyuyu", "SUPPORTER"),
		new("1111", "SUPPORTER"),
		new("哇哒西蛙", "SUPPORTER"),
		new("寺贰七", "SUPPORTER"),
		new("滑雪侯🏂🏻", "SUPPORTER"),
		new("贺儿", "SUPPORTER"),
		new("山月", "SUPPORTER"),
		new("游械师", "SUPPORTER"),
		new("GGGGGLK", "SUPPORTER"),
		new("ellHam", "SUPPORTER"),
		new("奶龙", "SUPPORTER"),
		new("Axuan", "SUPPORTER"),
		new("平安", "SUPPORTER"),
		new("nne007", "SUPPORTER"),
		new("Lonely", "SUPPORTER"),
		new("Juveniless", "SUPPORTER"),
		new("姜堰刘华强", "SUPPORTER"),
		new("80后族", "SUPPORTER"),
		new("zh c", "SUPPORTER"),
		new("G", "SUPPORTER"),
		new("深秋", "SUPPORTER"),
		new("海阔天空", "SUPPORTER"),
		new("zc", "SUPPORTER"),
		new("xm", "SUPPORTER"),
		new("灯火楼台", "SUPPORTER"),
		new("雨季小水", "SUPPORTER"),
		new("大哥", "SUPPORTER"),
		new("Lucky譚", "SUPPORTER"),
		new("入戏太深", "SUPPORTER"),
		new("舒克", "SUPPORTER"),
		new("Yung", "SUPPORTER"),
		new("Freedoom", "SUPPORTER"),
		new("💰峰轻云淡", "SUPPORTER"),
		new("艾力哥", "SUPPORTER"),
		new("萌新", "SUPPORTER"),
		new("Zsn", "SUPPORTER"),
		new("美食", "SUPPORTER"),
		new("北海", "SUPPORTER"),
		new("小杰", "SUPPORTER"),
		new("美食4", "SUPPORTER"),
		new("姜", "SUPPORTER"),
		new("龙华力宏", "SUPPORTER"),
		new("许", "SUPPORTER"),
		new("Zzz77zzZ", "SUPPORTER"),
	};
}

sealed class IosAcknowledgementsViewController : UIViewController
{
	static readonly UIColor Gold = UIColor.FromRGB(242, 213, 160);
	static readonly UIColor Ivory = UIColor.FromRGB(232, 220, 199);
	readonly bool isPad = UIDevice.CurrentDevice.UserInterfaceIdiom == UIUserInterfaceIdiom.Pad;
	readonly UIImageView backgroundArt = SpecialThanksBackground(
		UIDevice.CurrentDevice.UserInterfaceIdiom);
	readonly UIView titlePlate = new()
	{
		BackgroundColor = UIColor.FromRGBA(31, 18, 14, 232),
		UserInteractionEnabled = false,
	};
	readonly UILabel title;
	readonly UILabel message;
	readonly UILabel privacy;
	readonly UIScrollView scroll = new()
	{
		ShowsVerticalScrollIndicator = true,
		AlwaysBounceVertical = true,
		Bounces = true,
		DirectionalLockEnabled = true,
	};
	readonly UIView scrollContent = new();
	readonly List<UILabel> supporterNames = new();
	readonly UIButton support = new(UIButtonType.System);
	readonly UIButton moreSupporters = new(UIButtonType.System);
	readonly UIButton returnHome = new(UIButtonType.System);
	CADisplayLink? displayLink;
	long lastFrameTicks;
	long resumeAfterTicks;
	nfloat previousRollHeight;

	internal static string SpecialThanksBackgroundAsset(UIUserInterfaceIdiom idiom)
		=> "thanks-v4/honor-wall.png";

	static UIImageView SpecialThanksBackground(UIUserInterfaceIdiom idiom) => new()
	{
		Image = IosImporterArtwork.HonorWall,
		ContentMode = UIViewContentMode.ScaleToFill,
		ClipsToBounds = true,
		UserInteractionEnabled = false,
	};

	public IosAcknowledgementsViewController(IosNativeStrings strings, Action openSupportPage, Action openSupportersPage)
	{
		ArgumentNullException.ThrowIfNull(strings);
		ArgumentNullException.ThrowIfNull(openSupportPage);
		ArgumentNullException.ThrowIfNull(openSupportersPage);

		title = MakeLabel(strings.AcknowledgementsTitle, Gold, isPad ? 34 : 26, true);
		titlePlate.Layer.BorderColor = Gold.CGColor;
		titlePlate.Layer.BorderWidth = 2;
		titlePlate.Layer.CornerRadius = isPad ? 8 : 6;
		message = MakeLabel(strings.AcknowledgementsMessage, Ivory, isPad ? 18 : 14, false);
		privacy = MakeLabel(strings.SupporterPrivacyNote, Ivory, isPad ? 15 : 12, false);

		var names = IosSupporterRegistry.Supporters;
		if (names.Count == 0)
			supporterNames.Add(MakeLabel(strings.SupportersPending, Gold, isPad ? 28 : 22, true));
		else
		{
			foreach (var supporter in names)
				supporterNames.Add(MakeLabel(supporter.DisplayName, Gold, isPad ? 24 : 20, true));
		}

		StyleFooterButton(support, strings.SupportProject);
		support.AccessibilityLabel = strings.SupportProject;
		support.AccessibilityHint = strings.SupportAccessibilityHint;
		support.TouchUpInside += (_, _) => openSupportPage();

		StyleFooterButton(moreSupporters, strings.ViewAllSupporters);
		moreSupporters.AccessibilityLabel = strings.ViewAllSupporters;
		moreSupporters.AccessibilityHint = strings.WebsiteAccessibilityHint;
		moreSupporters.TouchUpInside += (_, _) => openSupportersPage();

		StyleFooterButton(returnHome, strings.ReturnHome);
		returnHome.AccessibilityLabel = strings.ReturnHome;
		returnHome.TouchUpInside += (_, _) => DismissViewController(true, null);
	}

	public override bool PrefersStatusBarHidden() => true;

	public override UIInterfaceOrientationMask GetSupportedInterfaceOrientations()
		=> UIInterfaceOrientationMask.Landscape;

	public override void ViewDidLoad()
	{
		base.ViewDidLoad();
		View!.BackgroundColor = UIColor.Black;
		foreach (var name in supporterNames)
			scrollContent.AddSubview(name);

		scroll.AddSubview(scrollContent);
		View.AddSubviews(backgroundArt, titlePlate, title, message, scroll, privacy,
			support, moreSupporters, returnHome);
	}

	public override void ViewDidAppear(bool animated)
	{
		base.ViewDidAppear(animated);
		lastFrameTicks = 0;
		resumeAfterTicks = Stopwatch.GetTimestamp() + 2 * Stopwatch.Frequency;
		displayLink?.Invalidate();
		displayLink?.Dispose();
		displayLink = CADisplayLink.Create(AdvanceHonorRoll);
		displayLink.AddToRunLoop(Foundation.NSRunLoop.Main, Foundation.NSRunLoopMode.Common);
	}

	public override void ViewWillDisappear(bool animated)
	{
		displayLink?.Invalidate();
		displayLink?.Dispose();
		displayLink = null;
		base.ViewWillDisappear(animated);
	}

	public override void ViewDidLayoutSubviews()
	{
		base.ViewDidLayoutSubviews();
		var bounds = View!.Bounds;
		backgroundArt.Frame = bounds;

		var safe = View.SafeAreaInsets;
		var margin = isPad ? 32 : 20;
		var left = safe.Left + margin;
		var width = bounds.Width - left - safe.Right - margin;
		var top = safe.Top + margin;
		var buttonHeight = isPad ? 56 : 48;
		var buttonTop = bounds.Height - safe.Bottom - margin - buttonHeight;
		titlePlate.Hidden = true;
		message.Hidden = true;
		title.Frame = new CGRect(left, top, width, 44);
		var previousOffset = scroll.ContentOffset.Y;
		scroll.Frame = new CGRect(left, top + 56, width, Math.Max(1, buttonTop - 40 - top - 56));
		scroll.ClipsToBounds = true;
		privacy.Frame = new CGRect(left, buttonTop - 32, width, 24);
		var buttons = new[] { support, moreSupporters, returnHome };
		var buttonWidth = (width - 32) / 3;
		for (var i = 0; i < buttons.Length; i++)
			buttons[i].Frame = new CGRect(left + i * (buttonWidth + 16), buttonTop, buttonWidth, buttonHeight);

		LayoutHonorRoll(previousOffset);
	}

	void LayoutHonorRoll(nfloat previousOffset)
	{
		var width = scroll.Bounds.Width;
		var height = scroll.Bounds.Height;
		var columns = isPad ? 4 : 3;
		var count = (IosSupporterRegistry.Supporters.Count + columns - 1) / columns;
		var rowHeight = (nfloat)SupporterRollMetrics.RowHeight((double)height);
		var offset = SupporterRollMetrics.ResizeOffset((double)previousOffset,
			(double)previousRollHeight, (double)height, count);
		previousRollHeight = height;
		for (var i = 0; i < supporterNames.Count; i++)
		{
			supporterNames[i].Frame = new CGRect(i % columns * width / columns, i / columns * rowHeight, width / columns, rowHeight);
			supporterNames[i].Font = UIFont.SystemFontOfSize(
				(nfloat)Math.Max(1, Math.Min(isPad ? 24 : 20, (double)rowHeight * .68)), UIFontWeight.Bold);
			supporterNames[i].ClipsToBounds = true;
		}

		var contentHeight = count == 0 ? height :
			(nfloat)SupporterRollMetrics.CycleHeight(count, (double)height) + height;
		scrollContent.Frame = new CGRect(0, 0, width, contentHeight);
		scroll.ContentSize = scrollContent.Bounds.Size;
		// UIKit can relayout while scrolling. Preserve the current row instead of restarting.
		if (!scroll.Dragging && !scroll.Decelerating)
			scroll.ContentOffset = new CGPoint(0, offset);
	}

	void AdvanceHonorRoll()
	{
		var now = Stopwatch.GetTimestamp();
		var elapsed = lastFrameTicks == 0 ? 0 : Math.Min(0.1,
			(double)(now - lastFrameTicks) / Stopwatch.Frequency);
		lastFrameTicks = now;
		if (scroll.Dragging || scroll.Decelerating)
		{
			resumeAfterTicks = now + 8 * Stopwatch.Frequency;
			return;
		}

		// A person exploring the page, or using VoiceOver, controls the roll.
		if (now < resumeAfterTicks || UIAccessibility.IsVoiceOverRunning ||
			IosSupporterRegistry.Supporters.Count == 0 || scroll.Bounds.Height <= 0)
			return;

		var next = SupporterRollMetrics.Advance((double)scroll.ContentOffset.Y,
			(IosSupporterRegistry.Supporters.Count + (isPad ? 4 : 3) - 1) / (isPad ? 4 : 3), (double)scroll.Bounds.Height, elapsed);
		scroll.ContentOffset = new CGPoint(0, next);
	}

	static CGRect PercentFrame(CGRect bounds, double x, double y, double width, double height)
		=> new(bounds.Width * (nfloat)x, bounds.Height * (nfloat)y,
			bounds.Width * (nfloat)width, bounds.Height * (nfloat)height);

	static UILabel MakeLabel(string text, UIColor color, nfloat size, bool emphasized)
	{
		var label = new UILabel
		{
			Text = text,
			TextColor = color,
			TextAlignment = UITextAlignment.Center,
			Font = UIFont.SystemFontOfSize(size, emphasized ? UIFontWeight.Bold : UIFontWeight.Medium),
			Lines = emphasized ? 1 : 2,
			AdjustsFontSizeToFitWidth = true,
			MinimumScaleFactor = .75f,
			BackgroundColor = UIColor.Clear,
		};
		label.Layer.ShadowColor = UIColor.Black.CGColor;
		label.Layer.ShadowOpacity = .8f;
		label.Layer.ShadowRadius = 3;
		label.Layer.ShadowOffset = new CGSize(0, 2);
		return label;
	}

	static void StyleFooterButton(UIButton button, string title)
	{
		button.SetTitle(title, UIControlState.Normal);
		button.SetTitleColor(UIColor.White, UIControlState.Normal);
		button.TitleLabel!.Font = UIFont.SystemFontOfSize(17, UIFontWeight.Bold);
		button.TitleLabel.AdjustsFontSizeToFitWidth = true;
		button.TitleLabel.MinimumScaleFactor = .75f;
		button.BackgroundColor = UIColor.Clear;
		button.SetBackgroundImage(IosImporterArtwork.Button(0), UIControlState.Normal);
		button.SetBackgroundImage(IosImporterArtwork.Button(1), UIControlState.Highlighted);
		button.Layer.BorderColor = Gold.CGColor;
		button.Layer.BorderWidth = 0;
		button.Layer.CornerRadius = 4;
	}

	static nfloat Max(nfloat a, nfloat b) => a > b ? a : b;
}
