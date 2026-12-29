using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.RA2.Content;
using OpenRA.Mods.RA2.Missions;
using OpenRA.Primitives;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	public sealed partial class RetailCampaignRuntime : IBotOrderFilter, IBotBaseCenter
	{
		readonly List<LegacyMapAiTrigger> mapAi = new();
		readonly HashSet<Player> housesWithStoppedMapAi = new();
		readonly Dictionary<Player, int> mapAiTeamRatios = new();
		readonly Dictionary<Player, CPos> scriptedBaseCenters = new();
		readonly Dictionary<Player, CPos> autonomousBaseCenters = new();
		readonly HashSet<Player> housesWithoutAutonomousBaseBuilding = new();
		int mapScenarioCreatedThisTick;
		double mapAiSuccessDelta;
		double mapAiFailureDelta;
		double mapAiTrackRecordCoefficient;
		double mapAiMinorSuperReadyPercent;
		readonly bool mapAiAudit = Environment.GetEnvironmentVariable("OPENRA_RA2_MAP_AI_AUDIT") == "1";
		bool IBotOrderFilter.AllowBotOrder(Order order) => order.Subject == null ||
			(!IsOnDormantMission(order.Subject) && (!info.MapScenario ||
			!teamScripts.Any(s => s.Actors.Contains(order.Subject))));

		CPos? IBotBaseCenter.ScriptedBaseCenter(Player owner)
			=> scriptedBaseCenters.TryGetValue(owner, out var center) || autonomousBaseCenters.TryGetValue(owner, out center)
				? center : (CPos?)null;

		bool IBotBaseCenter.AllowsAutonomousBaseBuilding(Player owner)
			=> !housesWithoutAutonomousBaseBuilding.Contains(owner);

		void SetAutonomousBaseBuilding(Player owner, bool enabled)
		{
			if (owner == null || !owner.IsBot || owner.NonCombatant)
				return;

			if (!enabled)
			{
				housesWithoutAutonomousBaseBuilding.Add(owner);
				autonomousBaseCenters.Remove(owner);
				return;
			}

			housesWithoutAutonomousBaseBuilding.Remove(owner);
			var building = world.Actors.FirstOrDefault(a => IsLive(a) && a.Owner == owner && IsBuilding(a));
			if (building != null)
				autonomousBaseCenters[owner] = building.Location;
			EnsureHouseCanAct(owner);
		}

		void SetScriptedBaseCenter(Player owner, int waypoint)
		{
			if (owner != null && WaypointCell(waypoint) is { } center && world.Map.Contains(center))
				scriptedBaseCenters[owner] = center;
		}

		void ClearScriptedBaseCenter(Player owner)
		{
			if (owner != null)
				scriptedBaseCenters.Remove(owner);
		}

		void LoadMapAi()
		{
			mapAiSuccessDelta = MapAiRuleNumber("AITriggerSuccessWeightDelta", 20);
			mapAiFailureDelta = MapAiRuleNumber("AITriggerFailureWeightDelta", -50);
			mapAiTrackRecordCoefficient = MapAiRuleNumber("AITriggerTrackRecordCoefficient", 1);
			mapAiMinorSuperReadyPercent = ReadMinorSuperReadyPercent();
			foreach (var row in source.AITriggerTypes)
			{
				var enabled = missionIni.GetSection("AITriggerTypesEnable", true).GetValue(row.Key, "yes");
				mapAi.Add(LegacyMapAiSemantics.Parse(row.Key, row.Value, enabled.ToLowerInvariant() is "1" or "yes" or "true"));
			}
		}

		double MapAiRuleNumber(string key, double fallback)
		{
			var retailValue = retailRulesIni?.GetSection("General", true).GetValue(key, "");
			var value = missionIni.GetSection("General", true).GetValue(key, retailValue ?? "");
			return double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) &&
				double.IsFinite(number) ? number : fallback;
		}

		double ReadMinorSuperReadyPercent() => Math.Clamp(MapAiRuleNumber("AIMinorSuperReadyPercent", 0.7), 0, 1);

		static bool MeetsMinorSuperChargeThreshold(SupportPowerInstance power, double threshold) =>
			power.TotalTicks == 0 || (double)(power.TotalTicks - power.RemainingTicks) / power.TotalTicks >= threshold;

		void EndTeamScript(TeamScriptState state)
		{
			if (!teamScripts.Remove(state))
				return;

			foreach (var trigger in mapAi)
				if (string.Equals(trigger.Team, state.TeamId, StringComparison.OrdinalIgnoreCase))
					trigger.RecordTeamResult(state.Succeeded, mapAiSuccessDelta, mapAiFailureDelta, mapAiTrackRecordCoefficient);
		}

		void SetMapAiTeamRatio(Player owner, int percent)
		{
			if (owner != null)
				mapAiTeamRatios[owner] = Math.Clamp(percent, 0, 100);
		}

		bool PassesMapAiTeamRatio(Player owner)
		{
			return !mapAiTeamRatios.TryGetValue(owner, out var ratio) || ratio == 100 ||
				(ratio > 0 && world.SharedRandom.Next(100) < ratio);
		}

		void TickMapAi()
		{
			if (!info.MapScenario || ticks % 125 != 0) return;
			foreach (var owner in world.Players.Where(p => p.IsBot && !p.NonCombatant && p.WinState == WinState.Undefined))
			{
				if (housesWithStoppedMapAi.Contains(owner))
					continue;

				var eligible = mapAi.Where(t => t.Enabled && t.Weight > 0 && MapAiHouseMatches(t, owner) && MapAiCondition(t, owner)).ToArray();
				if (eligible.Length == 0 || !PassesMapAiTeamRatio(owner)) continue;
				var total = eligible.Sum(t => t.Weight);
				var weight = eligible.Length == 1 ? 0 : world.SharedRandom.Next() * (total / int.MaxValue);
				var selected = eligible[^1];
				foreach (var candidate in eligible)
				{
					if (weight < candidate.Weight)
					{
						selected = candidate;
						break;
					}

					weight -= candidate.Weight;
				}
				TryRecruitMapTeam(selected.Team, owner, true);
				if (selected.SecondTeam != "<none>") TryRecruitMapTeam(selected.SecondTeam, owner, true);
			}
		}
		bool MapAiHouseMatches(LegacyMapAiTrigger trigger, Player owner)
		{
			var difficulty = owner.BotType ?? "";
			if (difficulty.Contains("easy") && !trigger.Easy || difficulty.Contains("hard") && !trigger.Hard ||
				!difficulty.Contains("easy") && !difficulty.Contains("hard") && !trigger.Normal) return false;
			var faction = owner.Faction.InternalName;
			var side = faction == "yuri" ? 3 : new[] { "russia", "iraq", "cuba", "libya" }.Contains(faction) ? 2 : 1;
			if (trigger.Side != 0 && trigger.Side != side) return false;
			return trigger.House == "<all>" || ScenarioFaction(trigger.House) == faction || ResolvePlayer(trigger.House) == owner;
		}
		bool MapAiCondition(LegacyMapAiTrigger trigger, Player owner)
		{
			if (trigger.Condition == -1) return true;
			if (trigger.Condition is 2 or 3)
			{
				var requiredPower = trigger.Condition == 2 ? PowerState.Low : PowerState.Critical;
				return world.Players.Any(enemy => !enemy.NonCombatant && enemy.WinState != WinState.Lost &&
					owner.RelationshipWith(enemy) == PlayerRelationship.Enemy &&
					enemy.PlayerActor.TraitOrDefault<PowerManager>()?.PowerState == requiredPower);
			}
			if (trigger.Condition is 5 or 6)
			{
				var launcher = trigger.Condition == 5 ? "nairon" : "gacsph";
				var powers = owner.PlayerActor.TraitOrDefault<SupportPowerManager>();
				return powers != null && world.Map.Rules.Actors.TryGetValue(launcher, out var actor) &&
					actor.TraitInfos<SupportPowerInfo>().Any(info => powers.Powers.Values.Any(power =>
						power.Active && !power.Disabled && power.Info?.OrderName == info.OrderName &&
						MeetsMinorSuperChargeThreshold(power, mapAiMinorSuperReadyPercent)));
			}
			var owners = trigger.Condition == 1 ? new[] { owner } :
				world.Players.Where(p => trigger.Condition == 7 ? p.NonCombatant : owner.RelationshipWith(p) == PlayerRelationship.Enemy).ToArray();
			if (trigger.Condition == 4)
				return owners.Any(p => LegacyMapAiSemantics.Compare(p.PlayerActor.TraitOrDefault<PlayerResources>()?.Cash ?? 0, trigger.Threshold, trigger.Comparison));
			var type = Ra2ActorTypeCatalog.Normalize(trigger.Actor);
			return owners.Any(p => LegacyMapAiSemantics.Compare(world.Actors.Count(a => IsLive(a) && a.Owner == p && a.Info.Name == type), trigger.Threshold, trigger.Comparison));
		}
		void TryRecruitMapTeam(string id, Player owner, bool queueMissing)
		{
			if (owner == null || !source.TeamTypes.TryGetValue(id, out var team) || !source.TaskForces.TryGetValue(team.TaskForce, out var task)) return;
			var max = Math.Clamp(ParseInt(missionIni.GetSection(id, true).GetValue("Max", "1")), 0, 16);
			if (max == 0 || teamScripts.Count(s => s.TeamId == id && s.Actors.Any(a => IsLive(a) && a.Owner == owner)) >= max) return;
			var actors = new List<Actor>(); var complete = true;
			var queues = world.Actors.Where(a => IsLive(a) && a.Owner == owner).SelectMany(a => a.TraitsImplementing<ProductionQueue>()).ToArray();
			foreach (var entry in task.Entries.GroupBy(e => Ra2ActorTypeCatalog.Normalize(e.ActorType)).Select(g => new Ra2MissionTaskForceEntry(g.Sum(e => e.Count), g.Key)))
			{
				var type = Ra2ActorTypeCatalog.Normalize(entry.ActorType);
				var members = world.Actors.Where(a => IsLive(a) && a.Owner == owner && a.Info.Name == type &&
					!IsOnDormantMission(a) && !teamScripts.Any(s => s.Actors.Contains(a))).Take(entry.Count).ToArray();
				actors.AddRange(members);
				if (members.Length == entry.Count) continue;
				complete = false;
				if (!queueMissing) continue;
				var queued = queues.Sum(q => q.AllQueued().Count(item => item.Item == type));
				var missing = LegacyMapAiSemantics.MissingProduction(entry.Count, members.Length, queued);
				var queue = queues.FirstOrDefault(q => q.BuildableItems().Any(a => a.Name == type));
				if (missing > 0 && queue != null)
					{
						queue.ResolveOrder(queue.Actor, Order.StartProduction(queue.Actor, type, missing));
						if (mapAiAudit) Log.Write("debug", $"Map AI production: tick={ticks}; owner={owner.InternalName}; team={id}; type={type}; missing={missing}; queued={queue.AllQueued().Count(i => i.Item == type)}; cash={owner.PlayerActor.Trait<PlayerResources>().Cash}.");
					}
			}
			if ((!complete && team.Full) || actors.Count == 0) return;
			if (!teams.TryGetValue(id, out var all)) teams[id] = all = new List<Actor>();
			all.RemoveAll(a => !IsLive(a)); all.AddRange(actors);
			StartTeamScript(id, team, actors);
			if (mapAiAudit) Log.Write("debug", $"Map AI team ready: tick={ticks}; owner={owner.InternalName}; team={id}; members={actors.Count}; cash={owner.PlayerActor.Trait<PlayerResources>().Cash}.");
		}
		static string ScenarioFaction(string house) => house.ToLowerInvariant() switch
		{
			"british" => "england", "french" => "france", "germans" => "germany", "americans" => "america",
			"alliance" => "korea", "russians" => "russia", "confederation" => "cuba", "africans" => "libya",
			"arabs" => "iraq", "yuricountry" => "yuri", _ => null
		};
	}
}
