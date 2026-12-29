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
using System.Linq;
using OpenRA.Support;
using OpenRA.Traits;

namespace OpenRA.Mods.Common.Traits
{
	public interface IBotOrderFilter { bool AllowBotOrder(Order order); }

	[Desc("Bot that uses BotModules.")]
	[TraitLocation(SystemActors.Player)]
	public sealed class ModularBotInfo : TraitInfo, IBotInfo
	{
		[FieldLoader.Require]
		[Desc("Internal id for this bot.")]
		public readonly string Type = null;

		[FluentReference]
		[Desc("Human-readable name this bot uses.")]
		public readonly string Name = null;

		[Desc("Minimum portion of pending orders to issue each tick (e.g. 5 issues at least 1/5th of all pending orders). " +
			"Excess orders remain queued for subsequent ticks.")]
		public readonly int MinOrderQuotientPerTick = 5;

		string IBotInfo.Type => Type;

		string IBotInfo.Name => Name;

		public override object Create(ActorInitializer init) { return new ModularBot(this, init); }
	}

	public sealed class ModularBot : ITick, IBot, INotifyDamage, ITemporaryBotControl
	{
		public bool IsEnabled;

		readonly ModularBotInfo info;
		readonly World world;
		readonly Queue<Order> orders = new();

		Player player;

		IBotTick[] tickModules;
		IBotRespondToAttack[] attackResponseModules;

		IBotInfo IBot.Info => info;
		Player IBot.Player => player;

		public ModularBot(ModularBotInfo info, ActorInitializer init)
		{
			this.info = info;
			world = init.World;
		}

		// Called by the host's player creation code
		public void Activate(Player p)
		{
			// Bot logic is not allowed to affect world state, and can only act by issuing orders
			// These orders are recorded in the replay, so bots shouldn't be enabled during replays
			if (!p.CanGenerateBotOrders)
				return;

			IsEnabled = true;
			player = p;
			tickModules = p.PlayerActor.TraitsImplementing<IBotTick>().ToArray();
			attackResponseModules = p.PlayerActor.TraitsImplementing<IBotRespondToAttack>().ToArray();
			foreach (var ibe in p.PlayerActor.TraitsImplementing<IBotEnabled>())
				ibe.BotEnabled(this);
		}

		public void DeactivateTemporaryControl()
		{
			IsEnabled = false;
			orders.Clear();
		}

		void IBot.QueueOrder(Order order)
		{
			if (!IsEnabled || !player.CanGenerateBotOrders)
				return;
			if (player?.TemporaryControllerClientId != null && !TemporaryPlayerControl.IsSafeAiOrder(order.OrderString))
				return;
			if (world.WorldActor.TraitsImplementing<IBotOrderFilter>().All(filter => filter.AllowBotOrder(order))) orders.Enqueue(order);
		}

		void ITick.Tick(Actor self)
		{
			if (!IsEnabled || !player.CanGenerateBotOrders || self.World.IsLoadingGameSave)
				return;

			using (new PerfSample("bot_tick"))
			{
				Sync.RunUnsynced(Game.Settings.Debug.SyncCheckBotModuleCode, world, () =>
				{
					foreach (var t in tickModules)
						if (t.IsTraitEnabled())
							t.BotTick(this);
				});
			}

			var ordersToIssueThisTick = Math.Min((orders.Count + info.MinOrderQuotientPerTick - 1) / info.MinOrderQuotientPerTick, orders.Count);
			for (var i = 0; i < ordersToIssueThisTick; i++)
				{
				var order = orders.Dequeue();
				var filters = world.WorldActor.TraitsImplementing<IBotOrderFilter>().ToArray();
				if (order.GroupedActors != null && filters.Any(filter => order.GroupedActors.Any(actor => !filter.AllowBotOrder(Order.FromGroupedOrder(order, actor)))))
				{
					foreach (var actor in order.GroupedActors)
					{
						var individual = Order.FromGroupedOrder(order, actor);
						if (filters.All(filter => filter.AllowBotOrder(individual))) world.IssueOrder(individual);
					}
				}
				else if (filters.All(filter => filter.AllowBotOrder(order))) world.IssueOrder(order);
			}
		}

		void INotifyDamage.Damaged(Actor self, AttackInfo e)
		{
			if (!IsEnabled || !player.CanGenerateBotOrders || self.World.IsLoadingGameSave)
				return;

			RespondToAttack(self, e);
		}

		// Most players have several inactive bots. Capture damage only for the active one.
		void RespondToAttack(Actor self, AttackInfo e)
		{
			using (new PerfSample("bot_attack_response"))
			{
				Sync.RunUnsynced(Game.Settings.Debug.SyncCheckBotModuleCode, world, () =>
				{
					foreach (var t in attackResponseModules)
						if (t.IsTraitEnabled())
							t.RespondToAttack(this, self, e);
				});
			}
		}
	}
}
