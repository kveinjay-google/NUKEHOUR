using CoreAnimation;
using CoreGraphics;
using Foundation;
using UIKit;

namespace OpenRA.iOS;

// Core Animation runs on the compositor while engine initialization occupies
// the UIKit thread. No percentage is implied before the engine reports a frame.
sealed class IosGameLaunchLoadingView : UIView
{
	readonly UILabel brand;
	readonly UILabel status;
	readonly UILabel initializationNotice;
	readonly UIView track;
	readonly UIView sweep;
	nfloat previousWidth;

	public IosGameLaunchLoadingView(string loadingText, bool tactical)
	{
		BackgroundColor = tactical ? UIColor.FromRGB(15, 30, 42) : UIColor.FromRGB(31, 20, 23);
		brand = new UILabel
		{
			Text = "NUKE HOUR",
			TextColor = UIColor.FromRGB(228, 232, 236),
			TextAlignment = UITextAlignment.Center,
			Font = UIFont.BoldSystemFontOfSize(38),
			AdjustsFontSizeToFitWidth = true,
			MinimumScaleFactor = .6f,
		};
		status = new UILabel
		{
			Text = loadingText,
			TextColor = UIColor.FromRGB(196, 202, 208),
			TextAlignment = UITextAlignment.Center,
			Font = UIFont.SystemFontOfSize(18),
			AdjustsFontSizeToFitWidth = true,
		};
		initializationNotice = new UILabel
		{
			TextColor = UIColor.White,
			TextAlignment = UITextAlignment.Center,
			Font = UIFont.BoldSystemFontOfSize(24),
			Lines = 0,
			Hidden = true,
		};
		track = new UIView { BackgroundColor = UIColor.FromRGB(60, 64, 70), ClipsToBounds = true };
		sweep = new UIView { BackgroundColor = tactical ? UIColor.FromRGB(102, 190, 220) : UIColor.FromRGB(204, 98, 98) };
		track.Layer.CornerRadius = 3;
		sweep.Layer.CornerRadius = 3;
		track.AddSubview(sweep);
		AddSubviews(brand, status, track, initializationNotice);
		IsAccessibilityElement = true;
		AccessibilityLabel = loadingText;
		AccessibilityTraits = UIAccessibilityTrait.UpdatesFrequently;
	}

	public void UpdateImportProgress(string progress, string notice)
	{
		status.Text = progress;
		initializationNotice.Text = notice;
		initializationNotice.Hidden = false;
		AccessibilityLabel = notice + " " + progress;
		SetNeedsLayout();
	}

	public override void LayoutSubviews()
	{
		base.LayoutSubviews();
		var safe = SafeAreaInsets;
		var usableWidth = Math.Max(1, Bounds.Width - safe.Left - safe.Right);
		var usableHeight = Math.Max(1, Bounds.Height - safe.Top - safe.Bottom);
		var width = Math.Min(520, usableWidth * .68);
		var x = safe.Left + (usableWidth - width) / 2;
		var center = safe.Top + usableHeight / 2;
		CATransaction.Begin();
		CATransaction.DisableActions = true;
		brand.Frame = new CGRect(x, center - 68, width, 52);
		track.Frame = new CGRect(x, center + 6, width, 6);
		status.Frame = new CGRect(x, center + 36, width, 30);
		initializationNotice.Frame = new CGRect(safe.Left + usableWidth * .05, center + 82, usableWidth * .9,
			Math.Max(64, Math.Min(100, safe.Top + usableHeight - center - 88)));
		sweep.Frame = new CGRect(0, 0, width * .24, 6);
		CATransaction.Commit();
		if (previousWidth == track.Bounds.Width) return;
		previousWidth = track.Bounds.Width;
		var animation = CABasicAnimation.FromKeyPath("transform.translation.x");
		animation.From = NSNumber.FromDouble(0);
		animation.To = NSNumber.FromDouble((double)(track.Bounds.Width - sweep.Bounds.Width));
		animation.Duration = 1.15;
		animation.AutoReverses = true;
		animation.RepeatCount = float.MaxValue;
		animation.TimingFunction = CAMediaTimingFunction.FromName(CAMediaTimingFunction.EaseInEaseOut);
		sweep.Layer.AddAnimation(animation, "launch-loading-sweep");
	}

	protected override void Dispose(bool disposing)
	{
		if (disposing) sweep.Layer.RemoveAllAnimations();
		base.Dispose(disposing);
	}
}
