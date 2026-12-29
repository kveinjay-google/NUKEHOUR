using System;
using System.Collections.Generic;
using OpenRA.Effects;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Missions;
using OpenRA.Primitives;

namespace OpenRA.Mods.RA2.Traits
{
	public sealed partial class RetailCampaignRuntime
	{
		// Particle-system actions use zero-based registration order in retail rules.
		const int GasCloudSystemIndex = 0;
		const int FireStreamSystemIndex = 1;
		const int SmallRailgunSystemIndex = 8;
		const int LargeRailgunSystemIndex = 9;
		const int PsychCloudSystemIndex = 12;

		sealed record SmokeSystem(string Image, int SpawnInterval, int SpawnRadius, int ParticleCap,
			int FrameDuration, int RiseSpeed, float Opacity)
		{
			// Retail smoke expires at MaxEC=80 or when StateAI reaches EndStateAI=20.
			public int ParticleLifetime => System.Math.Min(80, 20 * FrameDuration);
		}

		static readonly Dictionary<int, SmokeSystem> SmokeSystems = new()
		{
			{ 2, new("largesmoke", 10, 10, 20, 4, 8, 0.5f) }, // BigGreySmokeSys
			{ 3, new("smallsmoke", 10, 5, 7, 4, 9, 0.5f) }, // SmallGreySSys
			{ 4, new("smallsmoke", 2, 3, 7, 4, 9, 0.5f) }, // DebrisSmokeSys
			{ 7, new("smallsmoke", 10, 5, 7, 3, 6, 0.75f) }, // TestSmokeSys
		};

		sealed record SparkSystem(int EmissionTicks, int SpawnPercent, int ParticleCap, int HorizontalVelocity, Color[] Palette,
			int LightSize, bool OneFrameLight = false, Color? StartColor1 = null, Color? StartColor2 = null)
		{
			public Color InitialColor(float fraction) =>
				StartColor1 is { } first && StartColor2 is { } second ? Interpolate(first, second, fraction) : Palette[0];

			public Color ColorAt(Color start, double progress)
			{
				progress += StartColor1.HasValue ? 0 : 1;
				var next = (int)progress;
				if (next >= Palette.Length)
					return Palette[Palette.Length - 1];

				return Interpolate(next == 0 ? start : Palette[next - 1], Palette[next], progress - next);
			}

			public static double AdvanceColor(double progress, double randomFraction)
			{
				// Retail adds ColorSpeed plus up to .05 per tick and discards the
				// excess when advancing to the next color pair.
				var segment = (int)progress;
				var fraction = progress - segment + .13 + .05 * randomFraction;
				return fraction > 1 ? segment + 1 : segment + fraction;
			}

			public int LightLevel(int age, int particleCount)
			{
				if (OneFrameLight)
					return particleCount == 0 ? 0 : (int)(LightSize * Math.Clamp((double)particleCount / ParticleCap, .4, 1));

				// The retail flash ages in increments of eight and expires at eighty.
				return age < 10 ? LightSize * (age < 2 ? 5 + age * 40 : 79 - age * 8) / 64 : 0;
			}

			static Color Interpolate(Color from, Color to, double fraction) => Color.FromArgb(
				(int)(from.R + (to.R - from.R) * fraction),
				(int)(from.G + (to.G - from.G) * fraction),
				(int)(from.B + (to.B - from.B) * fraction));
		}

		static readonly Color SparkYellow = Color.FromArgb(200, 200, 80);
		static readonly Color SparkRed = Color.FromArgb(200, 10, 10);
		static readonly Color SparkBlack = Color.FromArgb(0, 0, 0);
		static readonly Color[] StandardSparkPalette = { Color.White, SparkYellow, SparkRed, SparkBlack };

		static readonly Dictionary<int, SparkSystem> SparkSystems = new()
		{
			{ 5, new(1, 100, 6, 10, StandardSparkPalette, 15) },
			{ 6, new(1, 100, 20, 16, new[] { Color.FromArgb(0, 0, 255), Color.White, SparkYellow, SparkRed, SparkBlack }, 21) },
			{ 10, new(20, 40, 15, 16,
				new[] { Color.FromArgb(0, 128, 255), Color.White, Color.FromArgb(200, 200, 150), Color.FromArgb(80, 80, 80), SparkBlack },
				25, true, Color.FromArgb(80, 255, 255), Color.FromArgb(255, 255, 100)) },
			{ 11, new(5, 20, 7, 13, StandardSparkPalette, 25, true) },
		};

