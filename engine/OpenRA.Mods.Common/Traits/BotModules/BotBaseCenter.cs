namespace OpenRA.Mods.Common.Traits
{
	public interface IBotBaseCenter
	{
		CPos? ScriptedBaseCenter(Player owner);
		bool AllowsAutonomousBaseBuilding(Player owner) => true;
	}

	static class BotBaseCenter
	{
		public static bool AllowsAutonomousBaseBuilding(this World world, Player owner)
		{
			foreach (var provider in world.WorldActor.TraitsImplementing<IBotBaseCenter>())
				if (!provider.AllowsAutonomousBaseBuilding(owner))
					return false;

			return true;
		}

		public static CPos? ScriptedBaseCenter(this World world, Player owner)
		{
			foreach (var provider in world.WorldActor.TraitsImplementing<IBotBaseCenter>())
				if (provider.ScriptedBaseCenter(owner) is { } center && world.Map.Contains(center))
					return center;

			return null;
		}
	}
}
