using CoreGraphics;
using Foundation;
using UIKit;

namespace OpenRA.iOS;

// Atlas artwork contains no labels. UIKit owns language, accessibility and every interaction.
static class IosImporterArt
{
	static readonly Dictionary<string, UIImage> Images = new();
	static string Asset(string name) => Path.Combine(NSBundle.MainBundle.BundlePath, "mods/ra2/uibits/importer-v2", name + ".png");
	static UIImage? Slice(string sheet, string key, CGRect fraction, int scale = 3)
	{
		if (Images.TryGetValue(key, out var cached)) return cached;
		using var source = IosNativeArtwork.Load(Asset(sheet));
		if (source?.CGImage is not { } cg) return null;
		using var crop = cg.WithImageInRect(new CGRect(fraction.X * cg.Width, fraction.Y * cg.Height,
			fraction.Width * cg.Width, fraction.Height * cg.Height));
		if (crop == null) return null;
		var image = UIImage.FromImage(crop, scale, UIImageOrientation.Up);
		Images[key] = image;
		return image;
	}

	public static UIImage? Icon(int index) => Slice("icons", "icon" + index,
		new CGRect(index % 4 * .25, index / 4 * .5, .25, .5), 6);

	public static UIImageView Panel(int variant = 0)
	{
		var image = Slice("panel", "panel-" + variant, new CGRect(variant % 2 == 0 ? .026 : .502, variant < 2 ? .124 : .507, .469, .365));
		return new UIImageView(image?.CreateResizableImage(new UIEdgeInsets(20, 24, 20, 24), UIImageResizingMode.Stretch))
		{ UserInteractionEnabled = false, ContentMode = UIViewContentMode.ScaleToFill };
	}

	public static void StyleButton(UIButton button, bool primary = false)
	{
		var states = new[] { UIControlState.Normal, UIControlState.Highlighted, UIControlState.Selected, UIControlState.Disabled };
		for (var i = 0; i < states.Length; i++)
		{
			var image = Slice("buttons", $"button-{primary}-{i}",
				new CGRect(i * .25 + .009, primary ? .575 : .17, .233, .272));
			button.SetBackgroundImage(image?.CreateResizableImage(new UIEdgeInsets(18, 22, 18, 22), UIImageResizingMode.Stretch), states[i]);
		}
		button.SetBackgroundImage(button.BackgroundImageForState(UIControlState.Highlighted), UIControlState.Selected | UIControlState.Highlighted);
		button.BackgroundColor = UIColor.Clear;
		button.Layer.BorderWidth = 0;
		button.SetTitleColor(UIColor.FromRGB(240, 237, 228), UIControlState.Normal);
		button.SetTitleColor(UIColor.FromRGB(255, 220, 151), UIControlState.Selected);
		button.SetTitleColor(UIColor.FromRGB(143, 148, 150), UIControlState.Disabled);
		button.AdjustsImageWhenHighlighted = false;
		button.AdjustsImageWhenDisabled = true;
		button.ContentEdgeInsets = new UIEdgeInsets(8, 12, 8, 12);
		button.TitleLabel!.Lines = 2;
		button.TitleLabel.TextAlignment = UITextAlignment.Center;
		button.TitleLabel.LineBreakMode = UILineBreakMode.WordWrap;
		button.TitleLabel.Font = UIFont.SystemFontOfSize(17, UIFontWeight.Semibold);
		button.AccessibilityTraits = UIAccessibilityTrait.Button;
	}
}
