using System;
using System.Collections.Generic;
using OpenRA.GameRules;
using OpenRA.Graphics;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Projectiles
{
	[Desc("A planted timed explosive that stays attached to its target until detonation.")]
	public sealed class AttachedTimedBombInfo : IProjectileInfo
	{
		public readonly int FuseTicks = 100;
		public readonly string Image = "bombcurs";
		[SequenceReference(nameof(Image))]
		public readonly string Sequence = "idle";
		[PaletteReference]
		public readonly string Palette = "mouse";
		public IProjectile Create(ProjectileArgs args) => new AttachedTimedBomb(this, args);
	}

	public sealed class AttachedBombFuse
	{
		public int Remaining { get; private set; }
		public WPos Position { get; private set; }
		public bool Finished { get; private set; }
		public AttachedBombFuse(int ticks, WPos position)
		{
			if (ticks <= 0) throw new ArgumentOutOfRangeException(nameof(ticks));
			Remaining = ticks; Position = position;
		}

		// A removed/dead victim must not leave a ghost explosion at its old coordinates.
		public bool Tick(bool targetExists, WPos targetPosition)
		{
			if (Finished) return false;
			if (!targetExists) { Finished = true; return false; }
			Position = targetPosition;
			if (--Remaining > 0) return false;
			Finished = true;
			return true;
		}
	}

	sealed class AttachedTimedBomb : IProjectile, ISync
	{
		readonly ProjectileArgs args;
		readonly AttachedTimedBombInfo info;
		readonly Actor victim;
		readonly AttachedBombFuse fuse;
		readonly Animation animation;
		[Sync] WPos position;
		[Sync] int remaining;

		public AttachedTimedBomb(AttachedTimedBombInfo info, ProjectileArgs args)
		{
			this.args = args; this.info = info;
			victim = args.GuidedTarget.Type == TargetType.Actor ? args.GuidedTarget.Actor : null;
			position = victim?.CenterPosition ?? args.PassiveTarget;
			fuse = new AttachedBombFuse(info.FuseTicks, position);
			remaining = fuse.Remaining;
			animation = new Animation(args.SourceActor.World, info.Image);
			animation.PlayRepeating(info.Sequence);
		}

		public void Tick(World world)
		{
			if (fuse.Finished) return;
			var exists = victim == null || (!victim.IsDead && victim.IsInWorld);
			var detonate = fuse.Tick(exists, exists && victim != null ? victim.CenterPosition : position);
			position = fuse.Position; remaining = fuse.Remaining;
			if (fuse.Finished)
			{
				if (detonate)
				{
					var warheadArgs = new WarheadArgs(args) { ImpactPosition = position };
					// Use the current position to retain the original radial blast behavior.
					args.Weapon.Impact(Target.FromPos(position), warheadArgs);
				}
				world.AddFrameEndTask(w => w.Remove(this));
			}
			else animation.Tick();
		}

		public IEnumerable<IRenderable> Render(WorldRenderer wr)
		{
			if (fuse.Finished || wr.World.FogObscures(position)) yield break;
			foreach (var renderable in animation.Render(position, wr.Palette(info.Palette)))
				yield return renderable;
		}
	}
}
