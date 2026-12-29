using System;
using OpenRA.Network;

namespace OpenRA
{
	public static class ProductionDurationPolicy
	{
		public const string OptionId = "production-duration";

		public static int Duration(int ticks, string queue, Session.Global settings)
		{
			if (ticks <= 0)
				return ticks;

			var raw = settings?.OptionOrDefault(OptionId, "100");
			if (!int.TryParse(raw, out var percent) || percent < 50 || percent > 100 || percent % 10 != 0)
				percent = 100;

			var vehiclePercent = queue == "Vehicle" ? 70 : 100;
			return Math.Max(1, (int)((long)ticks * vehiclePercent * percent / 10000));
		}
	}

	// Session type is server-owned: a room remains multiplayer with one human or bots.
	public static class MultiplayerProductionSpeedPolicy
	{
		public static int Duration(int ticks, Session.Global settings)
		{
			if (ticks <= 1 || settings == null || !settings.Multiplayer && !settings.Dedicated)
				return ticks;

			// 40% duration = 2.5x production speed. Widen before multiplying.
			return Math.Max(1, (int)((long)ticks * 2 / 5));
		}
	}
}
