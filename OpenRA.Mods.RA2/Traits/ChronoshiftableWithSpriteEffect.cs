#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using OpenRA.Activities;
using OpenRA.Mods.Cnc.Traits;
using OpenRA.Mods.Common.Effects;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Can be teleported via Chronoshift power.")]
	public class ChronoshiftableWithSpriteEffectInfo : ChronoshiftableInfo
	{
		[Desc("Image used for the teleport effects. Defaults to the actor's type.")]
		public readonly string Image = null;

		[Desc("Sequence used for the effect played where the unit jumped from.")]
		[SequenceReference("Image", allowNullImage: true)]
		public readonly string WarpInSequence = null;

		[Desc("Sequence used for the effect played where the unit jumped to.")]
		[SequenceReference("Image", allowNullImage: true)]
		public readonly string WarpOutSequence = null;

		[Desc("Palette to render the warp in/out sprites in.")]
		[PaletteReference]
		public readonly string Palette = "effect";

		public override object Create(ActorInitializer init) { return new ChronoshiftableWithSpriteEffect(init, this); }
	}

	public class ChronoshiftableWithSpriteEffect : Chronoshiftable
	{
		readonly ChronoshiftableWithSpriteEffectInfo info;

		public ChronoshiftableWithSpriteEffect(ActorInitializer init, ChronoshiftableWithSpriteEffectInfo info)
			: base(init, info)
		{
			this.info = info;
		}

		bool IsLethalTerrain(Actor self, CPos target)
		{
			var mobile = self.TraitOrDefault<Mobile>();
			var map = self.World.Map;
			if (mobile == null || !map.Contains(target) || target.Layer != 0 || mobile.CanExistInCell(target))
				return false;

			// A land unit may start on a bridge above water. Use the destination
			// terrain first, after checking the locomotor (including amphibious movement).
			return map.GetTerrainInfo(target).Type == "Water" ||
				(self.Location.Layer == 0 && map.GetTerrainInfo(self.Location).Type == "Water");
		}

		public override bool CanChronoshiftTo(Actor self, CPos targetLocation)
		{
			return !IsTraitDisabled && (base.CanChronoshiftTo(self, targetLocation) || IsLethalTerrain(self, targetLocation));
		}

		public override bool Teleport(Actor self, CPos targetLocation, int duration, bool killCargo, Actor chronosphere)
		{
			if (IsTraitDisabled || !self.World.Map.Contains(targetLocation))
				return false;

			var lethal = !info.ExplodeInstead && IsLethalTerrain(self, targetLocation);
			var image = info.Image ?? self.Info.Name;

			var cachedSourcePosition = self.CenterPosition;
			var cachedTargetPosition = self.World.Map.CenterOfCell(targetLocation);

			self.World.AddFrameEndTask(w =>
			{
				if (info.WarpInSequence != null)
					w.Add(new SpriteEffect(cachedSourcePosition, w, image, info.WarpInSequence, info.Palette));

				if (info.WarpOutSequence != null)
					w.Add(new SpriteEffect(cachedTargetPosition, w, image, info.WarpOutSequence, info.Palette));
			});

			if (!lethal)
				return base.Teleport(self, targetLocation, duration, killCargo, chronosphere);

			// Do not use normal Teleport's nearest-passable-cell fallback here.
			self.QueueActivity(false, new CallFunc(() =>
			{
				if (self.IsDead || self.Disposed || !chronosphere.Owner.Shroud.IsExplored(targetLocation))
					return;

				Game.Sound.Play(SoundType.World, info.ChronoshiftSound, self.CenterPosition);
				self.Trait<IPositionable>().SetPosition(self, targetLocation);
				self.Generation++;
				Game.Sound.Play(SoundType.World, info.ChronoshiftSound, self.CenterPosition);

				// Passengers cannot escape a transport destroyed by an invalid landing.
				var cargo = self.TraitOrDefault<Cargo>();
				while (cargo != null && !cargo.IsEmpty())
					cargo.Unload(self).Kill(chronosphere, info.DamageTypes);

				foreach (var effect in self.World.ActorsWithTrait<ChronoshiftPostProcessEffect>())
					effect.Trait.Enable();
				self.Kill(chronosphere, info.DamageTypes);
			}));
			return true;
		}
	}
}
