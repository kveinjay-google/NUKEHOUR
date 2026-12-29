using System;
namespace OpenRA.Mods.Common.Widgets.Logic
{
	public static class ReplayCompatibilityPresentation
	{
		public static string ReadableVersion(string productVersion, string compatibilityVersion)
		{
			foreach (var value in new[] { productVersion, compatibilityVersion })
				if (!string.IsNullOrWhiteSpace(value) && value.Length <= 96 &&
					!value.Contains("sha256", StringComparison.OrdinalIgnoreCase)) return value;
			return null;
		}
	}
}
