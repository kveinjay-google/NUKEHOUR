using CoreGraphics;
using Foundation;
using UIKit;

namespace OpenRA.iOS;

// Shared, bounded decorative images. Text and interaction remain native UIKit controls.
static class IosImporterArtwork
{
	public static bool Tactical
	{
		get
		{
			if (Game.Settings != null) return Game.Settings.Game.MenuTheme == MenuThemeMode.TacticalRounded;
			try
			{
				// Native launcher views precede Game.Initialize. SupportDir lazily
				// accesses EngineDir, preventing the later bundle-path override.
				var settingsPath = Path.Combine(
					Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "OpenRA", "settings.yaml");
				var root = new MiniYaml(string.Empty, MiniYaml.FromFile(settingsPath));
				var game = root.NodeWithKeyOrDefault("Game")?.Value;
				return int.TryParse(game?.NodeWithKeyOrDefault("MenuThemeDefaultRevision")?.Value.Value, out var revision) && revision >= 1 &&
					game?.NodeWithKeyOrDefault("MenuTheme")?.Value.Value == "TacticalRounded";
			}
			catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is YamlException || e is InvalidDataException) { return false; }
		}
	}
	// Choose once per process, so returning from a game or background keeps the same scene.
	static readonly string homeBackgroundName = Random.Shared.Next(2) == 0 ? "wall1.png" : "wall2.png";
	public static UIImage? HomeBackground() => HomeAsset(homeBackgroundName);
	public static UIImage? HomeBrand() => Cropped("cc-soviet-brand-lockup.png", new CGRect(25, 115, 975, 280), 1024);
	public static UIImage? HomeWordmark() => Cropped("cc-soviet-brand-lockup.png", new CGRect(438, 195, 555, 125), 1024);
	public static UIImage? HomeAsset(string name) => IosNativeArtwork.Load(Path.Combine(NSBundle.MainBundle.BundlePath, "mods/ra2/uibits/launcher-home-v2", name));
	public static UIImage? TacticalHarbor() => Cropped("lobby-posters/tactical-harbor.png", new CGRect(0, 0, 1672, 941));
	public static UIImage? TacticalBrand() => Cropped("cc-soviet-brand-lockup.png", new CGRect(25, 115, 975, 280));
	internal static UIImage? Cropped(string relative, CGRect rectangle, double canvas = 0)
	{
		using var source = IosNativeArtwork.Load(Path.Combine(NSBundle.MainBundle.BundlePath, "mods/ra2/uibits", relative));
		if (source?.CGImage is not { } cg) return null;
		if (canvas > 0)
			rectangle = new CGRect(rectangle.X * cg.Width / canvas, rectangle.Y * cg.Width / canvas,
				rectangle.Width * cg.Width / canvas, rectangle.Height * cg.Width / canvas);
		using var crop = cg.WithImageInRect(rectangle);
		return crop == null ? null : UIImage.FromImage(crop);
	}

	static readonly UIImage?[] buttons = LoadButtons(false);
	static readonly UIImage?[] tacticalButtons = LoadButtons(true);
	static readonly UIImage? panel = LoadPanel();
	static readonly UIImage? honorWall = LoadHonorWall();
	public static UIImage? HonorWall => Tactical ? tacticalButtons[0] : honorWall;
	public static UIImage? Button(int state) => Tactical ? tacticalButtons[state == 1 ? 2 : state == 2 ? 1 : Math.Clamp(state, 0, 3)] : buttons[Math.Clamp(state, 0, 3)];
	public static UIImage? Panel => Tactical ? tacticalButtons[0] : panel;
	static UIImage?[] LoadButtons(bool tactical)
	{
		var result = new UIImage?[4];
		using var source = IosNativeArtwork.Load(Path.Combine(NSBundle.MainBundle.BundlePath, tactical ? "mods/ra2/uibits/lobby-posters/tactical-rounded-controls.png" : "mods/ra2/uibits/importer-v3/button-states-v1.png"));
		if (source?.CGImage is not { } cg) return result;
		for (var i = 0; i < 4; i++)
		{
			var top = Math.Floor(cg.Height * i / 4d);
			var bottom = Math.Floor(cg.Height * (i + 1) / 4d);
			using var crop = cg.WithImageInRect(new CGRect(0, top, cg.Width, bottom - top));
			if (crop == null) continue;
			using var image = UIImage.FromImage(crop, tactical ? 1 : 6, UIImageOrientation.Up);
			result[i] = image.CreateResizableImage(tactical ? new UIEdgeInsets(6, 6, 6, 6) : new UIEdgeInsets(12, 14, 12, 14), UIImageResizingMode.Stretch);
		}
		return result;
	}
	static UIImage? LoadHonorWall()
	{
		using var source = IosNativeArtwork.Load(Path.Combine(NSBundle.MainBundle.BundlePath, "mods/ra2/uibits/thanks-v4/honor-wall.png"));
		if (source?.CGImage is not { } cg) return null;
		using var image = UIImage.FromImage(cg, 2, UIImageOrientation.Up);
		return image.CreateResizableImage(new UIEdgeInsets(20, 20, 20, 20), UIImageResizingMode.Stretch);
	}

	static UIImage? LoadPanel()
	{
		using var source = IosNativeArtwork.Load(Path.Combine(NSBundle.MainBundle.BundlePath, "mods/ra2/uibits/importer-v3/supporter-panel-v1.png"));
		if (source?.CGImage is not { } cg) return null;
		using var image = UIImage.FromImage(cg, 3, UIImageOrientation.Up);
		return image.CreateResizableImage(new UIEdgeInsets(16, 16, 16, 16), UIImageResizingMode.Stretch);
	}
}
