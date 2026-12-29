using System;

namespace OpenRA.Platforms.Default
{
	internal static class MetalBackendPolicy
	{
		// Automatic deliberately retains GL until the device class passes acceptance.
		// A Metal environment override is strict: test failures must remain visible.
		public static T Initialize<T>(GraphicsBackend preference, string backendOverride,
			Func<bool> metalAvailable, Func<T> createMetal, Func<T> createOpenGL, Action<Exception> reportFallback = null)
		{
			if (!Enum.IsDefined(typeof(GraphicsBackend), preference))
				throw new ArgumentOutOfRangeException(nameof(preference));

			var forced = false;
			if (!string.IsNullOrWhiteSpace(backendOverride))
			{
				switch (backendOverride.Trim().ToLowerInvariant())
				{
					case "automatic": preference = GraphicsBackend.Automatic; break;
					case "opengl": preference = GraphicsBackend.OpenGL; break;
					case "metal": preference = GraphicsBackend.Metal; forced = true; break;
					default: throw new ArgumentException("Graphics backend override must be Automatic, OpenGL or Metal.", nameof(backendOverride));
				}
			}

			if (preference != GraphicsBackend.Metal)
				return createOpenGL();

			try
			{
				if (!metalAvailable())
					throw new InvalidOperationException("Native Metal is unavailable on this device or in this package.");

				// The factory must release partial native/SDL objects before throwing.
				// Only initialization is retried; no world or frame execution occurs here.
				return createMetal();
			}
			catch (Exception e) when (!forced && IsStartupFailure(e))
			{
				reportFallback?.Invoke(e);
			}

			// Outside the catch scope: a GL failure cannot cause a second retry.
			return createOpenGL();
		}

		static bool IsStartupFailure(Exception e) => e is InvalidOperationException ||
			e is DllNotFoundException || e is EntryPointNotFoundException || e is BadImageFormatException;
	}
}
