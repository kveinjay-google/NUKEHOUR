using System;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[TraitLocation(SystemActors.World)]
	public sealed class MapScenarioLightingInfo : TraitInfo<MapScenarioLighting>, Requires<TerrainLightingInfo> { }

	public sealed class MapScenarioLighting : IWorldLoaded, ITick
	{
		TerrainLighting lighting;
		float target, step = .03f;
		int interval = 25, elapsed;
		public float Level => lighting?.GlobalIntensity ?? 1;
		public static float DecodeFloat(int encoded)
		{
			var value = BitConverter.Int32BitsToSingle(encoded);
			if (!float.IsFinite(value) || value < 0 || value > 4) throw new ArgumentOutOfRangeException(nameof(encoded));
			return value;
		}
		public void SetStep(int encoded) => step = Math.Clamp(DecodeFloat(encoded), .001f, 1);
		public void SetRate(int encoded) => interval = Math.Clamp((int)(DecodeFloat(encoded) * 25), 1, 100);
		public void SetTarget(int percent) => target = Math.Clamp(percent / 100f, 0, 4);
		void IWorldLoaded.WorldLoaded(World world, OpenRA.Graphics.WorldRenderer renderer)
			=> Initialize(world.WorldActor.Trait<TerrainLighting>());

		internal void Initialize(TerrainLighting terrainLighting)
		{
			lighting = terrainLighting;
			target = Level;
		}

		void ITick.Tick(Actor self) => Advance();

		internal void Advance()
		{
			if (++elapsed < interval) return;
			elapsed = 0;
			if (lighting != null && Level != target)
				lighting.SetGlobalIntensity(Math.Abs(target - Level) <= step ? target : Level + Math.Sign(target - Level) * step);
		}
	}
}
