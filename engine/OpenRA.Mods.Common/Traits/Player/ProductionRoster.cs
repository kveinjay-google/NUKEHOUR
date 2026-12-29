using System.Collections.Generic;
using System.Linq;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Omit specific actor names from the production queues of selected factions.",
		"Empty lists have no effect. Multiple entries are combined.")]
	public sealed class ProductionRosterInfo : TraitInfo<ProductionRoster>
	{
		[Desc("Faction IDs of queues this rule applies to.")]
		public readonly HashSet<string> Factions = new();

		[ActorReference]
		[Desc("Exact actor IDs to exclude. Actors inheriting their rules are unaffected.")]
		public readonly HashSet<string> ExcludedActors = new();
	}

	public sealed class ProductionRoster
	{
		internal static HashSet<string> ExclusionsFor(IEnumerable<ProductionRosterInfo> rosters, string faction) =>
			rosters.Where(r => r.Factions.Contains(faction)).SelectMany(r => r.ExcludedActors).ToHashSet();
	}
}
