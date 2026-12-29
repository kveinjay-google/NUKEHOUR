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

using System.Collections.Generic;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Lint;
using OpenRA.Traits;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic.Ingame
{
	[ChromeLogicArgsHotkeys("SelectAllUnitsKey")]
	public class SelectAllUnitsHotkeyLogic : SingleHotkeyBaseLogic
	{
		readonly World world;
		readonly WorldRenderer worldRenderer;
		readonly ISelection selection;
		readonly bool selectAcrossMap;

		public readonly string ClickSound = ChromeMetrics.Get<string>("ClickSound");

		[FluentReference("units")]
		const string SelectedUnitsAcrossScreen = "selected-units-across-screen";

		[FluentReference("units")]
		const string SelectedUnitsAcrossMap = "selected-units-across-map";

		[ObjectCreator.UseCtor]
		public SelectAllUnitsHotkeyLogic(Widget widget, ModData modData, WorldRenderer worldRenderer, World world, Dictionary<string, MiniYaml> logicArgs)
			: base(widget, modData, "SelectAllUnitsKey", "WORLD_KEYHANDLER", logicArgs)
		{
			this.world = world;
			this.worldRenderer = worldRenderer;
			selection = world.Selection;
			selectAcrossMap = logicArgs.TryGetValue("SelectAllUnitsAcrossMap", out var scope)
				&& FieldLoader.GetValue<bool>("SelectAllUnitsAcrossMap", scope.Value);
		}

		static bool ShouldSelectAcrossMap(bool selectAcrossMap, int screenCount, int selectionCount)
		{
			return selectAcrossMap || screenCount <= selectionCount;
		}

		protected override bool OnHotkeyActivated(KeyInput e)
		{
			if (world.IsGameOver)
				return false;

			var eligiblePlayers = SelectionUtils.GetPlayersToIncludeInSelection(world);

			// Retail RA2 selects the whole battlefield on the first press. Other mods
			// retain OpenRA's screen-first selection unless they opt into that scope.
			var newSelection = selectAcrossMap
				? new List<Actor>()
				: SelectionUtils.SelectActorsOnScreen(world, worldRenderer, null, eligiblePlayers)
					.SubsetWithHighestSelectionPriority(e.Modifiers).ToList();

			if (ShouldSelectAcrossMap(selectAcrossMap, newSelection.Count, selection.Actors.Count))
			{
				newSelection = SelectionUtils.SelectActorsInWorld(world, null, eligiblePlayers)
					.SubsetWithHighestSelectionPriority(e.Modifiers).ToList();
				TextNotificationsManager.AddFeedbackLine(SelectedUnitsAcrossMap, "units", newSelection.Count);
			}
			else
				TextNotificationsManager.AddFeedbackLine(SelectedUnitsAcrossScreen, "units", newSelection.Count);

			selection.Combine(world, newSelection, false, false);

			Game.Sound.PlayNotification(world.Map.Rules, world.LocalPlayer, "Sounds", ClickSound, null);

			return true;
		}
	}
}
