namespace OpenRA.iOS;

public static class IosLaunchPreflight
{
	static readonly string[] RequiredPresentationFiles =
	{
		"VERSION",
		"glsl/combined.vert",
		"glsl/combined.frag",
		"mods/ra2/fonts/NotoSansCJKsc-Regular.otf",
		"mods/ra2/fonts/NotoSansCJKsc-Bold.otf",
		"mods/ra2/uibits/menubuttons.png",
		"mods/ra2/uibits/menupanel.png",
		"mods/ra2/uibits/chrome.png",
		"mods/ra2/uibits/ios-commandbar-icons-v2.png",
		"mods/ra2/uibits/NUCLEAR-CRISIS-BG-06.png",
	};

	// The bundle manifest controls order and selection. Only these unpadded
	// files may be opened through UIKit, before the engine mounts the mod.
	static readonly Dictionary<string, string> PosterSizes = new(StringComparer.Ordinal)
	{
		["ra2|uibits/NUCLEAR-CRISIS-BG-03.png"] = "2048x1024",
		["ra2|uibits/NUCLEAR-CRISIS-BG-07.png"] = "2048x1024",
		["ra2|uibits/startup-wallpapers/wallpaper-10.png"] = "1774x887",
		["ra2|uibits/startup-wallpapers/wallpaper-11.png"] = "1774x887",
		["ra2|uibits/startup-wallpapers/wallpaper-12.png"] = "1774x887",
		["ra2|uibits/startup-wallpapers/wallpaper-13.png"] = "1774x887",
		["ra2|uibits/startup-wallpapers/wallpaper-14.png"] = "1774x887",
		["ra2|uibits/startup-wallpapers/wallpaper-15.png"] = "1774x887",
	};

	internal static string BundlePosterPath(string name)
	{
		if (!PosterSizes.ContainsKey(name))
			throw new InvalidDataException("Unexpected iOS launch artwork.");
		return "mods/ra2/" + name["ra2|".Length..];
	}

	internal static string[] LaunchPosters(string bundlePath)
	{
		var root = new MiniYaml(string.Empty, MiniYaml.FromFile(Path.Combine(bundlePath, "mods/ra2/mod.yaml")));
		var screen = root.NodeWithKey("LoadScreen").Value;
		var images = (screen.NodeWithKey("Images").Value.Value ?? "").Split(',', StringSplitOptions.TrimEntries);
		var sizes = (screen.NodeWithKey("ImageSizes").Value.Value ?? "").Split(',', StringSplitOptions.TrimEntries);
		if (screen.Value != "BrandSplashLoadScreen" || images.Length != PosterSizes.Count ||
			sizes.Length != images.Length || images.Distinct(StringComparer.Ordinal).Count() != images.Length ||
			!images.Contains(screen.NodeWithKey("Image").Value.Value))
			throw new InvalidDataException("Invalid iOS launch poster configuration.");
		for (var i = 0; i < images.Length; i++)
			if (!PosterSizes.TryGetValue(images[i], out var expected) || sizes[i] != expected)
				throw new InvalidDataException("Unexpected iOS launch poster or dimensions.");
		return images;
	}

	public static void EnsureComplete(string bundlePath)
	{
		if (string.IsNullOrWhiteSpace(bundlePath))
			throw new ArgumentException("The iOS bundle path is unavailable.", nameof(bundlePath));

		var missing = RequiredPresentationFiles
			.Concat(LaunchPosters(bundlePath).Select(BundlePosterPath))
			.Where(relativePath => !File.Exists(Path.Combine(
				bundlePath, relativePath.Replace('/', Path.DirectorySeparatorChar))))
			.ToArray();
		if (missing.Length != 0)
			throw new InvalidDataException(
				"The iOS application bundle is missing required presentation files: " +
				string.Join(", ", missing));
	}
}
