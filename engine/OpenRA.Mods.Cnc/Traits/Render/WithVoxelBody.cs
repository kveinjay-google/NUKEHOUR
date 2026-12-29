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

using System;
using System.Collections.Generic;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.Cnc.Traits.Render
{
	[Desc("Also returns a default selection size that is calculated automatically from the voxel dimensions.")]
	public class WithVoxelBodyInfo : ConditionalTraitInfo, IRenderActorPreviewVoxelsInfo, Requires<RenderVoxelsInfo>
	{
		public readonly string Sequence = "idle";
		public readonly WVec Offset;

		[Desc("Defines if the Voxel should have a shadow.")]
		public readonly bool ShowShadow = true;

		public override object Create(ActorInitializer init) { return new WithVoxelBody(init.Self, this); }

		public IEnumerable<ModelAnimation> RenderPreviewVoxels(IModelCache cache,
			ActorPreviewInitializer init, RenderVoxelsInfo rv, string image, Func<WRot> orientation, int facings, PaletteReference p)
		{
			var body = init.Actor.TraitInfo<BodyOrientationInfo>();
			var model = cache.GetModelSequence(image, Sequence);
			yield return new ModelAnimation(model, () => Offset,
				() => body.QuantizeOrientation(orientation(), facings),
				() => false, () => 0, ShowShadow);
		}
	}

	public class WithVoxelBody : ConditionalTrait<WithVoxelBodyInfo>, IAutoMouseBounds
	{
		ModelAnimation modelAnimation;
		readonly Actor self;
		readonly BodyOrientation body;
		string image;
		string sequence;
		readonly RenderVoxels rv;

		public WithVoxelBody(Actor self, WithVoxelBodyInfo info)
			: base(info)
		{
			this.self = self;
			body = self.Trait<BodyOrientation>();
			rv = self.Trait<RenderVoxels>();
			SetBodyModel(rv.Image, info.Sequence);
		}

		public void SetBodySequence(string modelImage, string modelSequence)
		{
			if ((image != modelImage || sequence != modelSequence) &&
				rv.Renderer.ModelCache.HasModelSequence(modelImage, modelSequence))
				SetBodyModel(modelImage, modelSequence);
		}

		void SetBodyModel(string modelImage, string modelSequence)
		{
			var model = rv.Renderer.ModelCache.GetModelSequence(modelImage, modelSequence);
			var animation = new ModelAnimation(model, () => Info.Offset,
				() => body.QuantizeOrientation(self.Orientation),
				() => IsTraitDisabled, () => 0, Info.ShowShadow);

			if (image != null)
				rv.Remove(modelAnimation);

			modelAnimation = animation;
			image = modelImage;
			sequence = modelSequence;
			rv.Add(modelAnimation);
			if (self.IsInWorld)
				self.World.ScreenMap.AddOrUpdate(self);
		}

		Rectangle IAutoMouseBounds.AutoMouseoverBounds(Actor self, WorldRenderer wr)
		{
			return modelAnimation.ScreenBounds(self.CenterPosition, wr, rv.Info.Scale);
		}
	}
}
