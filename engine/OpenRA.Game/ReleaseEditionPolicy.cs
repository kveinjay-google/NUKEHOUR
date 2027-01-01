namespace OpenRA
{
	// Release identity is supplied by the signed native bundle, never saved in user settings.
	public static class ReleaseEditionPolicy
	{
		public static bool RestrictedModes { get; private set; }
		public static string ReleaseBuildId { get; private set; }

		public static bool ShouldRestrict(string bundleIdentifier, bool signedOptIn) =>
			signedOptIn && (bundleIdentifier == "org.example.nukehour.standard"
				|| bundleIdentifier == "org.example.nukehour.android.standard");

		public static void Configure(string bundleIdentifier, bool signedOptIn, string build = null)
		{
			RestrictedModes = ShouldRestrict(bundleIdentifier, signedOptIn);
			ReleaseBuildId = string.IsNullOrEmpty(build) ? null : $"{bundleIdentifier}:{build}";
		}
	}
}
