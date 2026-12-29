namespace OpenRA.Mods.Common.Traits
{
	// Player-provided immediate actions. Their display actor is never a queue buildable.
	public interface IProductionPaletteAction
	{
		string PaletteActor { get; }
		string Caption { get; }
		string QueueType { get; }
		string OrderString { get; }
		int Cost { get; }
		bool IsVisible(Actor playerActor);
	}
}
