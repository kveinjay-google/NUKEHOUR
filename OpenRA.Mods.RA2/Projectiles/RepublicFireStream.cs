using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Mods.Common.Warheads;
using OpenRA.GameRules;
using OpenRA.Graphics;
using OpenRA.Mods.Common;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Projectiles
{
	// Bounded compatibility model, not a reimplementation of Westwood's particle state machine.
	// Source durations use 15 frames/sec; OpenRA simulation uses 25 ticks/sec.
	[Desc("A finite deterministic stream of moving fire particles with repeated weapon impacts.")]
	public sealed class RepublicFireStreamInfo : IProjectileInfo
	{
		public readonly int Lifetime = 25;
		public readonly int SpawnFrames = 1;
		// Approximation: (EndStateAI 19 - StartStateAI 1) * StateAIAdvance 6 source frames.
		public readonly int ParticleLifetime = 108;
		// MaxDC semantics differ between secondary sources. Compatibility uses it as
		// both start delay and interval; separate fields leave that policy reviewable.
		public readonly int DamageStartFrames = 3;
		public readonly int DamageEndFrames = 78;
		public readonly int DamageInterval = 3;
		public readonly int MaxEC = 500;
		// Source Velocity=28 leptons/frame * 4 world units/lepton. Runtime scales by 15/25.
		public readonly int Velocity = 112;
		public readonly int MaxParticles = 64;
		public readonly WDist HitRadius = new(512);
		public readonly string Image = "smallfire";
		[SequenceReference(nameof(Image), allowNullImage: true)]
		public readonly string Sequence = "idle";
		[PaletteReference]
		public readonly string Palette = "effect";

		public static int SourceFramesToTicks(int frames)
		{
			if (frames < 1 || frames > 600) throw new ArgumentOutOfRangeException(nameof(frames), "Source frame counts must be 1..600.");
			return (frames * 25 + 14) / 15;
		}

		public void ValidateConfiguration()
		{
			// Validate signed configuration before any array, animation or particle allocation,
			// including direct callers that bypass YAML/ruleset loading.
			SourceFramesToTicks(Lifetime);
			SourceFramesToTicks(SpawnFrames);
			SourceFramesToTicks(ParticleLifetime);
			SourceFramesToTicks(DamageInterval);
			if (MaxParticles < 1 || MaxParticles > 64) throw new ArgumentOutOfRangeException(nameof(MaxParticles));
			SourceFramesToTicks(DamageStartFrames);
			SourceFramesToTicks(DamageEndFrames);
			if (DamageEndFrames < DamageStartFrames) throw new ArgumentOutOfRangeException(nameof(DamageEndFrames));
			if (MaxEC < 1 || MaxEC > 500) throw new ArgumentOutOfRangeException(nameof(MaxEC));
			if (Velocity < 1 || Velocity > 4096) throw new ArgumentOutOfRangeException(nameof(Velocity));
			if (HitRadius.Length < 0 || HitRadius.Length > 2048) throw new ArgumentOutOfRangeException(nameof(HitRadius));
		}

		public IProjectile Create(ProjectileArgs args)
		{
			ValidateConfiguration();
			if (args == null || args.SourceActor == null || args.Weapon == null) throw new ArgumentNullException(nameof(args));
			return new RepublicFireStream(this, args);
		}
	}

	public sealed class RepublicFireStream : IProjectile, ISync
	{
		sealed class Particle
		{
			public WPos Position;
			public int Age;
			public int Impacts;
			public Animation Animation;
		}

		readonly RepublicFireStreamInfo info;
		readonly ProjectileArgs args;
		readonly Particle[] particles;
		readonly WPos origin;
		readonly WVec direction;
		readonly int distance;
		readonly WDist detectionRadius;
		readonly int emissionTicks;
		readonly int particleTicks;
				readonly int damageTicks;
		readonly int damageStartTicks;
		readonly int damageEndTicks;
		[Sync] int age;
		[Sync] bool finished;
		[Sync] int particleCount;
		[Sync] int emitted;

		[Sync]
		public int ParticleStateHash
		{
			get
			{
				var hash = 0;
				for (var i = 0; i < particleCount; i++)
					unchecked { hash = hash * 31 + particles[i].Position.GetHashCode() + particles[i].Age * 17 + particles[i].Impacts; }
				return hash;
			}
		}

		internal RepublicFireStream(RepublicFireStreamInfo info, ProjectileArgs args)
		{
			this.info = info;
			this.args = args;
			origin = args.Source;
			direction = args.PassiveTarget - origin;
			distance = direction.Length;
			// The gate must cover the real damage warhead, including source CellSpread.
			// Keep damage/falloff calculations exclusively in the actual warheads.
			var maximumDamageRadius = args.Weapon.Warheads.OfType<SpreadDamageWarhead>()
				.Select(w => w.Range != null && w.Range.Length != 0 ? w.Range[^1].Length
					: (long)w.Spread.Length * Math.Max(0, w.Falloff.Length - 1))
				.DefaultIfEmpty(0).Max();
			detectionRadius = new WDist((int)Math.Min(int.MaxValue, Math.Max(info.HitRadius.Length, maximumDamageRadius)));
			emissionTicks = RepublicFireStreamInfo.SourceFramesToTicks(info.Lifetime);
			particleTicks = RepublicFireStreamInfo.SourceFramesToTicks(Math.Min(info.ParticleLifetime, info.MaxEC));
			damageTicks = RepublicFireStreamInfo.SourceFramesToTicks(info.DamageInterval);
			damageStartTicks = RepublicFireStreamInfo.SourceFramesToTicks(info.DamageStartFrames);
			damageEndTicks = RepublicFireStreamInfo.SourceFramesToTicks(info.DamageEndFrames);
			particles = new Particle[info.MaxParticles];
		}

		public void Tick(World world)
		{
			if (finished) return;
			if (age < emissionTicks && age * 15 >= emitted * info.SpawnFrames * 25 && particleCount < particles.Length)
			{
				var particle = new Particle { Position = origin };
				if (!string.IsNullOrEmpty(info.Image))
				{
					particle.Animation = new Animation(world, info.Image);
					particle.Animation.PlayRepeating(info.Sequence);
				}
				particles[particleCount++] = particle;
				emitted++;
			}

			for (var i = particleCount - 1; i >= 0; i--)
			{
				var particle = particles[i];
				if (++particle.Age > particleTicks || (particle.Age > 1 && (long)(particle.Age - 1) * info.Velocity * 15 / 25 >= distance))
				{
					particles[i] = particles[--particleCount];
					particles[particleCount] = null;
					continue;
				}

				// Integer cumulative travel preserves fractional 15/25 speed without floating point.
				var travelled = Math.Min((long)particle.Age * info.Velocity * 15 / 25, distance);
				particle.Position = distance == 0 ? origin : origin + new WVec(
					(int)(direction.X * travelled / distance), (int)(direction.Y * travelled / distance), (int)(direction.Z * travelled / distance));
				particle.Animation?.Tick();
				if (particle.Age < damageStartTicks || particle.Age > damageEndTicks || (particle.Age - damageStartTicks) % damageTicks != 0) continue;

				// Damage is sampled while particles move; arrival expires on the next tick.
				// Weapon warheads still own
				// target relationships, damage types, armor and radial falloff at every impact.
				var canImpact = false;
				foreach (var actor in world.FindActorsOnCircle(particle.Position, detectionRadius))
					if (!actor.IsDead && actor.IsInWorld && args.Weapon.IsValidAgainst(actor, args.SourceActor))
					{
						canImpact = true;
						break;
					}
				if (!canImpact) continue;
				particle.Impacts++;
				args.Weapon.Impact(Target.FromPos(particle.Position), new WarheadArgs(args) {
					ImpactPosition = particle.Position,
					ImpactOrientation = new WRot(WAngle.Zero, WAngle.Zero, args.Facing) });
			}

			if (++age >= emissionTicks && particleCount == 0)
			{
				finished = true;
				world.AddFrameEndTask(w => w.Remove(this));
			}
		}

		public IEnumerable<IRenderable> Render(WorldRenderer wr)
		{
			if (finished) yield break;
			for (var i = 0; i < particleCount; i++)
			{
				var particle = particles[i];
				if (particle.Animation == null || wr.World.FogObscures(particle.Position)) continue;
				foreach (var renderable in particle.Animation.Render(particle.Position, wr.Palette(info.Palette)))
					yield return renderable;
			}
		}
	}
}
