using System.Linq;
using OpenRA.Mods.Common.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	// Retail script creation uses the author's placement, including rough terrain.
	// Keep the map boundary and collision checks, independently of player build rules.
	public static class LegacyMapBuildingPlacement
	{
		public static bool CanPlace(World world, ActorInfo actor, CPos location)
		{
			var buildings = world.WorldActor.TraitOrDefault<BuildingInfluence>();
			return actor.TraitInfo<BuildingInfo>().Tiles(location).All(cell => world.Map.Contains(cell) &&
				!(buildings?.GetBuildingsAt(cell).Any(a => !MatchingRubble(a, actor, location)) ?? false) &&
				!world.ActorMap.GetActorsAt(cell).Any(a => a.IsInWorld && !a.IsDead && !MatchingRubble(a, actor, location)));
		}
		static bool MatchingRubble(Actor existing, ActorInfo actor, CPos location)
			=> existing.Info.Name == actor.Name + ".rubble" && existing.Location == location;

		public static void ClearMatchingRubble(World world, ActorInfo actor, CPos location)
		{
			foreach (var rubble in world.Actors.Where(a => MatchingRubble(a, actor, location)).ToArray()) rubble.Dispose();
		}
	}
}
