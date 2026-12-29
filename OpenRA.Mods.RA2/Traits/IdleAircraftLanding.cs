using System;
using OpenRA.Mods.Common.Activities;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Lands a hovering aircraft after an uninterrupted idle delay, except over water.")]
	public sealed class IdleAircraftLandingInfo : TraitInfo, Requires<AircraftInfo>
	{
		[Desc("Idle ticks before looking for a landing site, and between unsuccessful searches.")]
		public readonly int Delay = 75;

		[Desc("Maximum distance to an unoccupied landing cell.")]
		public readonly WDist SearchRange = new(2048);

		public override object Create(ActorInitializer init)
		{
			if (Delay < 1 || Delay > 1500 || SearchRange.Length < 0 || SearchRange.Length > 8192)
				throw new InvalidOperationException("IdleAircraftLanding requires Delay 1..1500 and SearchRange 0..8c0.");

			return new IdleAircraftLanding(init.Self, this);
		}
	}

	public sealed class IdleAircraftLanding : ITick, ISync
	{
		readonly IdleAircraftLandingInfo info;
		readonly Aircraft aircraft;
		[Sync] int idleTicks;

		public IdleAircraftLanding(Actor self, IdleAircraftLandingInfo info)
		{
			this.info = info;
			aircraft = self.Trait<Aircraft>();
		}

		void ITick.Tick(Actor self)
		{
			// Fresh airborne actors can be idle without an activity. Otherwise only
			// top-level FlyIdle qualifies: attack/transport children retain control.
			var activity = self.CurrentActivity;
			var idle = activity == null || activity is FlyIdle && !activity.IsCanceling && activity.NextActivity == null;
			if (!self.IsInWorld || self.IsDead || aircraft.IsTraitDisabled || aircraft.IsTraitPaused ||
				aircraft.AtLandAltitude || !idle)
			{
				idleTicks = 0;
				return;
			}

			if (++idleTicks < info.Delay)
				return;

			idleTicks = 0;
			var map = self.World.Map;
			var location = self.Location;
			// Do not pull a helicopter away from its ordered sea position, even at a coast.
			if (!map.Contains(location) || map.GetTerrainInfo(location).Type == "Water")
				return;

			CPos? landing = null;
			var nearestDistance = long.MaxValue;
			var center = map.CenterOfCell(location);
			foreach (var cell in map.FindTilesInCircle(location, (info.SearchRange.Length + 1023) / 1024))
			{
				var distance = (map.CenterOfCell(cell) - center).HorizontalLengthSquared;
				if (distance > info.SearchRange.LengthSquared || distance >= nearestDistance || !aircraft.CanLand(cell))
					continue;

				landing = cell;
				nearestDistance = distance;
			}

			if (landing.HasValue)
				// Let the standard cancellable landing activity revalidate the exact cell.
				// FlyIdle yields to this next activity without cancelling user commands.
				self.QueueActivity(new Land(self, Target.FromCell(self.World, landing.Value), WDist.Zero));
		}
	}
}
