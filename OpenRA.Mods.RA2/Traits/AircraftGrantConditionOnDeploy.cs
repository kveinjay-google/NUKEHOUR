using OpenRA.Activities;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Lands an aircraft before granting its deployed condition, preserving actor identity.")]
	public sealed class AircraftGrantConditionOnDeployInfo : GrantConditionOnDeployInfo, Requires<AircraftInfo>
	{
		public readonly bool InitiallyDeployed = false;

		public override object Create(ActorInitializer init) => new AircraftGrantConditionOnDeploy(init, this);
	}

	public sealed class AircraftGrantConditionOnDeploy : GrantConditionOnDeploy, IResolveOrder
	{
		readonly Aircraft aircraft;
		readonly bool initiallyDeployed;

		public AircraftGrantConditionOnDeploy(ActorInitializer init, AircraftGrantConditionOnDeployInfo info)
			: base(init, info)
		{
			aircraft = init.Self.Trait<Aircraft>();
			initiallyDeployed = info.InitiallyDeployed;
		}

		protected override void Created(Actor self)
		{
			base.Created(self);
			if (initiallyDeployed && DeployState == DeployState.Undeployed)
				self.World.AddFrameEndTask(w =>
				{
					if (!self.Disposed && !self.IsDead)
						ResolveOrder(self, new Order("GrantConditionOnDeploy", self, false));
				});
		}

		public new void ResolveOrder(Actor self, Order order)
		{
			if (order.OrderString != "GrantConditionOnDeploy" || IsTraitDisabled || IsTraitPaused)
				return;

			if (DeployState != DeployState.Undeployed)
			{
				base.ResolveOrder(self, order);
				return;
			}

			if (!order.Queued && (!IsValidTerrain(self.Location) || !aircraft.CanLand(self.Location)))
				return;

			self.QueueActivity(order.Queued, new LandBeforeDeployment(self, this, aircraft));
		}

		sealed class LandBeforeDeployment : Activity
		{
			readonly AircraftGrantConditionOnDeploy deploy;
			readonly Aircraft aircraft;

			public LandBeforeDeployment(Actor self, AircraftGrantConditionOnDeploy deploy, Aircraft aircraft)
			{
				this.deploy = deploy;
				this.aircraft = aircraft;
			}

			protected override void OnFirstRun(Actor self)
			{
				if (deploy.IsValidTerrain(self.Location) && aircraft.CanLand(self.Location))
					QueueChild(new Land(self, Target.FromCell(self.World, self.Location), WDist.Zero));
			}

			public override bool Tick(Actor self)
			{
				if (!IsCanceling && !deploy.IsTraitDisabled && !deploy.IsTraitPaused &&
					aircraft.AtLandAltitude && deploy.IsValidTerrain(self.Location) && aircraft.CanLand(self.Location))
					QueueChild(new DeployForGrantedCondition(self, deploy));

				return true;
			}
		}
	}
}
