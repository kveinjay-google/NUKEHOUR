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
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Activities;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("When returning to a refinery to deliver resources, this actor will teleport if possible.")]
	public sealed class ChronoResourceDeliveryInfo : TraitInfo, Requires<HarvesterInfo>, Requires<MobileInfo>
	{
		[Desc("The number of ticks between each check to see if we can teleport to the refinery.")]
		public readonly int CheckTeleportDelay = 10;

		[Desc("Image used for the teleport effects. Defaults to the actor's type.")]
		public readonly string Image = null;

		[Desc("Sequence used for the effect played where the harvester jumped from.")]
		[SequenceReference("Image", allowNullImage: true)]
		public readonly string WarpInSequence = null;

		[Desc("Sequence used for the effect played where the harvester jumped to.")]
		[SequenceReference("Image", allowNullImage: true)]
		public readonly string WarpOutSequence = null;

		[Desc("Palette to render the warp in/out sprites in.")]
		[PaletteReference]
		public readonly string Palette = "effect";

		[Desc("Sound played where the harvester jumped from.")]
		public readonly string WarpInSound = null;

		[Desc("Sound where the harvester jumped to.")]
		public readonly string WarpOutSound = null;

		public override object Create(ActorInitializer init) { return new ChronoResourceDelivery(this); }
	}

	public sealed class ChronoResourceDelivery : IDockClientMove
	{
		readonly ChronoResourceDeliveryInfo info;

		public ChronoResourceDelivery(ChronoResourceDeliveryInfo info)
		{
			this.info = info;
		}

		bool IDockClientMove.CanMoveToDock(Actor self, Actor hostActor, IDockHost host)
		{
			// Landing must be legal terrain, but temporary occupants are handled by the activity's retry.
			return hostActor.TraitOrDefault<IAcceptResources>() != null &&
				self.Trait<Mobile>().CanEnterCell(self.World.Map.CellContaining(host.DockPosition), check: BlockedByActor.None);
		}

		Activity IDockClientMove.MoveToDock(Actor self, Actor hostActor, IDockHost host)
		{
			return new ChronoResourceTeleport(hostActor, host, info);
		}
	}
}
