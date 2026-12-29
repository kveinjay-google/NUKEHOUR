using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenRA.Mods.RA2.Content;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	public sealed partial class RetailCampaignRuntime
	{
		enum SpotlightMode { Off, Sweep, Circle, Follow }

		sealed class MapSpotlight
		{
			public SpotlightMode Mode;
			public int Phase;
			public int? Light;
			public WPos? Center;
			public int LastEntryTick = -1;
			public HashSet<uint> Illuminated = new();
			public HashSet<uint> Current = new();
		}

		readonly Dictionary<Actor, MapSpotlight> spotlights = new();
		static readonly WDist SpotlightPoolRadius = new(384);
		WDist spotlightSearchRadius;
		int spotlightSweepRadius;
		int spotlightCircleRadius;
		int spotlightAngle;
		int spotlightPhaseStep;

		void InitializeSpotlights(IReadOnlyDictionary<string, Actor> spawned)
		{
			var original = retailRulesIni?.GetSection("General", true);
			var scenario = missionIni.GetSection("General", true);
			double ReadSetting(string key, string fallback, double minimum, double maximum)
			{
				var value = scenario.GetValue(key, original?.GetValue(key, fallback) ?? fallback).Split(';', 2)[0].Trim();
				if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) || !double.IsFinite(parsed))
					parsed = double.Parse(fallback, CultureInfo.InvariantCulture);
				return Math.Clamp(parsed, minimum, maximum);
			}

			spotlightSweepRadius = (int)ReadSetting("SpotlightMovementRadius", "2000", 0, 16384);
			spotlightCircleRadius = (int)ReadSetting("SpotlightLocationRadius", "1000", 0, 16384);
			spotlightSearchRadius = new WDist(spotlightSweepRadius + spotlightCircleRadius);
			spotlightAngle = (int)Math.Round(ReadSetting("SpotlightAngle", ".5", 0, Math.PI) * 1024 / (2 * Math.PI));
			spotlightPhaseStep = (int)Math.Round(ReadSetting("SpotlightSpeed", ".015", 0, Math.PI) * 1024 / (2 * Math.PI));

			foreach (var row in missionIni.GetSection("Structures", true))
			{
				if (LegacyMapScenarioCompatibility.TryGetActiveSpotlightMode(row.Value, out var mode) &&
					spawned.TryGetValue($"Structures@{row.Key}", out var actor))
					spotlights.Add(actor, new MapSpotlight { Mode = (SpotlightMode)mode });
			}
		}

		void ChangeSpotlightMode(TriggerState state, string parameter)
		{
			if (!int.TryParse(parameter, out var mode) || mode is < 0 or > 3)
				return;

			foreach (var actor in state.Actors)
				if (spotlights.TryGetValue(actor, out var light))
					light.Mode = (SpotlightMode)mode;
		}

		bool EnemyEnteredSpotlight(TriggerState state) =>
			state.Actors.Any(actor => HasLocation(actor) && spotlights.TryGetValue(actor, out var light) &&
				light.Mode != SpotlightMode.Off && light.LastEntryTick >= state.EnabledAt &&
				light.LastEntryTick >= 0 && ticks - light.LastEntryTick < 5);

		void TickSpotlights()
		{
			if (spotlights.Count == 0)
				return;

			var lighting = world.WorldActor.TraitOrDefault<TerrainLighting>();
			foreach (var (actor, light) in spotlights)
			{
				if (!HasLocation(actor) || light.Mode == SpotlightMode.Off)
				{
					if (light.Light is { } token)
						lighting?.RemoveLightSource(token);

					light.Light = null;
					light.Center = null;
					light.LastEntryTick = -1;
					light.Illuminated.Clear();
					continue;
				}

				var facing = actor.TraitOrDefault<IFacing>()?.Facing ?? WAngle.Zero;
				light.Phase = (light.Phase + spotlightPhaseStep) & 1023;
				var phase = new WAngle(light.Phase);
				var center = actor.CenterPosition + (light.Mode == SpotlightMode.Circle
					? new WVec(0, -spotlightCircleRadius, 0).Rotate(WRot.FromYaw(phase))
					: new WVec(0, -spotlightSweepRadius, 0).Rotate(WRot.FromYaw(new WAngle(facing.Angle + spotlightAngle * phase.Sin() / 1024))));

				bool Enemy(Actor target) => HasLocation(target) && target.OccupiesSpace is not Aircraft &&
					actor.Owner.RelationshipWith(target.Owner) == PlayerRelationship.Enemy;

				if (light.Mode == SpotlightMode.Follow)
				{
					var target = world.FindActorsInCircle(actor.CenterPosition, spotlightSearchRadius).Where(Enemy)
						.OrderBy(a => (a.CenterPosition - actor.CenterPosition).HorizontalLengthSquared)
						.ThenBy(a => a.ActorID).FirstOrDefault();
					if (target != null)
						center = target.CenterPosition;
				}

				light.Current.Clear();
				foreach (var target in world.FindActorsInCircle(center, SpotlightPoolRadius))
					if (Enemy(target) && light.Current.Add(target.ActorID) && !light.Illuminated.Contains(target.ActorID))
						light.LastEntryTick = ticks;

				(light.Illuminated, light.Current) = (light.Current, light.Illuminated);
				if (lighting == null || light.Center == center)
					continue;

				if (light.Light is { } previous)
					lighting.RemoveLightSource(previous);

				light.Light = world.Map.Contains(world.Map.CellContaining(center))
					? lighting.AddLightSource(center, SpotlightPoolRadius, 0.35f, new float3(1f, 1f, 0.85f)) : null;
				light.Center = center;
			}
		}
	}
}
