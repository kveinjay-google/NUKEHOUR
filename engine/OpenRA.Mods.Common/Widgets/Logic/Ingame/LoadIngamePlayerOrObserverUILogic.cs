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
using System.Linq;
using OpenRA.Mods.Common.Scripting;
using OpenRA.Network;
using OpenRA.Mods.Common.Traits;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public class LoadIngamePlayerOrObserverUILogic : ChromeLogic
	{
		bool loadingObserverWidgets = false;

		public static bool ShouldSwitchToObserver(bool isMission, WinState state) =>
			!isMission && state != WinState.Undefined;

		[ObjectCreator.UseCtor]
		public LoadIngamePlayerOrObserverUILogic(Widget widget, World world)
		{
			var ingameRoot = widget.Get("INGAME_ROOT");
			var worldRoot = ingameRoot.Get("WORLD_ROOT");
			var menuRoot = ingameRoot.Get("MENU_ROOT");
			var playerRoot = worldRoot.Get("PLAYER_ROOT");

			if (world.LocalPlayer == null)
				Game.LoadWidget(world, "OBSERVER_WIDGETS", playerRoot, new WidgetArgs());
			else
			{
				var playerWidgets = Game.LoadWidget(world, "PLAYER_WIDGETS", playerRoot, new WidgetArgs());
				var sidebarTicker = playerWidgets.Get<LogicTickerWidget>("SIDEBAR_TICKER");
				var objectives = world.LocalPlayer.PlayerActor.Info.TraitInfoOrDefault<MissionObjectivesInfo>();
				var isMission = world.Map.Visibility.HasFlag(MapVisibility.MissionSelector) ||
					world.WorldActor.Info.HasTraitInfo<MissionDataInfo>();

				sidebarTicker.OnTick = () =>
				{
					// Campaign results retain the faction HUD behind retry/exit controls.
					// Only normal matches switch to the generic observer interface.
					if (ShouldSwitchToObserver(isMission, world.LocalPlayer.WinState) && !loadingObserverWidgets)
					{
						loadingObserverWidgets = true;
						Game.RunAfterDelay(objectives?.GameOverDelay ?? 0, () =>
						{
							if (!Game.IsCurrentWorld(world))
								return;

							playerRoot.RemoveChildren();
							Game.LoadWidget(world, "OBSERVER_WIDGETS", playerRoot, new WidgetArgs());
						});
					}
				};
			}

			Game.LoadWidget(world, "DEBUG_WIDGETS", worldRoot, new WidgetArgs());
			Game.LoadWidget(world, "TRANSIENTS_PANEL", worldRoot, new WidgetArgs());

			world.GameOver += () =>
			{
				Ui.CloseWindow();
				menuRoot.RemoveChildren();

				var missionData = world.WorldActor.Info.TraitInfoOrDefault<MissionDataInfo>();
				var scriptContext = world.WorldActor.TraitOrDefault<LuaScript>();
				var scriptFailed = scriptContext != null && scriptContext.FatalErrorOccurred;
				var won = world.LocalPlayer?.WinState == WinState.Won;
				var singlePlayer = !world.LobbyInfo.GlobalSettings.Dedicated && world.LobbyInfo.NonBotClients.Count() == 1;
				var nextMap = singlePlayer && !world.IsReplay && won && !scriptFailed
					? CampaignProgress.FindMapSuccessor(missionData?.MissionId, world.Map.Uid, Game.ModData.MapCache)
					: null;

				if (nextMap != null)
				{
					var orders = world.LobbyInfo.GlobalSettings.LobbyOptions
						.Select(option => Order.Command($"option {option.Key} {option.Value.Value}")).ToList();
					orders.Add(Order.Command($"state {Session.ClientState.Ready}"));
					var startVideo = Game.ModData.MapCache[nextMap].WorldActorInfo.TraitInfoOrDefault<MissionDataInfo>()?.StartVideo;
					Action start = () => Game.RunAfterDelay(0, () =>
					{
						if (!Game.IsCurrentWorld(world))
							return;

						Game.Disconnect();
						Ui.ResetAll();
						Game.CreateAndStartLocalServer(nextMap, orders);
					});
					Action playIntro = () =>
					{
						if (!string.IsNullOrEmpty(startVideo) && Game.ModData.DefaultFileSystem.Exists(startVideo))
							Media.PlayFMVFullscreen(world, startVideo, start);
						else
							start();
					};
					if (!string.IsNullOrEmpty(missionData.WinVideo))
						Media.PlayFMVFullscreen(world, missionData.WinVideo, playIntro);
					else
						playIntro();
					return;
				}

				if (world.LocalPlayer != null && missionData != null && !scriptFailed)
				{
					var video = won ? missionData.WinVideo : missionData.LossVideo;
					if (!string.IsNullOrEmpty(video))
						Media.PlayFMVFullscreen(world, video, () => { });
				}

				var optionsButton = playerRoot.GetOrNull<MenuButtonWidget>("OPTIONS_BUTTON");
				if (optionsButton != null)
					Sync.RunUnsynced(world, optionsButton.OnClick);
			};
		}
	}
}
