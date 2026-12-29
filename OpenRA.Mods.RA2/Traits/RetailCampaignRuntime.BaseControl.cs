using System.Linq;
using System.Runtime.CompilerServices;

namespace OpenRA.Mods.RA2.Traits
{
	public sealed partial class RetailCampaignRuntime
	{
		sealed record ScriptedBaseControl(Player OriginalHouse, Player Controller, int Generation);

		readonly ConditionalWeakTable<Actor, ScriptedBaseControl> scriptedBaseControl = new();

		bool IsScriptedBaseControlledBy(Actor actor, Player controller)
			=> actor.Owner == controller && scriptedBaseControl.TryGetValue(actor, out var control) &&
				control.Generation == actor.Generation && control.Controller == controller;

		void UpdateScriptedBaseControl(Player controller, Player originalHouse, bool restore)
		{
			if (controller == null || originalHouse == null)
				return;

			world.AddFrameEndTask(w =>
			{
				foreach (var building in w.Actors.Where(actor => IsLive(actor) && IsBuilding(actor)).ToArray())
				{
					if (restore)
					{
						if (!IsScriptedBaseControlledBy(building, controller) ||
							!scriptedBaseControl.TryGetValue(building, out var control) || control.OriginalHouse != originalHouse)
							continue;

						scriptedBaseControl.Remove(building);
						var owner = !info.MapScenario && playerControlledHouses.Contains(originalHouse.InternalName) ? player : originalHouse;
						building.CancelActivity();
						building.ChangeOwnerSync(owner);
						if (owner == player)
							RememberControlHouse(building, originalHouse, building.Generation);
					}
					else if (ScriptHouse(building) == originalHouse && building.Owner != controller)
					{
						scriptedBaseControl.Remove(building);
						scriptedBaseControl.Add(building, new ScriptedBaseControl(originalHouse, controller, building.Generation + 1));
						building.CancelActivity();
						building.ChangeOwnerSync(controller);
					}
				}
			});
		}
	}
}
