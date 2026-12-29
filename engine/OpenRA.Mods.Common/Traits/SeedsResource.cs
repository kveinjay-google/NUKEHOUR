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

using System.Linq;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	public interface IResourceSeedRateModifier
	{
		int ResourceRate(string resourceType);
	}

	public static class ResourceSeedClock
	{
		// Hundredths of a tick retain fractional bonuses without floating point or random timing.
		public static bool Advance(ref int remaining, int interval, int percent)
		{
			var period = System.Math.Clamp(interval, 1, int.MaxValue / 100) * 100;
			if (remaining == 0)
			{
				remaining = period;
				return true;
			}
			remaining -= System.Math.Clamp(percent, 1, System.Math.Min(period, 400));
			if (remaining > 0)
				return false;
			remaining += period;
			return true;
		}
	}

	[Desc("Lets the actor spread resources around it in a circle.")]
	sealed class SeedsResourceInfo : ConditionalTraitInfo
	{
		public readonly int Interval = 75;
		public readonly string ResourceType = "Ore";
		public readonly int MaxRange = 100;

		public override object Create(ActorInitializer init) { return new SeedsResource(init.Self, this); }
	}

	sealed class SeedsResource : ConditionalTrait<SeedsResourceInfo>, ITick, ISeedableResource, ISync
	{
		readonly SeedsResourceInfo info;
		readonly IResourceLayer resourceLayer;
		readonly IResourceSeedRateModifier rateModifier;

		public SeedsResource(Actor self, SeedsResourceInfo info)
			: base(info)
		{
			this.info = info;
			resourceLayer = self.World.WorldActor.Trait<IResourceLayer>();
			rateModifier = self.World.WorldActor.TraitOrDefault<IResourceSeedRateModifier>();
		}

		[Sync] int ticks;

		void ITick.Tick(Actor self)
		{
			if (IsTraitDisabled)
				return;

			var rate = rateModifier?.ResourceRate(info.ResourceType) ?? 100;
			if (rate > 0 && ResourceSeedClock.Advance(ref ticks, info.Interval, rate))
				Seed(self);
		}

		public void Seed(Actor self)
		{
			var cell = Util.RandomWalk(self.Location, self.World.SharedRandom)
				.Take(info.MaxRange)
				.SkipWhile(p => resourceLayer.GetResource(p).Type == info.ResourceType && !resourceLayer.CanAddResource(info.ResourceType, p))
				.Cast<CPos?>().FirstOrDefault();

			if (cell != null && resourceLayer.CanAddResource(info.ResourceType, cell.Value))
				resourceLayer.AddResource(info.ResourceType, cell.Value);
		}
	}
}
