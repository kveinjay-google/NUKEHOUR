using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	public sealed class PsychicRevealPowerInfo : SupportPowerInfo
	{
		public readonly WDist Radius = WDist.FromCells(15);

		public override object Create(ActorInitializer init) => new PsychicRevealPower(init.Self, this);
	}

	public sealed class PsychicRevealPower : SupportPower
	{
		readonly PsychicRevealPowerInfo info;

		public PsychicRevealPower(Actor self, PsychicRevealPowerInfo info)
			: base(self, info)
		{
			this.info = info;
		}

		public override void Activate(Actor self, Order order, SupportPowerManager manager)
		{
			if (order.Target.Type != TargetType.Terrain)
				return;

			var map = self.World.Map;
			var target = order.Target.CenterPosition;
			if (!map.Contains(map.CellContaining(target)))
				return;

			base.Activate(self, order, manager);
			var ground = new WPos(target.X, target.Y, 0);
			self.Owner.Shroud.ExploreProjectedCells(Shroud.ProjectedCellsInRange(map, ground, WDist.Zero, info.Radius));
			Game.Sound.Play(SoundType.World, "spsyreve.wav", target, 0.8f);
		}
	}
}