		// A repeating map trigger can create emitters indefinitely.
		const int MaxWaypointEmitters = 1024;
		readonly Dictionary<CPos, List<IWaypointEmitter>> waypointEmitters = new();
		int waypointEmitterCount;
		int waypointRailgunBeamCount;
		const int MaxWaypointRailgunParticles = 65536;
		int waypointRailgunParticleCount;

		static bool IsEmptyWaypointParticleSystem(int index) =>
			index is GasCloudSystemIndex or FireStreamSystemIndex or PsychCloudSystemIndex;

		static bool IsWaypointRailgun(int index) => index is SmallRailgunSystemIndex or LargeRailgunSystemIndex;

		internal static bool SupportsWaypointParticleSystem(string reference) =>
			int.TryParse(reference, out var index) && (IsEmptyWaypointParticleSystem(index) || IsWaypointRailgun(index) || SmokeSystems.ContainsKey(index) || SparkSystems.ContainsKey(index));

		void StartWaypointParticleSystem(string reference, int waypoint)
		{
			// Action 88 constructs an empty system without a target or an initial particle.
			// FireStream requires a target. Gas updates only process already-seeded particles.
			if (int.TryParse(reference, out var emptyIndex) && IsEmptyWaypointParticleSystem(emptyIndex))
				return;

			var validIndex = int.TryParse(reference, out var index);
			if (validIndex && IsWaypointRailgun(index))
			{
				if (retailMapSize.X > 0 && WaypointCell(waypoint) is { } railCell && world.Map.Contains(railCell) &&
					waypointRailgunBeamCount < 1024)
				{
					var color = index == SmallRailgunSystemIndex ? Color.FromArgb(255, 128, 0) : Color.FromArgb(25, 20, 255);
					var target = Ra2MissionMapCoordinates.RetailWorldOrigin(retailMapSize.X);
					var origin = world.Map.CenterOfCell(railCell);
					waypointRailgunBeamCount++;
					world.Add(new WaypointRailgunBeam(origin, target, color, () => waypointRailgunBeamCount--));

					var remainingCapacity = MaxWaypointRailgunParticles - waypointRailgunParticleCount;
					if (remainingCapacity > 0)
					{
						var spiral = new WaypointRailgunSpiral(origin, target, index == LargeRailgunSystemIndex,
							remainingCapacity, count => waypointRailgunParticleCount -= count);
						if (spiral.Count != 0)
						{
							waypointRailgunParticleCount += spiral.Count;
							world.Add(spiral);
						}
					}
				}
				else
					ReportPresentationFallback(88, $"particle={reference}; waypoint={waypoint}");
				return;
			}

			if (!validIndex || WaypointCell(waypoint) is not { } cell || !world.Map.Contains(cell))
			{
				ReportPresentationFallback(88, $"particle={reference}; waypoint={waypoint}");
				return;
			}

			if (waypointEmitterCount >= MaxWaypointEmitters)
			{
				ReportPresentationFallback(88, "active waypoint emitter limit reached");
				return;
			}

			void Remove(IWaypointEmitter emitter)
			{
				world.Remove(emitter);
				var active = waypointEmitters[cell];
				active.Remove(emitter);
				if (active.Count == 0)
					waypointEmitters.Remove(cell);
				waypointEmitterCount--;
			}

			var position = world.Map.CenterOfCell(cell);
			IWaypointEmitter effect;
			if (SparkSystems.TryGetValue(index, out var spark))
				effect = new WaypointSparkEmitter(position, spark, Remove);
			else if (SmokeSystems.TryGetValue(index, out var smoke) &&
				world.Map.Sequences.HasImage(smoke.Image) && world.Map.Sequences.HasSequence(smoke.Image, "idle"))
				effect = new WaypointSmokeEmitter(position, smoke, Remove);
			else
			{
				ReportPresentationFallback(88, $"particle={reference}; waypoint={waypoint}");
				return;
			}

			if (!waypointEmitters.TryGetValue(cell, out var emitters))
				waypointEmitters.Add(cell, emitters = new());
			emitters.Add(effect);
			waypointEmitterCount++;
			world.Add(effect);
		}

