#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is
 * made available under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System.Globalization;
using OpenRA.Server;

namespace OpenRA.Support
{
	public static class PerformanceBenchmarkPolicy
	{
		// Keep the historical per-category profiler on unless a benchmark explicitly
		// requests aggregate timings. Per-trait instrumentation is costly at scale.
		public static bool ProfileCategories(string setting) => setting != "0";

		// A controlled local measurement may opt into the same initial game seed.
		// Never replace a server, replay or restored game's synchronization state.
		public static int LocalSeed(ServerType type, bool restoring, bool active, string value, int fallback)
		{
			if (active && !restoring && (type == ServerType.Local || type == ServerType.Skirmish) &&
				int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var seed))
				return seed;

			return fallback;
		}

		public static bool IsActive { get; set; }
		public static bool RecordFrameDiagnostics => !IsActive;
		public static bool RunWatchdog => true;
		public static int MinimumWorldDownscaleFactor =>
			IsActive && System.Environment.GetEnvironmentVariable("OPENRA_IOS_PERF_RENDER_SCALE") == "0.5" ? 2 : 1;
	}
}
