using System.Collections.Generic;
using System.Linq;
using OpenRA.Effects;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	public sealed class ForceShieldPowerInfo : SupportPowerInfo
	{
		public readonly WDist Radius = WDist.FromCells(4);
		public readonly int ShieldDuration = 500;
		public readonly int BlackoutDuration = 1000;

		public override object Create(ActorInitializer init) => new ForceShieldPower(init.Self, this);
	}

	public sealed class ForceShieldPower : SupportPower
	{
		readonly ForceShieldPowerInfo info;

		public ForceShieldPower(Actor self, ForceShieldPowerInfo info)
			: base(self, info)
		{
			this.info = info;
		}

		public override void Activate(Actor self, Order order, SupportPowerManager manager)
		{
			base.Activate(self, order, manager);
			PlayLaunchSounds();

			var owner = self.Owner;
			var world = self.World;
			foreach (var building in world.FindActorsInCircle(order.Target.CenterPosition, info.Radius)
				.Where(a => a.Owner == owner && a.IsInWorld && !a.IsDead && a.Info.HasTraitInfo<BuildingInfo>()))
			{
				var condition = building.TraitsImplementing<ExternalCondition>()
					.FirstOrDefault(c => c.Info.Condition == "invulnerability" && c.CanGrantCondition(self));
				if (info.ShieldDuration > 0)
					condition?.GrantCondition(building, self, info.ShieldDuration);
			}

			var power = owner.PlayerActor.TraitOrDefault<PowerManager>();
			if (power != null && info.BlackoutDuration > 0)
			{
				var blackout = new ForceShieldBlackout(power, info.BlackoutDuration);
				power.SetPowerDrain(blackout, true);
				world.AddFrameEndTask(w => w.Add(blackout));
			}
		}

		sealed class ForceShieldBlackout : IEffect, ISync
		{
			readonly PowerManager power;
			[Sync] int remaining;

			public ForceShieldBlackout(PowerManager power, int duration)
			{
				this.power = power;
				remaining = duration;
			}

			public void Tick(World world)
			{
				if (--remaining != 0)
					return;

				power.SetPowerDrain(this, false);
				world.AddFrameEndTask(w => w.Remove(this));
			}

			public IEnumerable<IRenderable> Render(WorldRenderer renderer) => Enumerable.Empty<IRenderable>();
		}
	}
}