		void StopWaypointParticleSystems(int waypoint)
		{
			if (WaypointCell(waypoint) is { } cell && waypointEmitters.TryGetValue(cell, out var emitters))
				foreach (var emitter in emitters)
					emitter.Stop();
		}

		sealed class WaypointRailgunBeam : IEffect
		{
			const int Duration = 10;
			readonly WPos origin;
			readonly WPos target;
			readonly Color color;
			readonly System.Action removed;
			int remaining = Duration;

			public WaypointRailgunBeam(WPos origin, WPos target, Color color, System.Action removed)
			{
				this.origin = origin;
				this.target = target;
				this.color = color;
				this.removed = removed;
			}

			public void Tick(World world)
			{
				if (--remaining == 0)
					world.AddFrameEndTask(w =>
					{
						w.Remove(this);
						removed();
					});
			}

			public IEnumerable<IRenderable> Render(WorldRenderer renderer)
			{
				if (!renderer.World.FogObscures(origin))
					yield return new BeamRenderable(origin, 0, target - origin, BeamRenderableShape.Cylindrical, new WDist(24),
						Color.FromArgb(255 * remaining / Duration, color.R, color.G, color.B));
			}
		}

		sealed class WaypointRailgunSpiral : IEffect
		{
			// Retail uses 256 coordinate units per cell and MaxEC=70 for both held particles.
			const double WorldUnitsPerRetailCoord = 4;
			const int Lifetime = 70;
			readonly (WPos Position, WVec Velocity)[] particles;
			readonly Action<int> removed;
			readonly Color startColor;
			readonly double colorSpeed;
			int age;

			public int Count => particles.Length;

			public WaypointRailgunSpiral(WPos origin, WPos target, bool large, int capacity, Action<int> removed)
			{
				this.removed = removed;
				startColor = large ? Color.FromArgb(25, 70, 205) : Color.FromArgb(200, 200, 200);
				colorSpeed = large ? .009 : .03;
				var axis = target - origin;
				var distance = axis.Length;
				var length = distance / WorldUnitsPerRetailCoord;
				var sampleCount = (int)(length * (large ? .15 : .1));
				particles = new (WPos, WVec)[Math.Min(capacity, sampleCount)];
				if (particles.Length == 0)
					return;

				// Build two perpendicular unit vectors around the beam axis.
				var horizontal = Math.Sqrt(axis.HorizontalLengthSquared);
				var rightX = horizontal > 0 ? -axis.Y / horizontal : 1;
				var rightY = horizontal > 0 ? axis.X / horizontal : 0;
				var upX = -axis.Z * rightY / distance;
				var upY = axis.Z * rightX / distance;
				var upZ = horizontal > 0 ? horizontal / distance : 0;
				var radius = (large ? 15 : 6) * WorldUnitsPerRetailCoord;
				var phasePerCoord = large ? .03 : .035;
				var positionNoise = (large ? 30 : 20) * WorldUnitsPerRetailCoord;
				var drift = large ? .3 : .4;
				var movementNoise = large ? .4 : .3;
				var random = Game.CosmeticRandom;

				double Jitter() => random.NextFloat() - .5;
				for (var i = 0; i < particles.Length; i++)
				{
					var fraction = i / (double)particles.Length;
					var phase = length * fraction * phasePerCoord;
					var cosine = Math.Cos(phase);
					var sine = Math.Sin(phase);
					var x = rightX * cosine + upX * sine;
					var y = rightY * cosine + upY * sine;
					var z = upZ * sine;
					var position = origin + new WVec(
						(int)(axis.X * fraction + radius * x + positionNoise * Jitter()),
						(int)(axis.Y * fraction + radius * y + positionNoise * Jitter()),
						(int)(axis.Z * fraction + radius * z + positionNoise * Jitter()));
					var velocityScale = WorldUnitsPerRetailCoord * drift * (1 + .6 * Jitter());
					var velocity = new WVec(
						(int)Math.Round(velocityScale * (x + movementNoise * Jitter())),
						(int)Math.Round(velocityScale * (y + movementNoise * Jitter())),
						(int)Math.Round(velocityScale * (z + movementNoise * Jitter())));
					particles[i] = (position, velocity);
				}
			}

