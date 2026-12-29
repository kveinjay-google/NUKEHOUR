using CoreGraphics;
using CoreText;
using Foundation;
using UIKit;

namespace OpenRA.iOS;

// Text and hit targets remain native; cached artwork supplies the shell and control states.
sealed class IosImporterShell : UIView
{
	static UIImage? headerImage, bodyImage;
	readonly UIImageView bodyArt;
	readonly UIImageView header;
	readonly UIImageView homeArt = new(IosImporterArtwork.HomeBackground()) { ContentMode = UIViewContentMode.ScaleAspectFill, ClipsToBounds = true, UserInteractionEnabled = false, Hidden = true };
	bool home;
	readonly UIImageView homeBrand = new(IosImporterArtwork.HomeBrand()) { ContentMode = UIViewContentMode.ScaleAspectFit, Hidden = true };
	readonly UILabel version;
	readonly UIScrollView navigation = new();
	readonly UIView navigationRule = new() { BackgroundColor = UIColor.FromRGB(72, 78, 77), UserInteractionEnabled = false };
	readonly List<UIButton> tabs = new();
	readonly bool customNavigation;
	public UIView Content { get; } = new() { ClipsToBounds = true };
	public bool Tablet { get; } = UIDevice.CurrentDevice.UserInterfaceIdiom == UIUserInterfaceIdiom.Pad;
	public double ButtonHeight => Tablet ? 52 : 44;
	public Action<int>? Navigate { get; set; }
	public Action? ContentLayout { get; set; }
	public IosImporterShell(bool chinese, int selected = 0, bool enabled = true,
		(string Title, string Icon, string Identifier, Action Activate)[]? actions = null)
	{
		customNavigation = actions != null;
		BackgroundColor = UIColor.FromRGB(19, 24, 26);
		Layer.BorderWidth = 2; Layer.BorderColor = UIColor.FromRGB(8, 10, 11).CGColor;
		ClipsToBounds = true;
		if (headerImage == null)
		{
			using var source = IosNativeArtwork.Load(Path.Combine(NSBundle.MainBundle.BundlePath, "mods/ra2/uibits/importer-v3/shell.png"));
			if (source?.CGImage is { } cg)
			{
				using var crop = cg.WithImageInRect(new CGRect(0, 0, cg.Width, cg.Height * .14));
				if (crop != null) headerImage = UIImage.FromImage(crop, 2, UIImageOrientation.Up);
				using var bottom = cg.WithImageInRect(new CGRect(0, cg.Height * .14, cg.Width, cg.Height * .86));
				if (bottom != null) bodyImage = UIImage.FromImage(bottom, 2, UIImageOrientation.Up);
			}
		}
		bodyArt = new UIImageView(bodyImage) { ContentMode = UIViewContentMode.ScaleToFill, UserInteractionEnabled = false };
		header = new UIImageView(headerImage) { ContentMode = UIViewContentMode.ScaleToFill, BackgroundColor = UIColor.FromRGB(61, 14, 16), UserInteractionEnabled = false };
		if (IosImporterArtwork.Tactical)
		{
			bodyArt.Image = IosImporterArtwork.TacticalHarbor();
			bodyArt.ContentMode = UIViewContentMode.ScaleAspectFill;
			bodyArt.Alpha = .35f;
			header.Image = IosImporterArtwork.TacticalBrand();
			header.ContentMode = UIViewContentMode.ScaleAspectFit;
			header.BackgroundColor = UIColor.FromRGB(5, 24, 43);
		}
		version = new LogoAlignedVersionLabel
		{
			Text = IosProductVersion.DisplayVersion, Font = UIFont.SystemFontOfSize(10),
			TextColor = UIColor.FromRGB(238, 235, 224), Lines = 1,
			TextAlignment = UITextAlignment.Right,
		};
		var zh = new[] { "首页", "资源管理", "地图管理", "特别鸣谢", "帮助", "关于" };
		var en = new[] { "Home", "Resources", "Maps", "Special Thanks", "Help", "About" };
		var icons = new[] { "house.fill", "folder.fill", "map", "person.2.fill", "book", "info.circle" };
		for (var i = 0; i < (actions?.Length ?? zh.Length); i++)
		{
			var index = actions != null ? i : IosLauncherPages.Navigation[i];
			var button = actions != null
				? Button(actions[i].Title, actions[i].Activate, icon: actions[i].Icon)
				: Button(chinese ? zh[i] : en[i], () => Navigate?.Invoke(index), icon: icons[i], navigation: true);
			button.HorizontalAlignment = UIControlContentHorizontalAlignment.Left;
			button.ContentEdgeInsets = new UIEdgeInsets(6, Tablet ? 22 : 12, 6, 8);
			button.TitleLabel!.AdjustsFontSizeToFitWidth = true;
			button.TitleLabel.MinimumScaleFactor = .75f;
			button.TitleLabel.Lines = 1;
			button.TitleLabel.Font = UIFont.SystemFontOfSize(Tablet ? 20 : 15, UIFontWeight.Medium);
			button.Enabled = enabled; button.Selected = !customNavigation && index == selected;
			button.AccessibilityIdentifier = actions != null ? actions[i].Identifier : "importer-nav-" + index;
			tabs.Add(button); navigation.AddSubview(button);
		}
		navigation.BackgroundColor = UIColor.Clear;
		navigation.ClipsToBounds = true;
		AddSubviews(bodyArt, homeArt, header, version, navigation, homeBrand, navigationRule, Content);
		Select(selected);
	}
	public void Select(int index)
	{
		var selectedPage = index is 3 or 5 ? IosLauncherPages.About : index == 6 ? IosLauncherPages.Resources : index;
		for (var i = 0; i < tabs.Count; i++)
		{
			tabs[i].Selected = !customNavigation && IosLauncherPages.Navigation[i] == selectedPage;
			if (tabs[i] is ImporterShellButton b) b.HomeStyle = !customNavigation;
		}
		home = !customNavigation && index == IosLauncherPages.Home;
		header.Hidden = version.Hidden = bodyArt.Hidden = home;
		navigationRule.Hidden = !customNavigation;
		homeArt.Hidden = homeBrand.Hidden = !home;
		Layer.BorderColor = UIColor.FromRGB(102, 106, 104).CGColor;
		Layer.BorderWidth = home ? 3 : 2;
		navigation.BackgroundColor = UIColor.Clear;
		SetNeedsLayout();
	}
	public void SetNavigationEnabled(bool enabled)
	{
		foreach (var button in tabs) button.Enabled = enabled;
	}
	public override void SafeAreaInsetsDidChange()
	{
		base.SafeAreaInsetsDidChange();
		SetNeedsLayout();
	}
	public override void LayoutSubviews()
	{
		base.LayoutSubviews();
		var safe = ImporterShellMetrics.SafeViewport(Bounds.Width, Bounds.Height,
			SafeAreaInsets.Left, SafeAreaInsets.Top, SafeAreaInsets.Right, SafeAreaInsets.Bottom);
		var m = ImporterShellMetrics.Calculate(safe.Width, safe.Height, Tablet);
		CGRect R(ImporterRect r) => new(safe.X + r.X, safe.Y + r.Y, r.Width, r.Height);
		// Extend the decorative rail to the screen edges while controls keep their safe viewport.
		header.Frame = new CGRect(2, safe.Y + m.Header.Y, Bounds.Width - 4, m.Header.Height);
		bodyArt.Frame = new CGRect(2, header.Frame.Bottom, Bounds.Width - 4, Bounds.Height - header.Frame.Bottom - 2);
		homeArt.Frame = Bounds;
		homeBrand.Frame = new CGRect(safe.X + safe.Width * .03, safe.Y + safe.Height * .04, safe.Width * .28, safe.Height * .15);
		var versionBottom = (nfloat)(safe.Y + m.LogoTextBottom(headerImage?.CGImage?.Height ?? 144));
		var versionHeight = version.Font.LineHeight;
		version.Frame = new CGRect(safe.X + safe.Width * .61, versionBottom - versionHeight, safe.Width * .36, versionHeight);
		navigation.Frame = R(m.Navigation); Content.Frame = R(m.Content);
		if (!customNavigation)
		{
			// Artwork fills the glass. Page content stays inside the safe area.
			Layer.CornerCurve = CoreAnimation.CACornerCurve.Continuous;
			Layer.CornerRadius = Tablet ? 12 : (SafeAreaInsets.Bottom > 0 || SafeAreaInsets.Left > 0 || SafeAreaInsets.Right > 0 ? 32 : 12);
			var side = (nfloat)(Tablet ? 18 : 12);
			var tabHeight = (nfloat)(Tablet ? 64 : 52);
			// The bottom row sits below the landscape camera cutout. Keep the home-indicator clearance.
			navigation.Frame = new CGRect(side, safe.Bottom - tabHeight - 6, Bounds.Width - side * 2, tabHeight);
			Content.Frame = new CGRect(safe.X + side, header.Frame.Bottom + 10, safe.Width - side * 2,
				Math.Max(1, navigation.Frame.Top - header.Frame.Bottom - 20));
			if (home) Content.Frame = new CGRect(safe.X, safe.Y, safe.Width, navigation.Frame.Top - safe.Y - 10);
			var cell = navigation.Bounds.Width / tabs.Count;
			for (var i = 0; i < tabs.Count; i++)
			{
				tabs[i].HorizontalAlignment = UIControlContentHorizontalAlignment.Center;
				tabs[i].ContentEdgeInsets = new UIEdgeInsets(6, 8, 6, 8);
				tabs[i].Frame = new CGRect(i * cell + 4, 0, cell - 8, tabHeight);
			}
			navigation.ContentSize = navigation.Bounds.Size;
		}
		else
		{
			navigationRule.Frame = new CGRect(navigation.Frame.Right + 1, header.Frame.Bottom, 1, navigation.Frame.Bottom - header.Frame.Bottom);
			for (var i = 0; i < tabs.Count; i++)
				tabs[i].Frame = new CGRect(0, i * m.NavigationRowHeight, navigation.Bounds.Width, m.NavigationRowHeight);
			navigation.ContentSize = new CGSize(navigation.Bounds.Width, m.NavigationRowHeight * tabs.Count);
		}
		ContentLayout?.Invoke();
	}
	// UILabel centers its line box, leaving descender padding below the glyphs.
	// Draw against glyph bounds so the visible text edge matches the logo edge.
	sealed class LogoAlignedVersionLabel : UILabel
	{
		public override void DrawText(CGRect rect)
		{
			if (string.IsNullOrEmpty(Text)) return;
			using var text = new NSAttributedString(Text, new UIStringAttributes { Font = Font, ForegroundColor = TextColor });
			using var line = new CTLine(text);
			var glyphs = line.GetBounds(CTLineBoundsOptions.UseGlyphPathBounds);
			var context = UIGraphics.GetCurrentContext();
			context.SaveState();
			try
			{
				context.TranslateCTM(Bounds.Width - glyphs.Right, Bounds.Height + glyphs.Y);
				context.ScaleCTM(1, -1);
				context.TextMatrix = CGAffineTransform.MakeIdentity();
				line.Draw(context);
			}
			finally { context.RestoreState(); }
		}
	}

