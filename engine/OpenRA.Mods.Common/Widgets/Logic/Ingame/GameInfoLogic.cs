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
using System.Globalization;
using System.Linq;
using OpenRA.Mods.Common.Scripting;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public enum IngameInfoPanel { AutoSelect, Map, Objectives, Debug, Chat, LobbbyOptions, LiveSettings }

	sealed class GameInfoLogic : ChromeLogic
	{
		[FluentReference]
		const string Objectives = "menu-game-info.objectives";

		[FluentReference]
		const string Briefing = "menu-game-info.briefing";

		[FluentReference]
		const string Options = "menu-game-info.options";

		[FluentReference]
		const string Debug = "menu-game-info.debug";

		[FluentReference]
		const string Chat = "menu-game-info.chat";

		readonly World world;
		readonly ModData modData;
		readonly Action<bool> hideMenu;
		readonly Action closeMenu;
		readonly IObjectivesPanel iop;
		IngameInfoPanel activePanel;
		readonly bool hasError;

		[ObjectCreator.UseCtor]
		public GameInfoLogic(Widget widget, ModData modData, World world, IngameInfoPanel initialPanel, Action<bool> hideMenu, Action closeMenu)
		{
			var panels = new Dictionary<IngameInfoPanel, (string Panel, string Label, Action<ButtonWidget, Widget> Setup)>()
			{
				{ IngameInfoPanel.Objectives, ("OBJECTIVES_PANEL", Objectives, SetupObjectivesPanel) },
				{ IngameInfoPanel.Map, ("MAP_PANEL", Briefing, SetupMapPanel) },
				{ IngameInfoPanel.LobbbyOptions, ("LOBBY_OPTIONS_PANEL", Options, SetupLobbyOptionsPanel) },
				{ IngameInfoPanel.Debug, ("DEBUG_PANEL", Debug, SetupDebugPanel) },
				{ IngameInfoPanel.Chat, ("CHAT_PANEL", Chat, SetupChatPanel) }
			};

			this.world = world;
			this.modData = modData;
			this.hideMenu = hideMenu;
			this.closeMenu = closeMenu;
			activePanel = initialPanel;

			var visiblePanels = new List<IngameInfoPanel>();

			// Objectives/Stats tab
			var scriptContext = world.WorldActor.TraitOrDefault<LuaScript>();
			hasError = scriptContext != null && scriptContext.FatalErrorOccurred;
			iop = world.WorldActor.TraitsImplementing<IObjectivesPanel>().FirstOrDefault();

			if (hasError || (iop != null && iop.PanelName != null))
				visiblePanels.Add(IngameInfoPanel.Objectives);

			// Briefing tab
			var missionData = world.WorldActor.Info.TraitInfoOrDefault<MissionDataInfo>();
			if (missionData != null && !string.IsNullOrEmpty(missionData.Briefing))
				visiblePanels.Add(IngameInfoPanel.Map);

			// Lobby Options tab
			visiblePanels.Add(IngameInfoPanel.LobbbyOptions);

			// Debug/Cheats tab
			// Can't use DeveloperMode.Enabled because there is a hardcoded hack to *always*
			// enable developer mode for singleplayer games, but we only want to show the button
			// if it has been explicitly enabled
			var def = world.Map.Rules.Actors[SystemActors.Player].TraitInfo<DeveloperModeInfo>().CheckboxEnabled;
			var developerEnabled = MultiplayerCheatPolicy.AllowsCheats(world.LobbyInfo) &&
				world.LobbyInfo.GlobalSettings.OptionOrDefault("cheats", def);
			if (world.LocalPlayer != null && developerEnabled)
				visiblePanels.Add(IngameInfoPanel.Debug);

			if (world.LobbyInfo.GlobalSettings.Multiplayer || world.LobbyInfo.NonBotClients.Count() > 1)
				visiblePanels.Add(IngameInfoPanel.Chat);

			var availablePanels = new HashSet<IngameInfoPanel>(visiblePanels);
			var commandMenu = modData.Manifest.Id == "ra2";
			if (commandMenu && !hasError)
			{
				availablePanels.Add(IngameInfoPanel.Objectives);
				if (world.Map.Visibility == MapVisibility.MissionSelector &&
					(world.RenderPlayer ?? world.LocalPlayer)?.PlayerActor.TraitOrDefault<MissionObjectives>()?.Objectives.Count > 0)
					availablePanels.Add(IngameInfoPanel.Map);
			}
			if (commandMenu)
				visiblePanels = new List<IngameInfoPanel>
				{
					IngameInfoPanel.Debug,
					IngameInfoPanel.Objectives, IngameInfoPanel.Map, IngameInfoPanel.Chat
				}.Where(type => type != IngameInfoPanel.Map ||
					world.Map.Visibility == MapVisibility.MissionSelector && availablePanels.Contains(type))
				.Where(type => type != IngameInfoPanel.Chat || world.LobbyInfo.GlobalSettings.Multiplayer)
				.ToList();

			// Match rules are fixed once play starts. Keep the lobby summary out of
			// the command menu, including callers that request the old initial page.
			if (commandMenu)
			{
				widget.Get("LOBBY_OPTIONS_PANEL").IsVisible = () => false;
				if (activePanel == IngameInfoPanel.AutoSelect || activePanel == IngameInfoPanel.LobbbyOptions)
					activePanel = IngameInfoPanel.LiveSettings;
			}

			var numTabs = visiblePanels.Count;
			var tabContainer = (commandMenu || !hasError) ? widget.GetOrNull($"TAB_CONTAINER_{numTabs}") : null;
			if (tabContainer != null)
				tabContainer.IsVisible = () => true;

			var chatPanel = widget.Get(panels[IngameInfoPanel.Chat].Panel);

			for (var i = 0; i < numTabs; i++)
			{
				var type = visiblePanels[i];
				var (panel, label, setup) = panels[type];
				var tabButton = tabContainer?.Get<ButtonWidget>($"BUTTON{i + 1}");

				if (tabButton != null)
				{
					var tabButtonText = FluentProvider.GetMessage(modData.Manifest.Id == "ra2" &&
						type == IngameInfoPanel.Objectives && !hasError && iop?.PanelName == "SKIRMISH_STATS"
						? "match-results-tab" : label);
					tabButton.GetText = () => tabButtonText;
					if (commandMenu)
					{
						var key = "ingame-nav-" + type.ToString().ToLowerInvariant();
						tabButton.GetText = () => FluentProvider.GetMessage(key);
						if (LobbyPosterArt.SovietConsole)
							AddTabIcon(tabButton, type);
						tabButton.IsDisabled = () => !availablePanels.Contains(type);
					}
					tabButton.OnClick = () =>
					{
						if (activePanel == IngameInfoPanel.Chat)
							LeaveChatPanel(chatPanel);

						activePanel = type;
					};
					tabButton.IsHighlighted = () => activePanel == type;
				}

				var panelContainer = widget.Get<ContainerWidget>(panel);
				panelContainer.IsVisible = () => activePanel == type;
				if (availablePanels.Contains(type))
					setup(tabButton, panelContainer);

				if (activePanel == IngameInfoPanel.AutoSelect && availablePanels.Contains(type))
					activePanel = type;
			}

			if (commandMenu && tabContainer != null)
			{
				var settings = widget.Parent?.Parent?.GetOrNull<ButtonWidget>("SETTINGS");
				if (settings != null)
				{
					var settingsTab = (ButtonWidget)settings.Clone();
					settingsTab.Id = "SETTINGS_TAB";
					var liveSettings = new ContainerWidget { Id = "LIVE_SETTINGS_PANEL" };
					liveSettings.IsVisible = () => activePanel == IngameInfoPanel.LiveSettings;
					widget.AddChild(liveSettings);
					SetupLiveSettings(liveSettings);
					settingsTab.OnClick = () =>
					{
						if (activePanel == IngameInfoPanel.Chat) LeaveChatPanel(chatPanel);
						activePanel = IngameInfoPanel.LiveSettings;
					};
					settingsTab.IsHighlighted = () => activePanel == IngameInfoPanel.LiveSettings;
					settingsTab.GetText = () => FluentProvider.GetMessage("ingame-nav-settings");
					if (LobbyPosterArt.SovietConsole)
						AddTabIcon(settingsTab, IngameInfoPanel.LiveSettings);
					tabContainer.AddChild(settingsTab);
					tabContainer.Children.Remove(settingsTab);
					tabContainer.Children.Insert(0, settingsTab);
					settings.IsVisible = () => false;
				}
			}

			var titleText = widget.Get<LabelWidget>("TITLE");

			var mapTitle = world.Map.Title;
			var firstCategory = world.Map.Categories.FirstOrDefault();
			if (firstCategory != null)
				mapTitle = firstCategory + ": " + mapTitle;

			titleText.GetText = () => mapTitle;
		}

		static void AddTabIcon(ButtonWidget button, IngameInfoPanel type)
		{
			var (collection, image) = type switch
			{
				IngameInfoPanel.LiveSettings => ("cc-ingame-tab-options", "icon"),
				IngameInfoPanel.Debug => ("cc-ingame-tab-debug", "icon"),
				IngameInfoPanel.Chat => ("cc-ingame-tab-chat", "icon"),
				IngameInfoPanel.Map => ("cc-soviet-menu-icons", "campaign"),
				_ => ("cc-ingame-tab-objectives", "icon")
			};
			button.AddChild(new ImageWidget { Id = "TAB_ICON", ImageCollection = collection, ImageName = image, StretchToFit = true });
		}

		// Preview while dragging, then persist once when the pointer is released.
		sealed class LiveSlider : SliderWidget
		{
			bool pendingSave;

			public LiveSlider()
			{
				OnChange += _ => pendingSave = true;
			}

			public void Step(TouchStepperSegment direction)
			{
				UpdateValue(IosTouchWidgetPolicy.StepValue(GetValue(), MinimumValue, MaximumValue, TouchStep, direction));
				SavePending();
			}

			protected override float ValueFromPx(int x)
			{
				if (RenderBounds.Width <= RenderBounds.Height)
					return Value;
				var value = base.ValueFromPx(x);
				return MinimumValue + MathF.Round((value - MinimumValue) / TouchStep) * TouchStep;
			}

			public override bool YieldMouseFocus(MouseInput mi)
			{
				SavePending();
				return base.YieldMouseFocus(mi);
			}

			void SavePending()
			{
				if (!pendingSave) return;
				pendingSave = false;
				Game.Settings.Save();
			}
		}

		// Only local, live-read preferences belong here. Never edit lobby rules or
		// reconstruct renderer/audio devices while a simulation is running.
		void SetupLiveSettings(Widget panel)
		{
			void Add(string id, string zh, string en, Func<float> get, Action<float> set, float min, float max, float step)
			{
				var row = new BackgroundWidget { Id = id, Background = "match-options-control" };
				var label = new LabelWidget(modData) { Id = "LABEL", Align = TextAlign.Center, Font = "SettingsBold" };
				label.GetText = () => FluentProvider.CurrentLanguage.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? zh : en;
				row.AddChild(label);
				SliderWidget slider = LobbyPosterArt.SovietConsole ? new LiveSlider() : new SliderWidget();
				slider.Id = "VALUE";
				slider.MinimumValue = min;
				slider.MaximumValue = max;
				slider.Value = Math.Clamp(get(), min, max);
				slider.GetValue = get;
				slider.TouchStep = step;
				slider.ShowMultiplier = max > 1;
				if (slider is LiveSlider live)
				{
					slider.OnChange += set;
					void StepButton(string name, string text, TouchStepperSegment direction)
					{
						row.AddChild(new ButtonWidget(modData)
						{
							Id = name, GetText = () => text, VisualHeight = 0,
							ConsumeDisabledInput = true, Shadow = false, TextColor = Color.FromArgb(255, 255, 222, 158),
							IsDisabled = () => direction == TouchStepperSegment.Decrement ? get() <= min + .0001f : get() >= max - .0001f,
							OnClick = () => live.Step(direction)
						});
					}

					StepButton("MINUS", "−", TouchStepperSegment.Decrement);
					StepButton("PLUS", "+", TouchStepperSegment.Increment);
					row.AddChild(new LabelWidget(modData)
					{
						Id = "READOUT", Align = TextAlign.Right, TextColor = Color.FromArgb(255, 243, 206, 131),
						GetText = () => slider.ShowMultiplier ? get().ToString("0.0", CultureInfo.InvariantCulture) + "×" :
							MathF.Round(get() * 100).ToString(CultureInfo.InvariantCulture) + "%"
					});
				}
				else
				{
					slider.UseTouchStepControls = true;
					slider.TouchFont = "SettingsRegular";
					slider.TouchBackground = "match-options-control";
					slider.OnChange += value => { set(value); Game.Settings.Save(); };
				}
				row.AddChild(slider);
				panel.AddChild(row);
			}

			if (!Game.Sound.DummyEngine)
			{
				Add("LIVE_SOUND", "音效音量", "Sound volume", () => Game.Sound.SoundVolume, v => Game.Sound.SoundVolume = v, 0, 1, .1f);
				Add("LIVE_MUSIC", "音乐音量", "Music volume", () => Game.Sound.MusicVolume, v => Game.Sound.MusicVolume = v, 0, 1, .1f);
			}
			if (Platform.IsTouchFirst)
			{
				Add("LIVE_PAN", "地图拖动速度", "Map pan speed", () => Game.Settings.Game.TouchPanSpeed, v => Game.Settings.Game.TouchPanSpeed = v, .5f, 3, .1f);
				Add("LIVE_JOYSTICK", "摇杆移动速度", "Joystick speed", () => Game.Settings.Game.TouchJoystickSpeed, v => Game.Settings.Game.TouchJoystickSpeed = v, .5f, 3, .1f);
				if (Platform.IsIOS && modData.Manifest.Id == "ra2")
					panel.AddChild(DisplaySettingsLogic.CreateQuickbarToggle(modData, "LIVE_QUICKBAR_ICONS_ONLY"));
			}
		}

		void SetupObjectivesPanel(ButtonWidget objectivesTabButton, Widget objectivesPanelContainer)
		{
			if (modData.Manifest.Id == "ra2" && !hasError)
			{
				var table = new ContainerWidget { Id = "COMMAND_SCORES" };
				objectivesPanelContainer.AddChild(table);
				var header = new ContainerWidget { Id = "SCORE_HEADER" };
				table.AddChild(header);
				foreach (var key in new[] { "player", "kills", "losses", "income", "score" })
					header.AddChild(new LabelWidget(modData) { Font = "SettingsBold", Align = TextAlign.Center,
						GetText = () => FluentProvider.GetMessage("ingame-table-" + key) });

				var list = new ScrollPanelWidget(modData) { Id = "SCORE_ROWS", EnableContentDragging = true };
				table.AddChild(list);
				foreach (var player in world.Players.Where(p => p.Playable && !p.NonCombatant &&
					MatchRating.CanShowPlayer(world.IsGameOver, p == world.LocalPlayer))
					.OrderByDescending(p => p.PlayerActor.TraitOrDefault<PlayerStatistics>()?.Experience ?? 0))
				{
					var stats = player.PlayerActor.TraitOrDefault<PlayerStatistics>();
					var resources = player.PlayerActor.TraitOrDefault<PlayerResources>();
					var row = new ContainerWidget { Id = "SCORE_ROW" };
					row.AddChild(new ColorBlockWidget(modData) { Id = "PLAYER_COLOR", Color = player.Color });
					row.AddChild(new LabelWidget(modData) { Font = "SettingsRegular", GetText = () => player.PlayerName });
					foreach (var amount in new[] { (stats?.UnitsKilled ?? 0) + (stats?.BuildingsKilled ?? 0),
						(stats?.UnitsDead ?? 0) + (stats?.BuildingsDead ?? 0), resources?.Earned ?? 0, stats?.Experience ?? 0 })
					{
						var value = amount.ToString("N0");
						row.AddChild(new LabelWidget(modData) { Font = "SettingsRegular", Align = TextAlign.Center, GetText = () => value });
					}
					list.AddChild(row);
				}
				return;
			}

			var panel = hasError ? "SCRIPT_ERROR_PANEL" : iop.PanelName;
			Game.LoadWidget(world, panel, objectivesPanelContainer, new WidgetArgs()
			{
				{ "hideMenu", hideMenu },
				{ "closeMenu", closeMenu },
			});
		}

		void SetupMapPanel(ButtonWidget mapTabButton, Widget mapPanelContainer)
		{
			if (modData.Manifest.Id != "ra2")
			{
				Game.LoadWidget(world, "MAP_PANEL", mapPanelContainer, new WidgetArgs());
				return;
			}

			var list = new ScrollPanelWidget(modData) { Id = "COMMAND_BRIEFING", EnableContentDragging = true };
			mapPanelContainer.AddChild(list);
			void Line(string text, bool heading = false) => list.AddChild(new LabelWidget(modData)
			{
				Id = heading ? "HEADING" : "BODY", Font = heading ? "SettingsBold" : "SettingsRegular",
				VAlign = TextVAlign.Top, GetText = () => text
			});
			var briefing = world.WorldActor.Info.TraitInfoOrDefault<MissionDataInfo>()?.Briefing;
			if (!string.IsNullOrWhiteSpace(briefing))
			{
				Line(FluentProvider.GetMessage("ingame-current-mission"), true);
				Line(briefing.Replace("\\n", "\n"));
			}
			var objectives = (world.RenderPlayer ?? world.LocalPlayer)?.PlayerActor.TraitOrDefault<MissionObjectives>();
			if (objectives != null && objectives.Objectives.Count > 0)
			{
				Line(FluentProvider.GetMessage("ingame-mission-goals"), true);
				foreach (var goal in objectives.Objectives.OrderBy(o => o.Type))
				{
					var key = goal.State == ObjectiveState.Completed ? "label-mission-accomplished" :
						goal.State == ObjectiveState.Failed ? "label-mission-failed" : "label-mission-in-progress";
					Line(FluentProvider.GetMessage(key) + " · " + FluentProvider.GetMessage(goal.Description));
				}
			}
		}

		void SetupLobbyOptionsPanel(ButtonWidget mapTabButton, Widget optionsPanelContainer)
		{
			var panel = Game.LoadWidget(world, "LOBBY_OPTIONS_PANEL", optionsPanelContainer, new WidgetArgs()
			{
				{ "getMap", (Func<MapPreview>)(() => modData.MapCache[world.Map.Uid]) },
				{ "configurationDisabled", (Func<bool>)(() => true) }
			});
			panel.Children.OfType<ScrollPanelWidget>().FirstOrDefault()?.LogicObjects
				.OfType<LobbyOptionsLogic>().FirstOrDefault()?.AttachIngameWorld(world);
		}

		void SetupDebugPanel(ButtonWidget debugTabButton, Widget debugPanelContainer)
		{
			if (debugTabButton != null)
				debugTabButton.IsDisabled = () => world.IsGameOver;

			Game.LoadWidget(world, "DEBUG_PANEL", debugPanelContainer, new WidgetArgs());

			if (activePanel == IngameInfoPanel.AutoSelect)
				activePanel = IngameInfoPanel.Debug;
		}

		void SetupChatPanel(ButtonWidget chatTabButton, Widget chatPanelContainer)
		{
			if (chatTabButton != null)
			{
				var lastOnClick = chatTabButton.OnClick;
				chatTabButton.OnClick = () =>
				{
					lastOnClick();
					chatPanelContainer.Get<TextFieldWidget>("CHAT_TEXTFIELD").TakeKeyboardFocus();
				};
			}

			var chat = Game.LoadWidget(world, "CHAT_CONTAINER", chatPanelContainer, new WidgetArgs() { { "isMenuChat", true } });
			if (modData.Manifest.Id == "ra2")
			{
				var input = chat.Get<TextFieldWidget>("CHAT_TEXTFIELD");
				chat.Get("CHAT_CHROME").AddChild(new ButtonWidget(modData)
				{
					Id = "CHAT_SEND", Font = "SettingsBold", Background = "match-options-control",
					GetText = () => FluentProvider.GetMessage("ingame-chat-send"),
					IsDisabled = () => input.IsDisabled() || string.IsNullOrWhiteSpace(input.Text),
					OnClick = () => { if (!input.IsDisabled() && !string.IsNullOrWhiteSpace(input.Text)) input.OnEnterKey(default); }
				});
			}
		}

		static void LeaveChatPanel(Widget chatPanelContainer)
		{
			chatPanelContainer.Get<TextFieldWidget>("CHAT_TEXTFIELD").YieldKeyboardFocus();
		}
	}
}
