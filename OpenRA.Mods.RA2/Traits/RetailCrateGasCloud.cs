// Copyright (c) The OpenRA Developers and Contributors
// Distributed under the GNU General Public License, version 3 or later.

using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Effects;
using OpenRA.GameRules;
using OpenRA.Graphics;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	sealed class RetailCrateGasCloud : IEffect, ISync
	{
		const int DamageInterval = 60;
		const int MaxExistenceCounter = 1000;
		const int FrameAdvance = 4;
		const int FadeFrames = 12;
		const int RetailLepton = 4;
		const string Image = "retail-chemical-cloud";
		readonly Actor source;
		readonly WeaponInfo weapon;
		readonly Animation animation;
		[Sync] readonly int activeTicks;
		[Sync] WPos position;
		[Sync] WVec velocity;
		[Sync] int age;

		public RetailCrateGasCloud(Actor source, WPos position, WeaponInfo weapon)
		{
			this.source = source;
			this.position = position;
			this.weapon = weapon;
			var world = source.World;
			activeTicks = MaxExistenceCounter + world.SharedRandom.Next(MaxExistenceCounter);
			if (!world.Map.Sequences.HasImage(Image) || !world.Map.Sequences.HasSequence(Image, "idle"))
				return;

			animation = new Animation(world, Image);
			animation.PlayFetchIndex("idle", () => Math.Min(age < activeTicks
				? age / FrameAdvance % 28
				: (age - activeTicks) / FrameAdvance, animation.CurrentSequence.Length - 1));
		}

		public void Tick(World world)
		{
			if (++age >= activeTicks + FadeFrames * FrameAdvance)
			{
				world.AddFrameEndTask(w => w.Remove(this));
				return;
			}

			// The original gas update perturbs one velocity component on one in eight ticks.
			if (world.SharedRandom.Next(8) == 0)
			{
				var adjustX = world.SharedRandom.Next(2) == 0;
				var delta = world.SharedRandom.Next(-1, 2) * RetailLepton;
				velocity = new WVec(
					Math.Clamp(velocity.X + (adjustX ? delta : 0), -2 * RetailLepton, 2 * RetailLepton),
					Math.Clamp(velocity.Y + (adjustX ? 0 : delta), -2 * RetailLepton, 2 * RetailLepton), 0);
			}

			var next = position + velocity;
			var cell = world.Map.CellContaining(next);
			if (!world.Map.Contains(cell))
			{
				world.AddFrameEndTask(w => w.Remove(this));
				return;
			}

			position = next;
			if (age >= activeTicks || age % DamageInterval != 0)
				return;

			foreach (var victim in world.ActorMap.GetActorsAt(cell).Distinct().ToArray())
				if (!victim.IsDead)
					weapon.Impact(Target.FromActor(victim), source);
		}

		public IEnumerable<IRenderable> Render(WorldRenderer renderer)
		{
			if (animation == null || renderer.World.FogObscures(position))
				yield break;

			foreach (var renderable in animation.Render(position, renderer.Palette("effect")))
				yield return renderable is SpriteRenderable sprite ? sprite.WithAlpha(0.5f) : renderable;
		}
	}
}