	public static UILabel Label(string text, int size = 17, bool bold = false) => new()
	{
		Text = text, Lines = 0, TextColor = UIColor.FromRGB(238, 235, 224),
		Font = UIFont.SystemFontOfSize(size, bold ? UIFontWeight.Semibold : UIFontWeight.Regular),
		LineBreakMode = UILineBreakMode.WordWrap,
	};
	public static UIButton Button(string text, Action action, bool primary = false, string? icon = null, bool navigation = false)
	{
		var b = new ImporterShellButton(primary, navigation);
		b.SetTitle(text, UIControlState.Normal);
		b.AccessibilityLabel = text;
		b.TitleLabel!.Font = UIFont.SystemFontOfSize(UIDevice.CurrentDevice.UserInterfaceIdiom == UIUserInterfaceIdiom.Pad ? 18 : 16, UIFontWeight.Semibold);
		b.TitleLabel.Lines = 2; b.TitleLabel.TextAlignment = UITextAlignment.Center;
		b.TitleLabel.LineBreakMode = UILineBreakMode.WordWrap;
		b.ContentEdgeInsets = new UIEdgeInsets(6, 10, 6, 10);
		if (icon != null)
		{
			b.SetImage(UIImage.GetSystemImage(icon), UIControlState.Normal);
			b.TintColor = UIColor.FromRGB(238, 235, 224);
			b.ImageEdgeInsets = new UIEdgeInsets(0, -6, 0, 6);
		}
		b.TouchUpInside += (_, _) => action();
		return b;
	}
}

