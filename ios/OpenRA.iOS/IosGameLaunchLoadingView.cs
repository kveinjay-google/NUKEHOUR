using CoreAnimation;
using CoreGraphics;
using Foundation;
using UIKit;

namespace OpenRA.iOS;

// Core Animation runs on the compositor while engine initialization occupies
// the UIKit thread. No percentage is implied before the engine reports a frame.
sealed class IosGameLaunchLoadingView : UIView
{
	readonly UIImageView poster;
	readonly UILabel brand;
	readonly UILabel status;
	readonly UILabel initializationNotice;
	readonly UIView track;
	readonly UIView sweep;
	nfloat previousWidth;

	public IosGameLaunchLoadingView(string loadingText, bool tactical, UIImage image)
	{
		BackgroundColor = tactical ? UIColor.FromRGB(15, 30, 42) : UIColor.FromRGB(31, 20, 23);
		poster = new UIImageView
		{
			Image = image,
			ContentMode = UIViewContentMode.ScaleAspectFill,
			ClipsToBounds = true,
			UserInteractionEnabled = false,
		};
		brand = new UILabel
		{
			Text = "NUKE HOUR",
			TextColor = UIColor.FromRGB(246, 214, 121),
			TextAlignment = UITextAlignment.Center,
			Font = UIFont.BoldSystemFontOfSize(38),
			AdjustsFontSizeToFitWidth = true,
			MinimumScaleFactor = .6f,
		};
		status = new UILabel
		{
			Text = loadingText,
			TextColor = UIColor.White,
			TextAlignment = UITextAlignment.Center,
			Font = UIFont.SystemFontOfSize(18),
			AdjustsFontSizeToFitWidth = true,
		};
		initializationNotice = new UILabel
		{
			TextColor = UIColor.White,
			TextAlignment = UITextAlignment.Center,
			Font = UIFont.BoldSystemFontOfSize(18),
			Lines = 0,
			Hidden = true,
		};
		track = new UIView { BackgroundColor = UIColor.FromRGB(60, 64, 70), ClipsToBounds = true };
		sweep = new UIView { BackgroundColor = tactical ? UIColor.FromRGB(102, 190, 220) : UIColor.FromRGB(204, 98, 98) };
		track.Layer.CornerRadius = 3;
		sweep.Layer.CornerRadius = 3;
		track.AddSubview(sweep);
		foreach (var label in new[] { brand, status, initializationNotice })
		{
			label.ShadowColor = UIColor.Black;
			label.ShadowOffset = new CGSize(0, 1);
		}
		AddSubviews(poster, brand, status, track, initializationNotice);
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
		var width = usableWidth * .6;
		var x = safe.Left + (usableWidth - width) / 2;
		var trackY = safe.Top + usableHeight * .8;
		var titleY = safe.Top + usableHeight / 12;
		CATransaction.Begin();
		CATransaction.DisableActions = true;
		poster.Frame = Bounds;
		brand.Frame = new CGRect(x, titleY, width, 52);
		track.Frame = new CGRect(x, trackY, width, 6);
		status.Frame = new CGRect(x, trackY - 40, width, 30);
		var noticeHeight = Math.Max(0, Math.Min(90, trackY - titleY - 104));
		initializationNotice.Frame = new CGRect(safe.Left + usableWidth * .05, trackY - 46 - noticeHeight,
			usableWidth * .9, noticeHeight);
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
		if (disposing)
		{
			sweep.Layer.RemoveAllAnimations();
			poster.Image = null;
			poster.RemoveFromSuperview();
			poster.Dispose();
		}
		base.Dispose(disposing);
	}
}