			public void Tick(World world)
			{
				if (++age == Lifetime)
					world.AddFrameEndTask(w =>
					{
						w.Remove(this);
						removed(Count);
					});
			}

			public IEnumerable<IRenderable> Render(WorldRenderer renderer)
			{
				var blend = Math.Min(1, age * colorSpeed);
				var color = Color.FromArgb(
					(int)(startColor.R + (150 - startColor.R) * blend),
					(int)(startColor.G + (150 - startColor.G) * blend),
					(int)(startColor.B + (150 - startColor.B) * blend));
				var world = renderer.World;
				foreach (var particle in particles)
				{
					var position = particle.Position + age * particle.Velocity;
					if (world.Map.Contains(world.Map.ProjectedCellCovering(position)) && !world.FogObscures(position))
						yield return new BeamRenderable(position, 0, new WVec(0, 0, 24),
							BeamRenderableShape.Cylindrical, new WDist(24), color);
				}
			}
		}

		interface IWaypointEmitter : IEffect
		{
			void Stop();
		}

		static bool SparkCrossesBridge(Map map, ElevatedBridgeLayer bridge, WPos previous, WPos next)
		{
			var start = map.CellContaining(previous);
			var end = map.CellContaining(next);
			bool CrossesDeck(CPos cell) => bridge.TryGetDeckCenter(cell, out var deck) &&
				(previous.Z < deck.Z) != (next.Z < deck.Z);

			return CrossesDeck(end) || (start != end && CrossesDeck(start));
		}

		static bool SparkHitsBuilding(World world, WPos position, int heightAboveGround)
		{
			// Retail uses a fixed 150-lepton band for the destination cell.
			if (heightAboveGround < 0 || heightAboveGround >= 150 * 4)
				return false;

			foreach (var actor in world.ActorMap.GetActorsAt(world.Map.CellContaining(position)))
			{
				if (actor.IsDead || actor.TraitOrDefault<Building>() == null)
					continue;

				var gate = actor.TraitOrDefault<Gate>();
				if (gate == null || gate.Position != gate.OpenPosition)
					return true;
			}

			return false;
		}

		sealed class WaypointSparkEmitter : IWaypointEmitter
		{
			readonly WPos origin;
			readonly SparkSystem system;
			readonly System.Action<IWaypointEmitter> remove;
			const int ParticleLifetime = 500;
			static readonly WVec Gravity = new(0, 0, 6 * 4);
			readonly List<SparkParticle> particles = new();
			int flashAge = 10;
			int lightLevel;
			int? lightToken;
			int remaining;

			readonly struct SparkParticle
			{
				public WPos Position { get; }
				public WVec Velocity { get; }
				public Color StartColor { get; }
				public int Age { get; }
				public double ColorProgress { get; }

				public SparkParticle(WPos position, WVec velocity, Color startColor, int age, double colorProgress = 0)
				{
					Position = position;
					Velocity = velocity;
					StartColor = startColor;
					Age = age;
					ColorProgress = colorProgress;
				}
			}

			public WaypointSparkEmitter(WPos origin, SparkSystem system, System.Action<IWaypointEmitter> remove)
			{
				this.origin = origin;
				this.system = system;
				this.remove = remove;
				remaining = system.EmissionTicks;
			}

			public void Stop() => remaining = 0;

			public void Tick(World world)
			{
				var random = Game.CosmeticRandom;
				var bridge = world.WorldActor.TraitOrDefault<ElevatedBridgeLayer>();
				for (var i = particles.Count - 1; i >= 0; i--)
				{
					var particle = particles[i];
					var velocity = particle.Velocity - Gravity;
					// The retail updater applies gravity again to the integration
					// vector while retaining the once-adjusted velocity.
					var next = particle.Position + velocity - Gravity;
					var heightAboveGround = world.Map.DistanceAboveTerrain(next).Length;
					if (heightAboveGround < 0 || particle.Age + 1 >= ParticleLifetime ||
						(bridge != null && SparkCrossesBridge(world.Map, bridge, particle.Position, next)) ||
						SparkHitsBuilding(world, next, heightAboveGround))
						particles.RemoveAt(i);
					else
						particles[i] = new(next, velocity, particle.StartColor,
							particle.Age + 1, SparkSystem.AdvanceColor(particle.ColorProgress, random.NextFloat()));
				}

				if (remaining > 0)
				{
					if (remaining == system.EmissionTicks)
						flashAge = 0;

					if (remaining == 1 || random.Next(100) < system.SpawnPercent)
					{
						// Retail emits floor(cap / 2) plus a random remainder bounded by that same half.
						var halfCap = system.ParticleCap / 2;
						var count = halfCap + random.Next(halfCap);
						var speed = system.HorizontalVelocity;
						for (var i = 0; i < count; i++)
						{
							var velocity = new WVec(4 * random.Next(1 - speed, speed), 4 * random.Next(1 - speed, speed), 4 * random.Next(40, 55));
							particles.Add(new(origin, velocity, system.InitialColor(random.NextFloat()), 0));
						}
					}

					remaining--;
				}

				UpdateLight(world);
				if (remaining == 0 && particles.Count == 0 && lightToken == null)
					world.AddFrameEndTask(_ => remove(this));
			}

