using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Widgets.Logic
{
	public sealed class Ra2IngameRadarDisplayLogic : IngameRadarDisplayLogic
	{
		[ObjectCreator.UseCtor]
		public Ra2IngameRadarDisplayLogic(Widget widget, World world)
			: base(widget, world, () => world.WorldActor.TraitOrDefault<RetailCampaignRuntime>()?.IsRadarBlackedOut(world.LocalPlayer) == true) { }
	}
}
