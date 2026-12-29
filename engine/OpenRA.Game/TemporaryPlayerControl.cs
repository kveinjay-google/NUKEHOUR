using System.Globalization;

namespace OpenRA
{
	public static class TemporaryPlayerControl
	{
		public static bool TryParse(int sourceClientId, bool immediate, string payload, out int playerId, out int controllerId, out string mode)
		{
			playerId = controllerId = -1;
			mode = null;
			if (sourceClientId != 0 || immediate || payload == null)
				return false;
			var parts = payload.Split(' ');
			if (parts.Length != 3 || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out playerId) ||
				!int.TryParse(parts[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out controllerId) ||
				parts[0] != playerId.ToString(CultureInfo.InvariantCulture) || parts[1] != controllerId.ToString(CultureInfo.InvariantCulture))
				return false;
			mode = parts[2];
			return (mode == "ai" && controllerId > 0 && controllerId != playerId) ||
				(mode == "human" && controllerId == playerId) || (mode == "expired" && controllerId == -1);
		}
		public static bool AllowsOrder(int playerId, int? controllerId, int senderId, string order) =>
			controllerId.HasValue ? senderId == controllerId.Value && IsSafeAiOrder(order) : senderId == playerId;

		public static bool IsSafeAiOrder(string order) => order != "Sell" && order != "Surrender" && order != "DeleteBase";
	}
}
