using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	public sealed class RetailCargoCrateInfo : TraitInfo<RetailCargoCrate>
	{
		public readonly bool Enabled = true;
		public readonly bool IsTrain;
	}

	public sealed class RetailCargoCrate : INotifyKilled
	{
		void INotifyKilled.Killed(Actor self, AttackInfo attack)
		{
			var world = self.World;
			var info = self.Info.TraitInfo<RetailCargoCrateInfo>();
			var scenario = world.WorldActor.TraitOrDefault<RetailCampaignRuntime>();
			if (!info.Enabled || scenario == null ||
				!(info.IsTrain ? scenario.TrainCargoEnabled : scenario.TruckCargoEnabled) ||
				world.WorldActor.TraitOrDefault<Ra2CrateRules>()?.Enabled == false)
				return;

			var cell = self.Location;
			world.AddFrameEndTask(_ => scenario.PlaceScriptedCrate("20", cell, self));
		}
	}

	public sealed partial class RetailCampaignRuntime
	{
		internal bool TrainCargoEnabled { get; private set; }
		internal bool TruckCargoEnabled { get; private set; }
	}
}
