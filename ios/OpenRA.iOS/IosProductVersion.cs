using Foundation;

namespace OpenRA.iOS;

// The installed bundle, not desktop mod metadata, is authoritative for every
// iPhone/iPad version label. Future build increments require no UI string edits.
public static class IosProductVersion
{
	public static string DisplayVersion
	{
		get
		{
			var bundle = NSBundle.MainBundle;
			var version = bundle.ObjectForInfoDictionary("CFBundleShortVersionString")?.ToString();
			var build = bundle.ObjectForInfoDictionary("CFBundleVersion")?.ToString();
			return $"NUKE HOUR iOS {version ?? "0.0.0"} (Build {build ?? "0"})";
		}
	}
}
