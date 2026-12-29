using System.Collections.Generic;
using System.Linq;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	public sealed partial class RetailCampaignRuntime
	{
		sealed class StartingTechno
		{
			public string Key;
			public Player House;
			public ActorReference Reference;
			public Actor Current;
		}

		readonly List<StartingTechno> startingTechnos = new();

		void RememberStartingTechnos(IReadOnlyDictionary<string, Actor> spawned, IReadOnlyDictionary<Actor, Player> assignments)
		{
			foreach (var definition in world.Map.ActorDefinitions)
				if (spawned.TryGetValue(definition.Key, out var actor) && IsBattlefieldActor(actor) && HasLocation(actor))
					startingTechnos.Add(new StartingTechno
					{
						Key = definition.Key,
						// Ownership changes queued during map load take effect at frame end.
						House = assignments?.GetValueOrDefault(actor) ?? ScriptHouse(actor),
						Reference = new ActorReference(definition.Value.Value, definition.Value.ToDictionary()),
						Current = actor,
					});
		}

		static ActorReference RestoredTechnoReference(ActorReference source, bool building)
		{
			var reference = source.Clone();
			reference.RemoveAll<HealthInit>();
			reference.Add(new HealthInit(100));
			if (building)
			{
				reference.RemoveAll<SkipMakeAnimsInit>();
				reference.Add(new SkipMakeAnimsInit());
			}
			return reference;
		}

		void RestoreStartingTechnos(Player house, bool buildingsOnly)
		{
			if (house == null) return;
			// Resolve and create at frame end so repeated actions in one Tick cannot duplicate an actor.
			foreach (var initial in startingTechnos.Where(techno => techno.House == house && (!buildingsOnly || IsBuilding(techno.Current))))
				world.AddFrameEndTask(w =>
				{
					if (IsLive(initial.Current))
					{
						var health = initial.Current.TraitOrDefault<IHealth>();
						if (health != null && health.HP < health.MaxHP)
							health.InflictDamage(initial.Current, w.WorldActor, new Damage(health.HP - health.MaxHP), true);
						return;
					}

					var building = IsBuilding(initial.Current);
					var reference = RestoredTechnoReference(initial.Reference, building);
					var location = reference.Get<LocationInit>().Value;
					var ai = w.Map.Rules.Actors[reference.Type];
					if (!(building ? PrepareScenarioBuildingSite(ai, location) : PrepareStartingUnitSite(ai, location)))
					{
						Log.Write("debug", $"Campaign {info.Mission}: restore blocked for {initial.Key} at {location}.");
						return;
					}

					if (!building && w.WorldActor.TraitOrDefault<IResourceLayer>() is { } resources)
						resources.ClearResources(location);

					var owner = !info.MapScenario && playerControlledHouses.Contains(house.InternalName) ? player : house;
					reference.RemoveAll<OwnerInit>();
					reference.Add(new OwnerInit(owner));
					var previous = initial.Current;
					var restored = w.CreateActor(true, reference);
					RememberControlHouse(restored, house, restored.Generation);
					initial.Current = restored;
					w.WorldActor.Trait<SpawnMapActors>().Actors[initial.Key] = restored;
					foreach (var state in triggers.Values)
					{
						var index = state.Actors.IndexOf(previous);
						if (index < 0) continue;
						state.Actors[index] = restored;
						state.PreviousHealth.Remove(previous.ActorID);
						if (restored.TraitOrDefault<IHealth>() is { } health) state.PreviousHealth[restored.ActorID] = health.HP;
					}
					TraceCampaignGuidance($"restored-starting-actor={initial.Key}; type={reference.Type}; house={house.InternalName}");
				});
		}

		bool PrepareStartingUnitSite(ActorInfo actor, CPos location)
		{
			if (!world.Map.Contains(location))
				return false;

			var mobile = actor.TraitInfoOrDefault<MobileInfo>();
			if (mobile == null)
				return true;

			BumpScenarioMobileActors(new HashSet<CPos> { location });
			return mobile.CanEnterCell(world, null, location) && mobile.CanStayInCell(world, location);
		}
	}
}
