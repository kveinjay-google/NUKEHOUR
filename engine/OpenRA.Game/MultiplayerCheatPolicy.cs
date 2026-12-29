using System;
using System.Linq;
using OpenRA.Network;

namespace OpenRA
{
	// Server-owned session type, not current player count, decides whether cheats are allowed.
	public static class MultiplayerCheatPolicy
	{
		public static bool AllowsCheats(Session session) => session != null &&
			!session.GlobalSettings.Multiplayer && !session.GlobalSettings.Dedicated &&
			session.NonBotClients.Count() <= 1;

		public static bool IsCheatOrder(string order) =>
			order != null && (order.StartsWith("Dev", StringComparison.Ordinal) || order == "PowerOutage");

		public static void EnforceLobby(Session session, bool multiplayer)
		{
			session.GlobalSettings.Multiplayer = multiplayer;
			if (AllowsCheats(session))
				return;

			session.GlobalSettings.LobbyOptions["cheats"] = new Session.LobbyOptionState
			{
				Value = "False",
				PreferredValue = "False",
				IsLocked = true
			};
		}
	}
}