			void UpdateLight(World world)
			{
				var level = system.LightLevel(flashAge, particles.Count);
				if (flashAge < 10)
					flashAge++;
				if (level == lightLevel)
					return;

				var lighting = world.WorldActor.TraitOrDefault<TerrainLighting>();
				if (lighting == null)
					return;

				if (lightToken is { } token)
					lighting.RemoveLightSource(token);

				// Retail projects a screen-space flash. Represent it as a local
				// boost in terrain intensity in the isometric renderer.
				lightLevel = level;
				lightToken = level > 0 ? lighting.AddLightSource(origin, WDist.FromCells(3), level / 64f, float3.Zero) : null;
			}

			public IEnumerable<IRenderable> Render(WorldRenderer renderer)
			{
				foreach (var particle in particles)
					if (!renderer.World.FogObscures(particle.Position))
						yield return new BeamRenderable(particle.Position, 0, new WVec(0, 0, 24),
							BeamRenderableShape.Cylindrical, new WDist(24), system.ColorAt(particle.StartColor, particle.ColorProgress));
			}
		}

		sealed class WaypointSmokeEmitter : IWaypointEmitter
		{
			readonly SmokeSystem system;
			readonly WPos origin;
			readonly List<SmokeParticle> particles = new();
			readonly System.Action<IWaypointEmitter> remove;
			int untilSpawn;
			bool stopped;

			public WaypointSmokeEmitter(WPos origin, SmokeSystem system, System.Action<IWaypointEmitter> remove)
			{
				this.origin = origin;
				this.system = system;
				this.remove = remove;
			}

			public void Stop() => stopped = true;

			public void Tick(World world)
			{
				for (var i = particles.Count - 1; i >= 0; i--)
				{
					var particle = particles[i];
					if (++particle.Age >= system.ParticleLifetime)
						particles.RemoveAt(i);
					else
						particle.Animation.Tick();
				}

				if (stopped)
				{
					if (particles.Count == 0)
						world.AddFrameEndTask(_ => remove(this));
					return;
				}

				if (untilSpawn-- > 0)
					return;

				untilSpawn = system.SpawnInterval - 1;
				if (particles.Count >= system.ParticleCap)
					return;

				var radius = system.SpawnRadius * 4;
				var offset = new WVec(Game.CosmeticRandom.Next(-radius, radius + 1), Game.CosmeticRandom.Next(-radius, radius + 1), 32);
				particles.Add(new SmokeParticle(world, origin + offset, system));
			}

			public IEnumerable<IRenderable> Render(WorldRenderer renderer)
			{
				if (renderer.World.FogObscures(origin))
					yield break;

				var palette = renderer.Palette("effect");
				foreach (var particle in particles)
				{
					var position = particle.Position + new WVec(0, 0, particle.Age * system.RiseSpeed);
					foreach (var renderable in particle.Animation.Render(position, palette))
						yield return renderable is SpriteRenderable sprite ? sprite.WithAlpha(system.Opacity) : renderable;
				}
			}

			sealed class SmokeParticle
			{
				public readonly WPos Position;
				public readonly Animation Animation;
				public int Age;

				public SmokeParticle(World world, WPos position, SmokeSystem system)
				{
					Position = position;
					Animation = new Animation(world, system.Image);
					Animation.PlayFetchIndex("idle", () => System.Math.Min(Age / system.FrameDuration, Animation.CurrentSequence.Length - 1));
				}
			}
		}
	}
}