sealed class ImporterShellButton : UIButton
{
	readonly bool primary, navigation;
	bool homeStyle;
	public bool HomeStyle { get => homeStyle; set { homeStyle = value; Refresh(); } }
	readonly UIView divider = new() { BackgroundColor = UIColor.FromRGB(72, 78, 77), UserInteractionEnabled = false };
	public ImporterShellButton(bool primary, bool navigation = false)
	{
		this.primary = primary; this.navigation = navigation;
		if (navigation) AddSubview(divider);
		Layer.CornerRadius = 0; Layer.BorderWidth = 0;
		SetTitleColor(UIColor.FromRGB(239, 236, 224), UIControlState.Normal);
		SetTitleColor(UIColor.FromRGB(132, 138, 139), UIControlState.Disabled);
		Refresh();
	}
	public override bool Highlighted { get => base.Highlighted; set { base.Highlighted = value; Refresh(); } }
	public override bool Selected { get => base.Selected; set { base.Selected = value; Refresh(); } }
	public override bool Enabled { get => base.Enabled; set { base.Enabled = value; Refresh(); } }
	public override void LayoutSubviews()
	{
		base.LayoutSubviews();
		divider.Frame = new CGRect(0, Math.Max(0, Bounds.Height - 1), Bounds.Width, 1);
	}
	void Refresh()
	{
		var state = !Enabled ? 3 : Highlighted ? 2 : Selected || primary ? 1 : 0;
		var art = navigation && state == 0 && !homeStyle && !IosImporterArtwork.Tactical ? null : IosImporterArtwork.Button(state);
		divider.Hidden = homeStyle || IosImporterArtwork.Tactical;
		SetBackgroundImage(art, UIControlState.Normal);
		BackgroundColor = art != null || navigation && state == 0 ? UIColor.Clear
			: state == 1 ? UIColor.FromRGB(106, 27, 24)
			: state == 2 ? UIColor.FromRGB(68, 18, 18)
			: UIColor.FromRGB(30, 37, 40);
		Layer.BorderWidth = art == null && !navigation ? 1 : 0;
		Layer.BorderColor = UIColor.FromRGB(110, 116, 112).CGColor;
		Alpha = Enabled ? 1 : .6f;
	}
}
