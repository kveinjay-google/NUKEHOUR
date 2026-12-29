using System;
using System.Linq;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[TraitLocation(SystemActors.World)]
	public sealed class LegacyMapTimedBuildingInfo : TraitInfo, Requires<SpawnMapActorsInfo>
	{
		[FieldLoader.Require] public readonly string Actor;
		[FieldLoader.Require] public readonly CPos Location;
		public readonly int DelayTicks = 500;
		public readonly bool Repeat;
		public override object Create(ActorInitializer init)
		{
			if (DelayTicks < 1 || DelayTicks > 2160000 || !init.World.Map.Rules.Actors.TryGetValue(Actor, out var actor) || !actor.HasTraitInfo<BuildingInfo>())
				throw new InvalidOperationException("Invalid map-local timed building settings.");
			return new LegacyMapTimedBuilding(this);
		}
	}

	public sealed class LegacyMapTimedBuilding : ITick, ISync
	{
		readonly LegacyMapTimedBuildingInfo info;
		[Sync] int elapsed;
		[Sync] bool finished;
		public LegacyMapTimedBuilding(LegacyMapTimedBuildingInfo info) { this.info = info; }
		public void Tick(Actor self)
		{
			if (finished || ++elapsed < info.DelayTicks) return;
			elapsed = 0;
			finished = !info.Repeat;
			self.World.AddFrameEndTask(world =>
			{
				var actor = world.Map.Rules.Actors[info.Actor];
				var owner = world.Players.FirstOrDefault(p => p.InternalName == "Neutral");
				if (owner == null || !LegacyMapBuildingPlacement.CanPlace(world, actor, info.Location)) return;
				LegacyMapBuildingPlacement.ClearMatchingRubble(world, actor, info.Location);
				world.CreateActor(info.Actor, new TypeDictionary { new OwnerInit(owner), new LocationInit(info.Location) });
			});
		}
	}
}
