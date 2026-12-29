using OpenRA.Network;

namespace OpenRA
{
	// Room restrictions concern event provenance, never connected-device admission.
	public static class RoomInputPolicy
	{
		// Explicit navigation subtrees only; never exempt an arbitrary modal or the world root.
		public static bool IsNavigationWindow(string id) => id is "TWOBUTTON_PROMPT" or
			"THREEBUTTON_PROMPT" or "SETTINGS_PANEL" or "MUSIC_PANEL";
		public static string Normalize(string mode) => mode == "touch" || mode == "mouse" ? mode : "any";
		public static string FromSession(Session session) => Normalize(session?.GlobalSettings.OptionOrDefault("inputmode", "any"));
		public static string ForWorld(World world) => world == null ? "any" : Resolve(
			world.Type, world.IsReplay, world.LobbyInfo);
		public static string Resolve(WorldType type, bool replay, Session session) =>
			type == WorldType.Regular && !replay && session != null &&
			(session.GlobalSettings.Multiplayer || session.GlobalSettings.Dedicated) ? FromSession(session) : "any";
		public static bool AllowsSource(string mode, bool isTouch) => Normalize(mode) switch
		{
			"touch" => isTouch,
			"mouse" => !isTouch,
			_ => true
		};
		public static Modifiers HardwareModifiers(string mode, Modifiers modifiers) =>
			modifiers;
	}
}
