namespace OpenRA.iOS;

// Preserve established page IDs used by resource/map report callbacks.
public static class IosLauncherPages
{
	public const int Home = 7;
	public const int Resources = 0;
	public const int About = 8;
	public static System.Collections.Generic.IReadOnlyList<int> Navigation { get; } =
		System.Array.AsReadOnly(new[] { Home, Resources, 1, 4, 2, About });
}
