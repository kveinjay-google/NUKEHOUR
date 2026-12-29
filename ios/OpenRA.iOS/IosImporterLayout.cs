namespace OpenRA.iOS;

public sealed record ImporterShellMetrics(ImporterRect Header, ImporterRect Navigation, ImporterRect Content,
	double ButtonHeight, double NavigationRowHeight)
{
	public static ImporterRect SafeViewport(double width, double height, double left, double top, double right, double bottom)
	{
		left = System.Math.Clamp(left, 0, width);
		top = System.Math.Clamp(top, 0, height);
		right = System.Math.Clamp(right, 0, width - left);
		bottom = System.Math.Clamp(bottom, 0, height - top);
		return new ImporterRect(left, top, width - left - right, height - top - bottom);
	}

	// shell.png lettering ends at source row 100; the star extends to row 116.
	// Use the actual cropped header height to account for CGImage rounding.
	public double LogoTextBottom(double headerArtworkHeight) =>
		Header.Y + Header.Height * (100d / headerArtworkHeight);

	public static double FooterViewport(double availableHeight, double desiredHeight) =>
		System.Math.Min(desiredHeight, System.Math.Max(0, availableHeight - System.Math.Min(92, availableHeight * .5)));

	public static ImporterShellMetrics Calculate(double width, double height, bool tablet)
	{
		var edge = 2d;
		var headerHeight = System.Math.Min((width - edge * 2) * (1024d * .14 / 1536), height * .23);
		var navigationWidth = System.Math.Clamp(width * .175, 110, tablet ? 220 : 152);
		var header = new ImporterRect(edge, edge, width - edge * 2, headerHeight);
		var innerLeft = tablet ? 14d : 8d;
		var topGap = tablet ? 18d : 8d;
		var navigation = new ImporterRect(innerLeft, header.Bottom + topGap, navigationWidth - innerLeft,
			height - header.Bottom - topGap - (tablet ? 30 : 18));
		var contentX = navigation.Right + (tablet ? 28 : 14);
		var contentY = header.Bottom + (tablet ? 22 : 10);
		var content = new ImporterRect(contentX, contentY,
			width - contentX - (tablet ? 32 : 18), height - contentY - (tablet ? 56 : 24));
		return new(header, navigation, content, tablet ? 52 : 44, tablet ? 66 : 46);
	}
}

// Logical points, independently exercised without UIKit or render-resolution heuristics.
public readonly record struct ImporterRect(double X, double Y, double Width, double Height)
{
	public double Right => X + Width;
	public double Bottom => Y + Height;
}

public sealed record IosImporterLayout(ImporterRect Header, ImporterRect Status, ImporterRect Body,
	ImporterRect Left, ImporterRect Right, ImporterRect Demo, ImporterRect Footer,
	double ContentHeight, double ActionHeight)
{
	public static IosImporterLayout Calculate(double width, double height, bool tablet)
	{
		width = System.Math.Max(320, width);
		height = System.Math.Max(280, height);
		var margin = tablet ? 16d : 6d;
		var gap = tablet ? 12d : 6d;
		var usable = width - margin * 2;
		var header = new ImporterRect(margin, margin, usable, tablet ? 66 : 42);
		var status = new ImporterRect(margin, header.Bottom + gap, usable, tablet ? 92 : 58);
		var footer = new ImporterRect(margin, height - margin - (tablet ? 68 : 50), usable, tablet ? 68 : 50);
		var demo = new ImporterRect(margin, footer.Y - gap - (tablet ? 66 : 48), usable, tablet ? 66 : 48);
		var body = new ImporterRect(margin, status.Bottom + gap, usable, demo.Y - gap - status.Bottom - gap);
		var leftWidth = (usable - 12) * (tablet ? .53 : .52);
		var left = new ImporterRect(0, 0, leftWidth, body.Height);
		var right = new ImporterRect(leftWidth + 12, 0, usable - leftWidth - 12, body.Height);
		var action = tablet ? 86d : 54d;
		return new(header, status, body, left, right, demo, footer,
			System.Math.Max(body.Height, tablet ? 42 + action * 3 + 28 : 68 + action * 2), action);
	}
}
