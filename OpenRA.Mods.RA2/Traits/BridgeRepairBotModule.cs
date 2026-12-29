using System.Collections.Generic;
using System.Linq;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[TraitLocation(SystemActors.Player)]
	[Desc("Optionally sends one engineer at a time to repair visible, reachable bridges.")]
	public sealed class BridgeRepairBotModuleInfo : TraitInfo, ILobbyOptions
	{
		public const string OptionId = "ai-repair-bridges";

		IEnumerable<LobbyOption> ILobbyOptions.LobbyOptions(MapPreview map)
		{
			yield return new LobbyOption(map, OptionId, "checkbox-ai-repair-bridges.label",
				"checkbox-ai-repair-bridges.description", true, 10,
				new Dictionary<string, string>
				{
					["auto"] = "bridge-repair-auto", ["disabled"] = "bridge-repair-disabled",
					["5"] = "bridge-repair-five", ["10"] = "bridge-repair-ten"
				}, "auto", false);
		}

		public override object Create(ActorInitializer init) => new BridgeRepairBotModule(init.Self);
	}

	public sealed class BridgeRepairBotModule : IBotTick, INotifyCreated
	{
		readonly Actor self;
		readonly bool enabled;
		readonly string repairMode;
		IBotRequestUnitProduction[] builders;
		Actor assignedEngineer;
		bool awaitingEngineer;
		int scanTicks;

		public BridgeRepairBotModule(Actor self)
		{
			this.self = self;
			repairMode = self.World.LobbyInfo.GlobalSettings.OptionOrDefault(BridgeRepairBotModuleInfo.OptionId, "auto");
			enabled = BridgeRepairPolicy.IsEnabled(repairMode);
			scanTicks = BridgeRepairPolicy.ScanIntervalTicks(self.World.Timestep, repairMode);
		}

		void INotifyCreated.Created(Actor actor)
		{
			builders = actor.TraitsImplementing<IBotRequestUnitProduction>().ToArray();
		}

		bool CanRepair(Actor actor)
		{
			if (actor.IsDead || !actor.IsInWorld)
				return false;

			var hut = actor.TraitOrDefault<BridgeHut>();
			if (hut != null)
				return BridgeRepairPolicy.CanRepair(enabled, hut.BridgeDamageState != DamageState.Undamaged,
					hut.Repairing, false, actor.CanBeViewedByPlayer(self.Owner));

			var legacy = actor.TraitOrDefault<LegacyBridgeHut>();
			return legacy?.Bridge != null && BridgeRepairPolicy.CanRepair(enabled,
				legacy.BridgeDamageState != DamageState.Undamaged, legacy.Repairing,
				legacy.Bridge.IsDangling, actor.CanBeViewedByPlayer(self.Owner));
		}

		void IBotTick.BotTick(IBot bot)
		{
			if (!enabled || self.Owner.WinState != WinState.Undefined || --scanTicks > 0)
				return;

			scanTicks = BridgeRepairPolicy.ScanIntervalTicks(self.World.Timestep, repairMode);
			if (assignedEngineer != null && !assignedEngineer.IsDead && assignedEngineer.IsInWorld
				&& assignedEngineer.Owner == self.Owner && !assignedEngineer.IsIdle)
				return;

			assignedEngineer = null;
			var targets = self.World.Actors.Where(CanRepair).ToArray();
			if (targets.Length == 0)
			{
				awaitingEngineer = false;
				return;
			}

			var engineers = self.World.Actors.Where(a => a.Owner == self.Owner && !a.IsDead && a.IsInWorld
				&& a.Info.HasTraitInfo<RepairsBridgesInfo>() && a.Info.HasTraitInfo<IPositionableInfo>()).ToArray();
			foreach (var engineer in engineers.Where(a => a.IsIdle))
			{
				var target = targets.ClosestToWithPathFrom(engineer);
				if (target == null)
					continue;

				bot.QueueOrder(new Order("RepairBridge", engineer, Target.FromActor(target), false));
				assignedEngineer = engineer;
				awaitingEngineer = false;
				return;
			}

			// Do not accumulate requests or replace engineers already capturing or unable to reach a bridge.
			var builder = builders.FirstEnabledTraitOrDefault();
			if (builder == null)
				return;

			var pending = builder.RequestedProductionCount(bot, "engineer")
				+ self.World.ActorsWithTrait<ProductionQueue>()
					.Where(a => a.Actor.Owner == self.Owner)
					.Sum(a => a.Trait.AllQueued().Count(item => item.Item == "engineer"));
			if (BridgeRepairPolicy.CanRequestEngineer(engineers.Length, pending))
			{
				builder.RequestUnitProduction(bot, "engineer");
				pending++;
			}

			// Follow the outstanding purchase promptly instead of waiting another five minutes.
			awaitingEngineer |= pending > 0;
			if (awaitingEngineer)
				scanTicks = 25;
		}
	}
}
