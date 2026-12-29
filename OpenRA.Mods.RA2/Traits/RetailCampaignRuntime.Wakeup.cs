using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Mods.Common.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	public sealed partial class RetailCampaignRuntime
	{
		enum DormantMission { Sleep, Harmless }

		readonly Dictionary<Actor, (DormantMission Mission, UnitStance PreviousStance)> sleepingWakeupActors = new();
		readonly Dictionary<Actor, int> retailActorGroups = new();

		bool IsOnDormantMission(Actor actor) => sleepingWakeupActors.ContainsKey(actor) &&
			actor.TraitOrDefault<AutoTarget>() is { Stance: UnitStance.HoldFire };

		void InitializeWakeupActors(IReadOnlyDictionary<string, Actor> spawned)
		{
			var wakeupTargets = triggers.Values
				.Where(state => source.Actions.TryGetValue(state.Trigger.Key, out var actions) &&
					actions.Operations.Any(action => action.Opcode == 81))
				.SelectMany(state => state.Actors).ToHashSet();
			var wakeAllSleepers = source.Actions.Values.Any(actions => actions.Operations.Any(action => action.Opcode == 82));
			var wakeAllHarmless = source.Actions.Values.Any(actions => actions.Operations.Any(action => action.Opcode == 83));
			if (wakeupTargets.Count == 0 && !wakeAllSleepers && !wakeAllHarmless)
				return;

			// The actor's initial mission is field 7 in these retail placement tables.
			foreach (var section in new[] { "Units", "Infantry", "Aircraft" })
				foreach (var row in missionIni.GetSection(section, true))
				{
					if (!spawned.TryGetValue($"{section}@{row.Key}", out var actor) ||
						!IsLive(actor))
						continue;

					var missionName = row.Value.Split(',').ElementAtOrDefault(6)?.Trim();
					DormantMission mission;
					if (string.Equals(missionName, "Sleep", StringComparison.OrdinalIgnoreCase))
						mission = DormantMission.Sleep;
					else if (string.Equals(missionName, "Harmless", StringComparison.OrdinalIgnoreCase))
						mission = DormantMission.Harmless;
					else
						continue;

					if (wakeupTargets.Contains(actor) || (wakeAllSleepers && mission == DormantMission.Sleep) ||
						(wakeAllHarmless && mission == DormantMission.Harmless))
						PutActorToSleep(actor, mission);
				}
		}

		void PutActorToSleep(Actor actor, DormantMission mission)
		{
			if (actor.TraitOrDefault<AutoTarget>() is { } autoTarget)
			{
				var stance = sleepingWakeupActors.TryGetValue(actor, out var previous)
					? previous.PreviousStance : autoTarget.Stance;
				sleepingWakeupActors[actor] = (mission, stance);
				autoTarget.SetStance(actor, UnitStance.HoldFire);
			}
		}

		void ClearSleepingMission(Actor actor)
		{
			if (sleepingWakeupActors.Remove(actor, out var previous) && IsLive(actor) &&
				actor.TraitOrDefault<AutoTarget>() is { Stance: UnitStance.HoldFire } autoTarget)
				autoTarget.SetStance(actor, previous.PreviousStance);
		}

		void WakeAttachedActors(TriggerState state)
		{
			foreach (var actor in state.Actors)
				WakeActor(actor);
		}

		void WakeActorsOnMission(DormantMission mission)
		{
			var actors = sleepingWakeupActors.Where(entry => entry.Value.Mission == mission)
				.Select(entry => entry.Key).OrderBy(actor => actor.ActorID).ToArray();
			foreach (var actor in actors)
				WakeActor(actor);
		}

		void WakeActorGroup(int group)
		{
			var members = sleepingWakeupActors.Keys.Where(actor =>
				retailActorGroups.TryGetValue(actor, out var actorGroup) && actorGroup == group)
				.OrderBy(actor => actor.ActorID).ToArray();
			foreach (var actor in members)
				WakeActor(actor);
		}

		void WakeActor(Actor actor)
		{
			if (sleepingWakeupActors.Remove(actor) && IsLive(actor) &&
				actor.TraitOrDefault<AutoTarget>() is { Stance: UnitStance.HoldFire } autoTarget)
				autoTarget.SetStance(actor, UnitStance.Defend);
		}
	}
}
