using OpenRA.GameRules;
using OpenRA.Mods.Common.Warheads;
using OpenRA.Mods.Common;
using OpenRA.Mods.RA2.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Warheads
{
	[Desc("Creates virus poison at a terrain-shot impact; actor hits use their existing death effect.")]
	public sealed class VirusTerrainCloudWarhead : Warhead
	{
		[ActorReference] public readonly string Actor = "viruscloud";

		public override void DoImpact(in Target target, WarheadArgs args)
		{
			// Bullet impacts are positional even for actor shots. Inspect the original
			// weapon target so a kill cannot create both an impact and death cloud.
			if (args.SourceActor == null || args.WeaponTarget.Type != TargetType.Terrain || target.Type == TargetType.Invalid)
				return;

			var world = args.SourceActor.World;
			var position = target.CenterPosition;
			var cell = world.Map.CellContaining(position);
			if (!world.Map.Contains(cell) || world.Map.DistanceAboveTerrain(position) > AirThreshold
				|| !IsValidTarget(world.Map.GetTerrainInfo(cell).TargetTypes))
				return;

			var owner = args.SourceActor.Owner;
			world.AddFrameEndTask(w =>
			{
				for (var i = 0; i < RetailVirusCloudTiming.ParticleCount; i++)
				{
					var p = position + new WVec(w.SharedRandom.Next(-128, 129), w.SharedRandom.Next(-128, 129), 0);
					var particleCell = w.Map.CellContaining(p);
					if (!w.Map.Contains(particleCell)) p = position;
					w.CreateActor(Actor, new TypeDictionary
					{
						new OwnerInit(owner), new LocationInit(w.Map.CellContaining(p)), new CenterPositionInit(p)
					});
				}
			});
		}
	}
}
