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
using OpenRA.Mods.Common.Effects;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	[Desc("Gives cash to the collector.")]
	sealed class GiveCashCrateActionInfo : CrateActionInfo
	{
		[Desc("Amount of cash to give.")]
		public readonly int Amount = 2000;

		[Desc("Maximum additional random cash, inclusive.")]
		public readonly int RandomBonus = 0;

		[Desc("Should the collected amount be displayed as a cash tick?")]
		public readonly bool UseCashTick = false;

		public override object Create(ActorInitializer init) { return new GiveCashCrateAction(init, this); }
	}

	sealed class GiveCashCrateAction : CrateAction
	{
		readonly GiveCashCrateActionInfo info;
		readonly int? fixedAmount;

		public GiveCashCrateAction(ActorInitializer init, GiveCashCrateActionInfo info)
			: base(init.Self, info)
		{
			this.info = info;
			fixedAmount = init.GetOrDefault<CrateCashAmountInit>()?.Value;
		}

		public override void Activate(Actor collector)
		{
			var maximumBonus = (int)Math.Clamp(info.RandomBonus, 0L,
				Math.Min(int.MaxValue - 1L, int.MaxValue - (long)info.Amount));
			var payout = fixedAmount ?? (info.Amount + (maximumBonus == 0 ? 0 : collector.World.SharedRandom.Next(maximumBonus + 1)));
			collector.World.AddFrameEndTask(w =>
			{
				var amount = collector.Owner.PlayerActor.Trait<PlayerResources>().ChangeCash(payout);

				if (info.UseCashTick)
					w.Add(new FloatingText(collector.CenterPosition, collector.OwnerColor(), FloatingText.FormatCashTick(amount), 30));
			});

			base.Activate(collector);
		}

		public override int GetSelectionShares(Actor collector)
		{
			var pr = collector.Owner.PlayerActor.Trait<PlayerResources>();
			if ((fixedAmount ?? info.Amount) < 0 && pr.GetCashAndResources() == 0)
				return 0;

			return base.GetSelectionShares(collector);
		}
	}

	public sealed class CrateCashAmountInit : ValueActorInit<int>, ISingleInstanceInit
	{
		public CrateCashAmountInit(int value)
			: base(value) { }
	}
}
