namespace OpenRA
{
	public static class ExternalMousePolicy
	{
		public static volatile bool Connected;
		public static bool Active => Platform.IsIOS && RoomInputPolicy.ForWorld(Game.OrderManager?.World) != "touch" && Resolve(Game.Settings?.Game.ExternalMouseMode ?? 0, Connected);
		public static bool Resolve(int mode, bool connected) => mode == 2 || (mode != 1 && connected);
		public static byte Button(byte physical, GameSettings settings)
		{
			var mapped = physical == 1 ? settings.ExternalMouseLeft : physical == 2 ? settings.ExternalMouseMiddle : physical == 3 ? settings.ExternalMouseRight : physical;
			return mapped >= 1 && mapped <= 3 ? (byte)mapped : physical;
		}
	}
}
