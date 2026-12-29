using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Traits.Render;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Original keyboard diplomacy, infantry cheers and multiplayer taunts.")]
	public class RetailKeyboardCommandsInfo : TraitInfo
	{
		public override object Create(ActorInitializer init) => new RetailKeyboardCommands(init.Self);
	}

	public class RetailKeyboardCommands : IResolveOrder, ISync, IGameSaveTraitData
	{
		readonly Actor self;
		readonly Dictionary<string, bool> overrides = new();
		[Sync] int nextTauntTick;
		public RetailKeyboardCommands(Actor self) { this.self = self; }

		[Sync]
		public int RelationshipStateHash
		{
			get
			{
				var hash = 0;
				foreach (var p in self.World.Players)
					hash = unchecked(hash * 31 + (int)self.Owner.RelationshipWith(p) * 3 + (overrides.TryGetValue(p.InternalName, out var offer) ? offer ? 2 : 1 : 0));
				return hash;
			}
		}

		public static bool CanChangeAlliance(World world, Player source, Player target) =>
			source != null && target != null && source != target && source.Playable && target.Playable &&
			!source.NonCombatant && !target.NonCombatant && source.WinState == WinState.Undefined && target.WinState == WinState.Undefined &&
			!world.Map.Visibility.HasFlag(MapVisibility.MissionSelector) && !world.IsGameOver &&
			!source.PlayerReference.LockTeam && !target.PlayerReference.LockTeam;

		public void ResolveOrder(Actor actor, Order order)
		{
			if (actor != self || order.Subject != self || self.Owner.NonCombatant || self.Owner.WinState != WinState.Undefined)
				return;
			switch (order.OrderString)
			{
				case "RetailToggleAlliance":
					var target = self.World.Players.FirstOrDefault(p => p.InternalName == order.TargetString);
					if (CanChangeAlliance(self.World, self.Owner, target))
						SetAlliance(target, !WantsAlliance(target));
					break;
				case "RetailWaypointPatrol":
					if (order.ExtraActors == null || order.ExtraActors.Length != 1 ||
						!RetailPatrolPath.TryParse(order.TargetString, out var patrolCells)) return;
					var patrolUnit = order.ExtraActors[0];
					if (patrolUnit == null || patrolUnit.Owner != self.Owner || !patrolUnit.IsInWorld || patrolUnit.IsDead) return;
					var movement = patrolUnit.TraitOrDefault<IMove>();
					if (movement != null) patrolUnit.QueueActivity(order.Queued, new RetailPatrolActivity(movement, patrolCells));
					break;
				case "RetailCheer":
					foreach (var unit in self.World.ActorsHavingTrait<WithInfantryBody>().Where(a => a.IsInWorld && !a.IsDead && a.IsIdle && a.Owner == self.Owner))
						foreach (var body in unit.TraitsImplementing<WithInfantryBody>()) body.PlayCheer(unit);
					break;
				case "RetailTaunt":
					if (order.ExtraData < 1 || order.ExtraData > 8 || self.World.WorldTick < nextTauntTick)
						return;
					nextTauntTick = self.World.WorldTick + 75;
					var index = (int)order.ExtraData;
					TextNotificationsManager.AddFeedbackLine("retail-keyboard-taunt-" + index, "player", self.Owner.ResolvedPlayerName);
					var prefix = TauntPrefix(self.Owner.Faction.InternalName);
					var sound = "tau" + prefix + index.ToStringInvariant("D2") + ".wav";
					if (prefix != null && self.World.Map.Exists(sound))
						Game.Sound.Play(SoundType.UI, sound);
					break;
			}
		}

		public static string TauntPrefix(string faction) => faction switch
		{
			"america" => "am", "korea" => "ko", "france" => "fr", "germany" => "ge", "england" => "br",
			"russia" => "ru", "iraq" => "ir", "cuba" => "cu", "libya" => "li", "yuri" => "yu", _ => null
		};

		public bool WantsAlliance(Player target) => overrides.TryGetValue(target.InternalName, out var desired)
			? desired : self.Owner.IsAlliedWith(target);

		void SetAlliance(Player target, bool desired)
		{
			var peer = target.PlayerActor.TraitOrDefault<RetailKeyboardCommands>();
			// An offer alone must never reveal another player's shroud.
			var reciprocal = peer != null && peer.WantsAlliance(self.Owner);
			overrides[target.InternalName] = desired;
			var allied = desired && reciprocal;
			var vision = self.World.ActorsWithTrait<AffectsShroud>().Where(p => p.Actor.IsInWorld).ToArray();
			foreach (var pair in vision) ((INotifyRemovedFromWorld)pair.Trait).RemovedFromWorld(pair.Actor);
			SetRelationship(self.Owner, target, allied);
			SetRelationship(target, self.Owner, allied);
			// Preserve the other side's offer when the actual relationship changes.
			if (peer != null && !peer.overrides.ContainsKey(self.Owner.InternalName))
				peer.overrides[self.Owner.InternalName] = reciprocal;
			foreach (var pair in vision) ((INotifyAddedToWorld)pair.Trait).AddedToWorld(pair.Actor);
		}

		static void SetRelationship(Player source, Player target, bool allied)
		{
			source.AlliedPlayersMask = allied ? source.AlliedPlayersMask.Union(target.PlayerMask) : source.AlliedPlayersMask.Except(target.PlayerMask);
			source.EnemyPlayersMask = allied ? source.EnemyPlayersMask.Except(target.PlayerMask) : source.EnemyPlayersMask.Union(target.PlayerMask);
		}

		List<MiniYamlNode> IGameSaveTraitData.IssueTraitData(Actor actor) => overrides.OrderBy(p => p.Key, StringComparer.Ordinal)
			.Select(p => new MiniYamlNode(p.Key, p.Value ? "True" : "False")).ToList();

		void IGameSaveTraitData.ResolveTraitData(Actor actor, MiniYaml data)
		{
			foreach (var node in data.Nodes)
			{
				var target = self.World.Players.FirstOrDefault(p => p.InternalName == node.Key);
				if (target != null && bool.TryParse(node.Value.Value, out var allied)) SetAlliance(target, allied);
			}
		}
	}
}
