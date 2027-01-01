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
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using OpenRA.Graphics;
using OpenRA.Mods.Common.FileSystem;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Support;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public enum IosMainMenuShellProfile { Tablet, Standard, Ultrawide }

	public readonly struct IosMainMenuLayout
	{
		public WidgetBounds Panel { get; }
		public WidgetBounds Brand { get; }
		public WidgetBounds Situation { get; }
		public WidgetBounds[] Controls { get; }
		public IosMainMenuShellProfile Profile { get; }

		IosMainMenuLayout(
			WidgetBounds panel,
			WidgetBounds brand,
			WidgetBounds situation,
			WidgetBounds[] controls,
			IosMainMenuShellProfile profile)
		{
			Panel = panel;
			Brand = brand;
			Situation = situation;
			Controls = controls;
			Profile = profile;
		}

		public static IosMainMenuLayout Create(IosMenuLayoutPolicy policy, int controlCount = 7)
		{
			if (policy == null)
				throw new ArgumentNullException(nameof(policy));

			var count = Math.Max(0, controlCount);
			var content = policy.ContentBounds;
			var panel = policy.ViewportBounds;
			var profile = ProfileFor(panel.Width, panel.Height);

			var controls = new WidgetBounds[count];
			if (count == 0)
				return new IosMainMenuLayout(panel, default, default, controls, profile);

			var primaryCount = Math.Min(3, count);
			var auxiliaryCount = Math.Max(0, count - primaryCount);
			var routeLeft = Ratio(panel.Width, profile switch
			{
				IosMainMenuShellProfile.Ultrawide => 0.059,
				IosMainMenuShellProfile.Tablet => 0.054,
				_ => 0.059,
			});
			var routeRight = Ratio(panel.Width, profile switch
			{
				IosMainMenuShellProfile.Ultrawide => 0.414,
				IosMainMenuShellProfile.Tablet => 0.414,
				_ => 0.414,
			});
			routeLeft = Math.Max(routeLeft, content.X - panel.X);
			routeRight = Math.Min(routeRight, content.Right - panel.X);
			var routeWidth = Math.Max(policy.MinimumTarget, routeRight - routeLeft);
			var routeHeightRatio = profile switch
			{
				IosMainMenuShellProfile.Ultrawide => 0.145,
				IosMainMenuShellProfile.Tablet => 0.122,
				_ => 0.145,
			};
			var routeHeight = Math.Max(policy.MinimumTarget, Ratio(panel.Height, routeHeightRatio));
			var routeY = profile switch
			{
				IosMainMenuShellProfile.Ultrawide => new[] { 0.286, 0.446, 0.627 },
				IosMainMenuShellProfile.Tablet => new[] { 0.336, 0.474, 0.607 },
				_ => new[] { 0.286, 0.446, 0.627 },
			};
			var brand = profile switch
			{
				IosMainMenuShellProfile.Ultrawide => Bounds(panel, 0.055, 0.025, 0.360, 0.195),
				IosMainMenuShellProfile.Tablet => Bounds(panel, 0.045, 0.115, 0.370, 0.185),
				_ => Bounds(panel, 0.055, 0.025, 0.360, 0.195),
			};
			var situation = new WidgetBounds(routeRight + policy.Gap, 0,
				Math.Max(0, panel.Width - routeRight - policy.Gap), panel.Height);
			for (var i = 0; i < primaryCount; i++)
				controls[i] = new WidgetBounds(
					routeLeft,
					Ratio(panel.Height, routeY[i]),
					routeWidth,
					routeHeight);

			if (auxiliaryCount > 0)
			{
				// Phone artwork slots do not move with the notch. Clip edge buttons to
				// the safe area individually instead of redistributing all four slots.
				var fixedPhoneSlots = policy.IsPhone && auxiliaryCount == 4;
				var utilityLeft = fixedPhoneSlots ? Ratio(panel.Width, 0.025) :
					Math.Max(Ratio(panel.Width, 0.025), content.X - panel.X);
				var utilityRight = fixedPhoneSlots ? Ratio(panel.Width, 0.976) :
					Math.Min(Ratio(panel.Width, 0.976), content.Right - panel.X);
				var utilityGap = Math.Max(2, policy.Gap / 3);

				// The artwork has four physical slots, even when mobile omits desktop actions.
				var slotCount = Math.Max(4, auxiliaryCount);
				var auxiliaryWidth = Math.Max(policy.MinimumTarget,
					(utilityRight - utilityLeft - (slotCount - 1) * utilityGap) / slotCount);
				var auxiliaryHeight = Math.Max(policy.MinimumTarget, Ratio(panel.Height,
					profile == IosMainMenuShellProfile.Tablet ? 0.075 : 0.095));
				var targetY = Ratio(panel.Height,
					profile == IosMainMenuShellProfile.Tablet ? 0.844 : 0.846);
				var footerBottom = policy.IsPhone ? policy.SafeBounds.Bottom : panel.Height;
				var auxiliaryY = Math.Min(targetY, footerBottom - auxiliaryHeight);
				for (var i = 0; i < auxiliaryCount; i++)
				{
					var left = utilityLeft + i * (auxiliaryWidth + utilityGap);
					var right = left + auxiliaryWidth;
					if (fixedPhoneSlots)
					{
						left = Math.Max(left, content.X - panel.X);
						right = Math.Min(right, content.Right - panel.X);
					}

					controls[primaryCount + i] = new WidgetBounds(
						left, auxiliaryY, Math.Max(0, right - left), auxiliaryHeight);
				}
				// The desktop standard shell has a lower footer than the phone artwork.
				// Keep the four measured slots, including their unequal middle widths.
				if (!policy.Enabled && profile == IosMainMenuShellProfile.Standard && auxiliaryCount == 4)
				{
					var slotLeft = new[] { .031, .277, .507, .737 };
					var slotWidth = new[] { .230, .230, .220, .230 };
					for (var i = 0; i < 4; i++)
						controls[primaryCount + i] = new WidgetBounds(
							Ratio(panel.Width, slotLeft[i]), Ratio(panel.Height, .878),
							Ratio(panel.Width, slotWidth[i]), Ratio(panel.Height, .082));
				}
			}

			return new IosMainMenuLayout(panel, brand, situation, controls, profile);
		}

		static WidgetBounds Bounds(WidgetBounds panel, double x, double y, double width, double height) =>
			new(Ratio(panel.Width, x), Ratio(panel.Height, y),
				Ratio(panel.Width, width), Ratio(panel.Height, height));

		public static IosMainMenuShellProfile ProfileFor(int width, int height)
		{
			var aspect = height > 0 ? (double)width / height : 1;
			return aspect >= 1.95 ? IosMainMenuShellProfile.Ultrawide :
				aspect <= 1.55 ? IosMainMenuShellProfile.Tablet : IosMainMenuShellProfile.Standard;
		}

		static int Ratio(int value, double ratio) => Math.Max(0, (int)Math.Round(value * ratio));

		public static bool MatchesAppliedBounds(
			WidgetBounds expectedPanel,
			WidgetBounds actualPanel,
			IReadOnlyList<WidgetBounds> expectedControls,
			IReadOnlyList<Widget> actualControls)
		{
			if (!SameBounds(expectedPanel, actualPanel) || expectedControls == null || actualControls == null ||
				expectedControls.Count != actualControls.Count)
				return false;

			for (var i = 0; i < expectedControls.Count; i++)
				if (!SameBounds(expectedControls[i], actualControls[i].Bounds))
					return false;

			return true;
		}

		static bool SameBounds(WidgetBounds first, WidgetBounds second) =>
			first.X == second.X && first.Y == second.Y &&
			first.Width == second.Width && first.Height == second.Height;
	}

	public class MainMenuLogic : ChromeLogic
	{
		[FluentReference]
		const string LoadingNews = "label-loading-news";

		[FluentReference("message")]
		const string NewsRetrivalFailed = "label-news-retrieval-failed";

		[FluentReference("message")]
		const string NewsParsingFailed = "label-news-parsing-failed";

		[FluentReference("author", "datetime")]
		const string AuthorDateTime = "label-author-datetime";

		[FluentReference]
		const string InterfaceStyleClassic = "button-main-menu-ui-style-classic";

		[FluentReference]
		const string InterfaceStyleHighDefinition = "button-main-menu-ui-style-hd";

		protected enum MenuType { Main, Singleplayer, MapEditor, StartupPrompts, None }

		protected enum MenuPanel { None, Missions, Skirmish, Multiplayer, MapEditor, Replays, GameSaves }

		protected MenuType menuType = MenuType.Main;
		readonly Widget rootMenu;
		readonly ScrollPanelWidget newsPanel;
		readonly int maxNewsHeight;
		readonly Widget newsTemplate;
		readonly LabelWidget newsStatus;
		readonly ModData modData;
		readonly World world;
		readonly ContentInstallerFileSystemLoader contentInstaller;
		readonly Widget mainMenu;
		readonly Widget sovietFront;
		readonly Widget singleplayerMenu;
		readonly Widget[] singleplayerControls;
		readonly Widget[] mainMenuControls;
		readonly ButtonWidget languageButton;
		readonly bool hasSingleplayerMenu;
		readonly bool iosMainMenuLayoutEnabled;
		Size lastIosResolution;
		Size lastIosNativePointSize;
		Rectangle lastIosSafeBounds;
		int2 lastIosParentRenderOrigin;
		WidgetBounds lastIosPanelBounds;
		WidgetBounds[] lastIosControlBounds;
		bool iosLayoutInitialized;

		// Update news once per game launch
		static bool fetchedNews;

		protected static MenuPanel lastGameState = MenuPanel.None;
		static Session skirmishRoomToRestore;
		static string pendingRankedResultMatchId;
		static string pendingRankedResultOpponent;
		bool UsesSovietFront => sovietFront != null && Game.Settings.Game.MenuTheme == MenuThemeMode.SovietMetal;
		MenuType SingleplayerOrMain => hasSingleplayerMenu || UsesSovietFront ? MenuType.Singleplayer : MenuType.Main;

		bool newsOpen;

		static bool ShouldPlayMenuTransition(MenuType previous, MenuType next) =>
			previous != MenuType.StartupPrompts && previous != MenuType.None &&
			next != MenuType.None && previous != next;

		void SwitchMenu(MenuType type)
		{
			if (ShouldPlayMenuTransition(menuType, type))
				Ui.PlayMenuSound(type == MenuType.Main ? "MenuClose" : "MenuOpen", completePair: true);
			menuType = type;

			DiscordService.UpdateStatus(DiscordState.InMenu);

			// Update button mouseover
			Game.RunAfterTick(Ui.ResetTooltips);
		}

		[ObjectCreator.UseCtor]
		public MainMenuLogic(Widget widget, World world, ModData modData)
		{
			this.modData = modData;

			rootMenu = widget;
			sovietFront = widget.GetOrNull("SOVIET_FRONT");
			ConfigureSchemeCBackgrounds(widget);
			var versionLabel = widget.GetOrNull("VERSION_LABEL");
			if (versionLabel != null && Platform.IsIOS)
				versionLabel.Visible = false;
			else if (versionLabel != null && sovietFront != null)
				versionLabel.IsVisible = () => versionLabel.Visible && !UsesSovietFront;

			// Menu buttons
			mainMenu = widget.Get("MAIN_MENU");
			mainMenu.IsVisible = () => menuType == MenuType.Main && !UsesSovietFront;

			var singleplayerButton = mainMenu.Get<ButtonWidget>("SINGLEPLAYER_BUTTON");
			singleplayerButton.OnClick = () =>
			{
				if (hasSingleplayerMenu)
					SwitchMenu(MenuType.Singleplayer);
				else
					StartSkirmishGame();
			};

			var multiplayerButton = mainMenu.Get<ButtonWidget>("MULTIPLAYER_BUTTON");
			multiplayerButton.OnClick = OpenMultiplayerPanel;

			var hasMissions = modData.MapCache
				.Any(p => p.Status == MapStatus.Available && p.Visibility.HasFlag(MapVisibility.MissionSelector));
			var homeSettingsButton = mainMenu.GetOrNull<ButtonWidget>("HOME_SETTINGS_BUTTON");
			var campaignButton = homeSettingsButton ?? mainMenu.Get<ButtonWidget>("CAMPAIGN_BUTTON");
			campaignButton.OnClick = () => OpenMissionBrowserPanel(
				modData.MapCache.PickLastModifiedMap(MapVisibility.MissionSelector), MenuType.Main);
			campaignButton.Disabled = homeSettingsButton == null && !hasMissions && !ReleaseEditionPolicy.RestrictedModes;
			if (homeSettingsButton != null)
				homeSettingsButton.OnClick = OpenSettingsPanel;

			contentInstaller = modData.FileSystemLoader as ContentInstallerFileSystemLoader;
			this.world = world;

			var resourceButton = mainMenu.GetOrNull<ButtonWidget>("RESOURCE_BUTTON");
			var settingsButton = resourceButton ?? mainMenu.Get<ButtonWidget>("SETTINGS_BUTTON");
			settingsButton.OnClick = resourceButton != null ? OpenResourceManagement : OpenSettingsPanel;
			if (resourceButton != null)
				resourceButton.Disabled = !Platform.IsIOS && contentInstaller == null;

			var thanksButton = mainMenu.Get<ButtonWidget>("THANKS_BUTTON");
			thanksButton.OnClick = OpenSpecialThanksPanel;

			var aboutButton = mainMenu.GetOrNull<ButtonWidget>("ABOUT_BUTTON");
			var showAboutButton = aboutButton != null && (Platform.CurrentPlatform == PlatformType.OSX || Platform.IsIOS);
			if (aboutButton != null)
			{
				aboutButton.Visible = showAboutButton;
				if (showAboutButton)
					aboutButton.OnClick = OpenAboutPanel;
			}

			var replayButton = mainMenu.GetOrNull<ButtonWidget>("REPLAYS_BUTTON");
			var quitButton = replayButton ?? mainMenu.Get<ButtonWidget>("QUIT_BUTTON");
			quitButton.Visible = true;
			var desktopQuit = Platform.CurrentPlatform == PlatformType.OSX && !Platform.IsIOS;
			if (desktopQuit)
				quitButton.GetText = () => FluentProvider.GetMessage("button-quit");
			if (replayButton != null && !desktopQuit)
				quitButton.OnClick = OpenGameRecommendationsPanel;
			else
				quitButton.OnClick = () => ConfirmationDialogs.ButtonPrompt(modData,
					title: "dialog-quit-title",
					text: "dialog-quit-prompt",
					onConfirm: Game.Exit,
					confirmText: "button-quit",
					onCancel: () => { });

			languageButton = mainMenu.GetOrNull<ButtonWidget>("LANGUAGE_BUTTON");
			if (languageButton != null)
			{
				languageButton.GetText = () => Platform.IsIOS ?
					GetIosLanguageDisplayName(Game.Settings.Game.Language, FluentProvider.CurrentLanguage) :
					LanguageSelectionPolicy.GetDisplayName(
						Game.Settings.Game.Language, FluentProvider.CurrentLanguage);
				languageButton.OnClick = () =>
				{
					var currentMod = modData.Manifest.Id;
					ApplyLanguageSelection(
						Game.Settings.Game,
						Game.Settings.SystemLanguageTag,
						FluentProvider.CurrentLanguage,
						NextLanguagePreference(Game.Settings.Game.Language),
						Game.Settings.Save,
						() => Game.RunAfterTick(() => Game.InitializeMod(currentMod, new Arguments())));
				};
			}

			var interfaceStyleButton = mainMenu.GetOrNull<ButtonWidget>("UI_STYLE_BUTTON");
			if (interfaceStyleButton != null)
			{
				interfaceStyleButton.GetText = () => FluentProvider.GetMessage(
					InterfaceStyleLabelKey(Game.Settings.Game.EffectiveInterfaceStyle));
				interfaceStyleButton.OnClick = () =>
					ToggleInterfaceStyle(Game.Settings.Game, Game.Settings.Save);
			}

			var tacticalBrand = widget.GetOrNull("TACTICAL_HOME_BRAND");
			if (tacticalBrand != null)
				tacticalBrand.IsVisible = () => Game.Settings.Game.MenuTheme == MenuThemeMode.TacticalRounded;

			ConfigureRasterWordmark(singleplayerButton, "singleplayer");
			ConfigureRasterWordmark(multiplayerButton, "multiplayer");
			ConfigureRasterWordmark(campaignButton, homeSettingsButton != null ? "settings" : "campaign");
			ConfigureRasterWordmark(settingsButton, resourceButton != null ? "content" : "settings");
			ConfigureRasterWordmark(thanksButton, "thanks");
			ConfigureRasterWordmark(languageButton, "language");
			ConfigureRasterWordmark(interfaceStyleButton, "interface",
				() => Game.Settings.Game.EffectiveInterfaceStyle != InterfaceStyleMode.Classic);
			ConfigureRasterWordmark(aboutButton, "about");
			ConfigureRasterWordmark(replayButton, desktopQuit ? "quit" : "recommendations");
			if (replayButton == null)
				ConfigureRasterWordmark(quitButton, "quit");

			var controls = new List<Widget>
			{
				singleplayerButton, multiplayerButton, campaignButton
			};
			controls.Add(settingsButton);
			controls.Add(thanksButton);
			if (languageButton != null)
				controls.Add(languageButton);

			if (interfaceStyleButton != null)
				controls.Add(interfaceStyleButton);

			if (aboutButton != null)
			{
				if (showAboutButton)
					controls.Add(aboutButton);
				else if (quitButton.Visible)
					quitButton.Bounds.Y = aboutButton.Bounds.Y;
			}

			if (quitButton.Visible)
				controls.Add(quitButton);
			mainMenuControls = controls.ToArray();
			iosMainMenuLayoutEnabled = mainMenuControls.Length >= 4;
			ApplyIosMainMenuLayout();

			// Singleplayer menu
			var hasMaps = modData.MapCache.Any(p => p.Visibility.HasFlag(MapVisibility.Lobby));
			if (sovietFront != null)
				ConfigureSovietFront(hasMaps, hasMissions, resourceButton);
			singleplayerMenu = widget.GetOrNull("SINGLEPLAYER_MENU");
			hasSingleplayerMenu = singleplayerMenu != null;
			singleplayerButton.Disabled = !hasSingleplayerMenu && !hasMaps;
			if (singleplayerMenu != null)
			{
				singleplayerMenu.IsVisible = () => menuType == MenuType.Singleplayer && !UsesSovietFront;
				ConfigureRasterWordmarkImage(
					singleplayerMenu.GetOrNull<ImageWidget>("SINGLEPLAYER_MENU_TITLE"), "singleplayer");

				var missionsButton = singleplayerMenu.Get<ButtonWidget>("MISSIONS_BUTTON");
				ConfigureRasterWordmark(missionsButton, "campaign");
				missionsButton.OnClick = () => OpenMissionBrowserPanel(
					modData.MapCache.PickLastModifiedMap(MapVisibility.MissionSelector));
				missionsButton.Disabled = !hasMissions && !ReleaseEditionPolicy.RestrictedModes;

				var skirmishButton = singleplayerMenu.Get<ButtonWidget>("SKIRMISH_BUTTON");
				ConfigureRasterWordmark(skirmishButton, "skirmish");
				skirmishButton.OnClick = StartSkirmishGame;
				skirmishButton.Disabled = !hasMaps;

				var loadButton = singleplayerMenu.Get<ButtonWidget>("LOAD_BUTTON");
				ConfigureRasterWordmark(loadButton, "load");
				loadButton.Disabled = false;
				loadButton.OnClick = OpenGameSaveBrowserPanel;

				var encyclopediaButton = singleplayerMenu.GetOrNull<ButtonWidget>("ENCYCLOPEDIA_BUTTON");
				if (encyclopediaButton != null)
					encyclopediaButton.OnClick = OpenEncyclopediaPanel;

				var singleplayerBackButton = singleplayerMenu.Get<ButtonWidget>("BACK_BUTTON");
				ConfigureRasterWordmark(singleplayerBackButton, "back");
				singleplayerBackButton.OnClick = () => SwitchMenu(MenuType.Main);
				var secondaryThanks = singleplayerMenu.GetOrNull<ButtonWidget>("THANKS_BUTTON");
				var secondaryAbout = singleplayerMenu.GetOrNull<ButtonWidget>("ABOUT_BUTTON");
				var secondaryReplay = singleplayerMenu.GetOrNull<ButtonWidget>("REPLAYS_BUTTON");
				var secondaryQuit = secondaryReplay ?? singleplayerMenu.GetOrNull<ButtonWidget>("QUIT_BUTTON");
				if (secondaryThanks != null) secondaryThanks.OnClick = OpenSpecialThanksPanel;
				if (secondaryAbout != null) secondaryAbout.OnClick = OpenAboutPanel;
				if (desktopQuit && secondaryQuit != null)
					secondaryQuit.GetText = () => FluentProvider.GetMessage("button-quit");
				if (secondaryReplay != null && !desktopQuit) secondaryQuit.OnClick = OpenGameRecommendationsPanel;
				else if (secondaryQuit != null) secondaryQuit.OnClick = Game.Exit;
				ConfigureRasterWordmark(secondaryThanks, "thanks");
				ConfigureRasterWordmark(secondaryAbout, "about");
				ConfigureRasterWordmark(secondaryReplay, desktopQuit ? "quit" : "recommendations");
				if (secondaryReplay == null)
					ConfigureRasterWordmark(secondaryQuit, "quit");
				singleplayerControls = new Widget[] { skirmishButton, missionsButton, loadButton,
					singleplayerBackButton, secondaryThanks, secondaryAbout, secondaryQuit };
			}

			ApplyIosMainMenuLayout();

			// Map editor menu
			var mapEditorMenu = widget.Get("MAP_EDITOR_MENU");
			mapEditorMenu.IsVisible = () => menuType == MenuType.MapEditor;

			// Loading into the map editor
			Game.BeforeGameStart += RemoveShellmapUI;

			var onSelect = new Action<string>(uid =>
			{
				if (modData.MapCache[uid].Status != MapStatus.Available)
					SwitchMenu(MenuType.Main);
				else
					LoadMapIntoEditor(modData.MapCache[uid].Uid);
			});

			var newMapButton = widget.Get<ButtonWidget>("NEW_MAP_BUTTON");
			newMapButton.OnClick = () =>
			{
				SwitchMenu(MenuType.None);
				Game.OpenWindow("NEW_MAP_BG", new WidgetArgs()
				{
					{ "onSelect", onSelect },
					{ "onExit", () => SwitchMenu(MenuType.MapEditor) }
				});
			};

			var loadMapButton = widget.Get<ButtonWidget>("LOAD_MAP_BUTTON");
			loadMapButton.OnClick = () =>
			{
				SwitchMenu(MenuType.None);
				Game.OpenWindow("MAPCHOOSER_PANEL", new WidgetArgs()
				{
					{ "initialMap", null },
					{ "remoteMapPool", null },
					{ "initialTab", MapClassification.User },
					{ "onExit", () => SwitchMenu(MenuType.MapEditor) },
					{ "onSelect", onSelect },
					{ "filter", MapVisibility.Lobby | MapVisibility.Shellmap | MapVisibility.MissionSelector },
				});
			};

			loadMapButton.Disabled = !hasMaps;

			mapEditorMenu.Get<ButtonWidget>("BACK_BUTTON").OnClick = () => SwitchMenu(MenuType.Main);

			var newsBG = widget.GetOrNull("NEWS_BG");
			if (newsBG != null)
			{
				newsBG.IsVisible = () => Game.Settings.Game.FetchNews && menuType != MenuType.None && menuType != MenuType.StartupPrompts;

				newsPanel = Ui.LoadWidget<ScrollPanelWidget>("NEWS_PANEL", null, new WidgetArgs());
				newsTemplate = newsPanel.Get("NEWS_ITEM_TEMPLATE");
				newsPanel.RemoveChild(newsTemplate);
				maxNewsHeight = newsPanel.Bounds.Height;

				newsStatus = newsPanel.Get<LabelWidget>("NEWS_STATUS");
				SetNewsStatus(FluentProvider.GetMessage(LoadingNews));
			}

			Game.OnRemoteDirectConnect += OnRemoteDirectConnect;

			// Check for updates in the background
			var webServices = modData.Manifest.Get<WebServices>();
			if (Game.Settings.Debug.CheckVersion)
				webServices.CheckModVersion();

			var updateLabel = rootMenu.GetOrNull("UPDATE_NOTICE");
			if (updateLabel != null)
				updateLabel.IsVisible = () => !newsOpen && menuType != MenuType.None &&
					menuType != MenuType.StartupPrompts &&
					webServices.ModVersionStatus == ModVersionStatus.Outdated;

			menuType = MenuType.StartupPrompts;

			void OnIntroductionComplete()
			{
				LoadAndDisplayNews(webServices, newsBG);
				SwitchMenu(MenuType.Main);
				LaunchIntoRequestedPanel();
			}

			if (IntroductionPromptLogic.ShouldShowPrompt())
			{
				Game.OpenWindow("MAINMENU_INTRODUCTION_PROMPT", new WidgetArgs
				{
					{ "onComplete", OnIntroductionComplete }
				});
			}
			else
				OnIntroductionComplete();

			Game.OnShellmapLoaded += OpenMenuBasedOnLastGame;

			DiscordService.UpdateStatus(DiscordState.InMenu);
		}

		void ConfigureSovietFront(bool hasMaps, bool hasMissions, ButtonWidget resourceButton)
		{
			sovietFront.IsVisible = () => UsesSovietFront && (menuType == MenuType.Main || menuType == MenuType.Singleplayer);
			foreach (var id in new[] { "FRONT_SINGLEPLAYER", "FRONT_MULTIPLAYER", "FRONT_REPLAYS", "FRONT_SETTINGS" })
				sovietFront.Get(id).IsVisible = () => menuType == MenuType.Main;
			foreach (var id in new[] { "FRONT_SKIRMISH", "FRONT_CAMPAIGN", "FRONT_LOAD", "FRONT_BACK" })
				sovietFront.Get(id).IsVisible = () => menuType == MenuType.Singleplayer;

			sovietFront.Get<ButtonWidget>("FRONT_SINGLEPLAYER").OnClick = () => SwitchMenu(MenuType.Singleplayer);
			sovietFront.Get<ButtonWidget>("FRONT_BACK").OnClick = () => SwitchMenu(MenuType.Main);
			var campaign = sovietFront.Get<ButtonWidget>("FRONT_CAMPAIGN");
			campaign.Disabled = !hasMissions && !ReleaseEditionPolicy.RestrictedModes;
			campaign.OnClick = () => OpenMissionBrowserPanel(
				modData.MapCache.PickLastModifiedMap(MapVisibility.MissionSelector));
			var skirmish = sovietFront.Get<ButtonWidget>("FRONT_SKIRMISH");
			skirmish.Disabled = !hasMaps;
			skirmish.OnClick = StartSkirmishGame;
			sovietFront.Get<ButtonWidget>("FRONT_MULTIPLAYER").OnClick = OpenMultiplayerPanel;
			sovietFront.Get<ButtonWidget>("FRONT_LOAD").OnClick = OpenGameSaveBrowserPanel;
			sovietFront.Get<ButtonWidget>("FRONT_REPLAYS").OnClick = OpenReplayBrowserPanel;
			sovietFront.Get<ButtonWidget>("FRONT_SETTINGS").OnClick = OpenSettingsPanel;

			var resources = sovietFront.Get<ButtonWidget>("FRONT_CONTENT");
			resources.Disabled = resourceButton == null || resourceButton.IsDisabled();
			resources.OnClick = OpenResourceManagement;
			sovietFront.Get<ButtonWidget>("FRONT_THANKS").OnClick = OpenSpecialThanksPanel;
			sovietFront.Get<ButtonWidget>("FRONT_ABOUT").OnClick = OpenAboutPanel;
			sovietFront.Get<ButtonWidget>("FRONT_RECOMMENDATIONS").OnClick = OpenGameRecommendationsPanel;

			var exit = sovietFront.Get<ButtonWidget>("FRONT_EXIT");
			exit.IsVisible = () => exit.Visible && menuType == MenuType.Main;
			exit.Visible = !Platform.IsTouchFirst;
			exit.OnClick = () => ConfirmationDialogs.ButtonPrompt(modData,
				title: "dialog-quit-title",
				text: "dialog-quit-prompt",
				onConfirm: Game.Exit,
				confirmText: "button-quit",
				onCancel: () => { });

			sovietFront.Get<ButtonWidget>("FRONT_AUDIO").OnClick = () =>
			{
				Game.Settings.Sound.Mute ^= true;
				if (Game.Settings.Sound.Mute)
					Game.Sound.MuteAudio();
				else
					Game.Sound.UnmuteAudio();
				Game.Settings.Save();
			};

			sovietFront.Get<ButtonWidget>("FRONT_LANGUAGE").OnClick = () =>
			{
				var currentMod = modData.Manifest.Id;
				var target = FluentProvider.CurrentLanguage.StartsWith("zh", StringComparison.OrdinalIgnoreCase)
					? LanguageSelectionPolicy.English : LanguageSelectionPolicy.SimplifiedChinese;
				ApplyLanguageSelection(Game.Settings.Game, Game.Settings.SystemLanguageTag, FluentProvider.CurrentLanguage,
					target, Game.Settings.Save, () => Game.RunAfterTick(() => Game.InitializeMod(currentMod, new Arguments())));
			};
		}

		public static bool ApplyLanguageSelection(
			GameSettings settings,
			string systemLanguageTag,
			string appliedLanguage,
			string selectedPreference,
			Action save,
			Action scheduleReload)
		{
			if (settings == null)
				throw new ArgumentNullException(nameof(settings));
			if (save == null)
				throw new ArgumentNullException(nameof(save));
			if (scheduleReload == null)
				throw new ArgumentNullException(nameof(scheduleReload));

			settings.Language = LanguageSelectionPolicy.NormalizePreference(selectedPreference);
			save();
			var requiresReload = LanguageSelectionPolicy.RequiresReload(
				appliedLanguage, settings.Language, systemLanguageTag);
			if (requiresReload)
				scheduleReload();

			return requiresReload;
		}

		public static void ToggleInterfaceStyle(GameSettings settings, Action save)
		{
			if (settings == null)
				throw new ArgumentNullException(nameof(settings));
			if (save == null)
				throw new ArgumentNullException(nameof(save));

			settings.InterfaceStyle = settings.EffectiveInterfaceStyle switch
			{
				InterfaceStyleMode.Classic => InterfaceStyleMode.ClassicHD,
				_ => InterfaceStyleMode.Classic,
			};
			settings.UseHighDefinitionUI = settings.InterfaceStyle != InterfaceStyleMode.Classic;
			save();
		}

		public static InterfaceStyleMode[] VisibleInterfaceStyles() =>
			new[] { InterfaceStyleMode.Classic, InterfaceStyleMode.ClassicHD };

		public static string InterfaceStyleLabelKey(InterfaceStyleMode style) => style switch
		{
			InterfaceStyleMode.Classic => "label-ui-style-classic",
			InterfaceStyleMode.ClassicHD => "label-ui-style-classic-hd",
			_ => "label-ui-style-modern-hd",
		};

		public static string GetIosLanguageDisplayName(string preference, string uiLanguage)
		{
			if (LanguageSelectionPolicy.NormalizePreference(preference) ==
				LanguageSelectionPolicy.SystemPreference)
				return LanguageSelectionPolicy.GetDisplayName(
					LanguageSelectionPolicy.Resolve(preference, uiLanguage), uiLanguage);

			return LanguageSelectionPolicy.GetDisplayName(preference, uiLanguage);
		}

		public static string NextLanguagePreference(string preference)
		{
			var preferences = LanguageSelectionPolicy.SupportedPreferences;
			var normalized = LanguageSelectionPolicy.NormalizePreference(preference);
			var index = 0;
			for (var i = 0; i < preferences.Count; i++)
				if (preferences[i] == normalized)
				{
					index = i;
					break;
				}

			return preferences[(index + 1) % preferences.Count];
		}

		static string RasterWordmarkCollection()
		{
			return FluentProvider.CurrentLanguage.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ?
				"cc-soviet-wordmarks-zh" : "cc-soviet-wordmarks-en";
		}

		static string RasterWordmarkCollectionFor(string phrase)
		{
			if (phrase == "battle-records" && FluentProvider.CurrentLanguage.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
				return "battle-records-wordmark-zh";

			if (phrase == "recommendations")
				return FluentProvider.CurrentLanguage.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ?
					"recommendations-wordmark-zh" : "recommendations-wordmark-en";

			if (phrase == "thanks")
				return FluentProvider.CurrentLanguage.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ?
					"cc-soviet-compact-wordmarks-thanks-zh" : "cc-soviet-compact-wordmarks-thanks-en";

			return RasterWordmarkCollection();
		}

		static void ConfigureRasterWordmarkImage(ImageWidget image, string phrase)
		{
			if (image == null)
				return;

			var imageName = phrase + "-normal";
			image.GetImageCollection = RasterWordmarkCollection;
			image.GetImageName = () => imageName;
			image.IsVisible = () => ChromeProvider.TryGetImage(RasterWordmarkCollection(), imageName) != null;
		}

		static void ConfigureRasterWordmark(
			ButtonWidget button, string phrase, Func<bool> useRaster = null)
		{
			if (button == null)
				return;

			var image = button.GetOrNull<ImageWidget>("WORDMARK");
			if (image == null)
				return;

			var iconName = phrase == "skirmish" ? "singleplayer" : phrase == "load" ? "content" : phrase;
			var iconCollection = phrase == "recommendations" ? "recommendations-launcher-icon" :
				phrase == "thanks" ? "cc-soviet-thanks-icon" :
				phrase == "about" || phrase == "quit" ? "cc-soviet-system-icons" : "cc-soviet-compact-icons";
			if (ChromeProvider.TryGetImage(iconCollection, iconName) != null)
				button.AddChild(new ImageWidget
				{
					Id = "TACTICAL_ICON", ImageCollection = iconCollection, ImageName = iconName,
					StretchToFit = true, ClickThrough = true,
					IsVisible = () => Game.Settings.Game.MenuTheme == MenuThemeMode.TacticalRounded
				});

			useRaster ??= () => true;
			var fallbackText = button.GetText;
			var originalFont = button.Font;
			var tacticalFont = phrase == "content" || phrase == "thanks" || phrase == "about" ||
				phrase == "recommendations" || phrase == "quit" ? "Bold" : "BigBold";
			button.Font = Game.Settings.Game.MenuTheme == MenuThemeMode.TacticalRounded ? tacticalFont : originalFont;
			bool HasRaster()
			{
				return Game.Settings.Game.MenuTheme != MenuThemeMode.TacticalRounded && useRaster() && ChromeProvider.TryGetImage(
					RasterWordmarkCollectionFor(phrase), phrase + "-normal") != null;
			}

			string State()
			{
				if (button.IsDisabled())
					return "disabled";

				var hovered = Ui.MouseOverWidget == button || button.Children.Contains(Ui.MouseOverWidget);
				return button.IsVisuallyPressed || hovered || button.IsHighlighted() ? "selected" : "normal";
			}

			image.GetImageCollection = () => RasterWordmarkCollectionFor(phrase);
			image.GetImageName = () => phrase + "-" + State();
			image.IsVisible = HasRaster;
			button.GetText = () =>
			{
				button.Font = Game.Settings.Game.MenuTheme == MenuThemeMode.TacticalRounded ? tacticalFont : originalFont;
				return HasRaster() ? string.Empty : fallbackText();
			};
			button.GetTooltipText = fallbackText;
		}

		void ApplyIosMainMenuLayout()
		{
			// The shell selects its artwork by aspect ratio on desktop too.
			// Keep hit regions and labels on that same coordinate system.
			if (!iosMainMenuLayoutEnabled || (!Platform.IsIOS && Game.ModData.Manifest.Id != "ra2"))
				return;

			var resolution = Game.Renderer.Resolution;
			var snapshot = IosScreenMetrics.SnapshotFor(resolution);
			var policy = IosMenuLayoutPolicy.Create(Platform.IsIOS, snapshot);
			var layout = IosMainMenuLayout.Create(policy, mainMenuControls.Length);
			var parentRenderOrigin = mainMenu.Parent.RenderOrigin;
			var relativePanel = IosTouchWidgetPolicy.RelativeToRoot(
				layout.Panel.ToRectangle(), parentRenderOrigin);
			mainMenu.Bounds = new WidgetBounds(
				relativePanel.X, relativePanel.Y, relativePanel.Width, relativePanel.Height);
			var brand = mainMenu.GetOrNull("BRAND");
			if (brand != null)
			{
				brand.Bounds = layout.Brand;
				LayoutBrand(brand, policy.Gap);
			}

			var situation = mainMenu.GetOrNull("SITUATION_PANEL");
			if (situation != null)
			{
				situation.Bounds = layout.Situation;
				var display = situation.GetOrNull("SITUATION_DISPLAY");
				if (display != null)
					display.Bounds = new WidgetBounds(
						policy.Gap, policy.Gap,
						Math.Max(0, layout.Situation.Width - 2 * policy.Gap),
						Math.Max(0, layout.Situation.Height - 2 * policy.Gap));
			}

			for (var i = 0; i < mainMenuControls.Length; i++)
			{
				mainMenuControls[i].Bounds = layout.Controls[i];
				LayoutControlDecorations(mainMenuControls[i], i < 3, policy.Gap);
			}

			if (Platform.IsIOS)
				IosTouchMenuLogic.ApplyIosFonts(mainMenu);

			if (singleplayerMenu != null && singleplayerControls != null)
			{
				singleplayerMenu.Bounds = mainMenu.Bounds;
				var secondaryLayout = IosMainMenuLayout.Create(policy, singleplayerControls.Length);
				for (var i = 0; i < singleplayerControls.Length; i++)
				{
					if (singleplayerControls[i] == null) continue;
					singleplayerControls[i].Bounds = secondaryLayout.Controls[i];
					LayoutControlDecorations(singleplayerControls[i], i < 3, policy.Gap);
				}
				if (Platform.IsIOS) IosTouchMenuLogic.ApplyIosFonts(singleplayerMenu);
			}

			lastIosResolution = resolution;
			lastIosNativePointSize = snapshot.NativePointSize;
			lastIosSafeBounds = snapshot.SafeBounds;
			lastIosParentRenderOrigin = parentRenderOrigin;
			lastIosPanelBounds = mainMenu.Bounds;
			lastIosControlBounds = new WidgetBounds[mainMenuControls.Length];
			for (var i = 0; i < mainMenuControls.Length; i++)
				lastIosControlBounds[i] = mainMenuControls[i].Bounds;

			iosLayoutInitialized = true;
		}

		static void LayoutBrand(Widget brand, int gap)
		{
			var lockup = brand.GetOrNull("BRAND_LOCKUP");
			if (lockup != null)
			{
				lockup.Bounds = new WidgetBounds(0, 0, brand.Bounds.Width, brand.Bounds.Height);
				return;
			}

			var icon = brand.GetOrNull("BRAND_MARK");
			var title = brand.GetOrNull("BRAND_TITLE");
			var subtitle = brand.GetOrNull("BRAND_SUBTITLE");
			var iconSize = Math.Max(1, Math.Min(brand.Bounds.Height, brand.Bounds.Width / 3));
			if (icon != null)
				icon.Bounds = new WidgetBounds(0, 0, iconSize, iconSize);

			var textX = iconSize + gap;
			var textWidth = Math.Max(0, brand.Bounds.Width - textX);
			if (title != null)
				title.Bounds = new WidgetBounds(textX, 0, textWidth, Math.Max(1, brand.Bounds.Height * 2 / 3));
			if (subtitle != null)
				subtitle.Bounds = new WidgetBounds(textX, brand.Bounds.Height * 2 / 3,
					textWidth, Math.Max(1, brand.Bounds.Height / 3));
		}

		static void LayoutControlDecorations(Widget control, bool route, int gap)
		{
			var decorationGap = Math.Max(2, gap / 2);
			var icon = control.GetOrNull("TACTICAL_ICON") ?? control.GetOrNull("ICON");
			if (icon != null)
			{
				var iconSize = Math.Max(1, (int)Math.Round(control.Bounds.Height * (route ? 0.58 : 0.52)));
				icon.Bounds = new WidgetBounds(
					Math.Max(decorationGap, control.Bounds.Width / 22),
					Math.Max(0, (control.Bounds.Height - iconSize) / 2), iconSize, iconSize);
				if (Game.Settings.Game.MenuTheme == MenuThemeMode.TacticalRounded && control is ButtonWidget button)
				{
					button.Align = TextAlign.Left;
					button.LeftMargin = icon.Bounds.Right + Math.Max(decorationGap, control.Bounds.Height / 10);
				}
			}

			var chevron = control.GetOrNull("CHEVRON");
			if (chevron != null)
				chevron.Bounds = new WidgetBounds(
					Math.Max(0, control.Bounds.Width - Math.Max(gap * 2, control.Bounds.Width / 8)),
					0, Math.Max(gap * 2, control.Bounds.Width / 8), control.Bounds.Height);

			var wordmark = control.GetOrNull("WORDMARK");
			if (wordmark != null)
			{
				var left = icon != null ? icon.Bounds.Right + decorationGap : decorationGap;
				var right = chevron != null ? chevron.Bounds.Left - decorationGap :
					control.Bounds.Width - decorationGap;
				wordmark.Bounds = new WidgetBounds(
					left, Math.Max(0, control.Bounds.Height / 10), Math.Max(1, right - left),
					Math.Max(1, control.Bounds.Height * 4 / 5));
			}
		}

		void ConfigureSchemeCBackgrounds(Widget widget)
		{
			var backgrounds = new[]
			{
				("MENU_BG_STANDARD", false, IosMainMenuShellProfile.Standard),
				("MENU_BG_TABLET", false, IosMainMenuShellProfile.Tablet),
				("MENU_BG_ULTRAWIDE", false, IosMainMenuShellProfile.Ultrawide),
				("SINGLEPLAYER_BG_STANDARD", true, IosMainMenuShellProfile.Standard),
				("SINGLEPLAYER_BG_TABLET", true, IosMainMenuShellProfile.Tablet),
				("SINGLEPLAYER_BG_ULTRAWIDE", true, IosMainMenuShellProfile.Ultrawide),
			};

			foreach (var (id, singleplayer, profile) in backgrounds)
			{
				var background = widget.GetOrNull(id);
				if (background == null)
					continue;

				background.IsVisible = () =>
				{
					// The new home owns its full-bleed backdrop. Hiding the old shell
					// also makes MenuVideoBackground release its decoder and texture.
					if (UsesSovietFront)
						return false;

					var resolution = Game.Renderer.Resolution;
					var settingsLayout = Platform.IsIOS ?
						IosSettingsLayout.ForSnapshot(true, IosScreenMetrics.SnapshotFor(resolution)) :
						IosSettingsLayout.ForPreview(Environment.GetEnvironmentVariable("NUKEHOUR_SETTINGS_PREVIEW"), resolution);
					if (settingsLayout.Enabled && !settingsLayout.IsPhone && Ui.CurrentWindow()?.Id == "SETTINGS_PANEL")
						return false;
					var activeProfile = IosMainMenuLayout.ProfileFor(resolution.Width, resolution.Height);
					var separateSingleplayerBackground = widget.GetOrNull("SINGLEPLAYER_BG_STANDARD") != null;
					return (!separateSingleplayerBackground || (menuType == MenuType.Singleplayer) == singleplayer) && activeProfile == profile;
				};
			}
		}

		public override void Tick()
		{
			if (!iosMainMenuLayoutEnabled || (!Platform.IsIOS && Game.ModData.Manifest.Id != "ra2"))
				return;

			var resolution = Game.Renderer.Resolution;
			var snapshot = IosScreenMetrics.SnapshotFor(resolution);
			if (!iosLayoutInitialized || resolution != lastIosResolution ||
				snapshot.NativePointSize != lastIosNativePointSize || snapshot.SafeBounds != lastIosSafeBounds ||
				mainMenu.Parent.RenderOrigin != lastIosParentRenderOrigin ||
				!IosMainMenuLayout.MatchesAppliedBounds(
					lastIosPanelBounds, mainMenu.Bounds,
					lastIosControlBounds, mainMenuControls))
				ApplyIosMainMenuLayout();
		}

		void LoadAndDisplayNews(WebServices webServices, Widget newsBG)
		{
			if (newsBG != null && Game.Settings.Game.FetchNews)
			{
				var cacheFile = Path.Combine(Platform.SupportDir, webServices.GameNewsFileName);
				var currentNews = ParseNews(cacheFile);
				if (currentNews != null)
					DisplayNews(currentNews);

				var newsButton = newsBG.GetOrNull<DropDownButtonWidget>("NEWS_BUTTON");
				if (newsButton != null)
				{
					if (!fetchedNews)
					{
						Task.Run(async () =>
						{
							try
							{
								var client = HttpClientFactory.Create();

								// Send the mod and engine version to support version-filtered news (update prompts)
								var url = new HttpQueryBuilder(webServices.GameNews)
								{
									{ "version", Game.EngineVersion },
									{ "mod", modData.Manifest.Id },
									{ "modversion", modData.Manifest.Metadata.DisplayVersionOrVersion }
								}.ToString();

								var response = await client.GetStringAsync(url);
								await File.WriteAllTextAsync(cacheFile, response);

								Game.RunAfterTick(() => // run on the main thread
								{
									fetchedNews = true;
									var newNews = ParseNews(cacheFile);
									if (newNews == null)
										return;

									DisplayNews(newNews);

									if (currentNews == null || newNews.Any(n => !currentNews.Select(c => c.DateTime).Contains(n.DateTime)))
										OpenNewsPanel(newsButton);
								});
							}
							catch (Exception e)
							{
								Game.RunAfterTick(() => // run on the main thread
									SetNewsStatus(FluentProvider.GetMessage(NewsRetrivalFailed, "message", e.Message)));
							}
						});
					}

					newsButton.OnClick = () => OpenNewsPanel(newsButton);
				}
			}
		}

		void OpenNewsPanel(DropDownButtonWidget button)
		{
			newsOpen = true;
			button.AttachPanel(newsPanel, () => newsOpen = false);
		}

		void OnRemoteDirectConnect(ConnectionTarget endpoint)
		{
			SwitchMenu(MenuType.None);
			Ui.OpenWindow("MULTIPLAYER_PANEL", new WidgetArgs
			{
				{ "onStart", RemoveShellmapUI },
				{ "onExit", () => SwitchMenu(MenuType.Main) },
				{ "directConnectEndPoint", endpoint },
				{ "initialMode", MultiplayerServerMode.Local },
			});
		}

		static void LoadMapIntoEditor(string uid)
		{
			Game.LoadEditor(uid);

			DiscordService.UpdateStatus(DiscordState.InMapEditor);

			lastGameState = MenuPanel.MapEditor;
		}

		void SetNewsStatus(string message)
		{
			message = WidgetUtils.WrapText(message, newsStatus.Bounds.Width, Game.Renderer.Fonts[newsStatus.Font]);
			newsStatus.GetText = () => message;
		}

		sealed class NewsItem
		{
			public string Title;
			public string Author;
			public DateTime DateTime;
			public string Content;
		}

		NewsItem[] ParseNews(string path)
		{
			if (!File.Exists(path))
				return null;

			try
			{
				return MiniYaml.FromFile(path).Select(node =>
				{
					var nodesDict = node.Value.ToDictionary();
					return new NewsItem
					{
						Title = nodesDict["Title"].Value,
						Author = nodesDict["Author"].Value,
						DateTime = FieldLoader.GetValue<DateTime>("DateTime", node.Key),
						Content = nodesDict["Content"].Value
					};
				}).ToArray();
			}
			catch (Exception ex)
			{
				SetNewsStatus(FluentProvider.GetMessage(NewsParsingFailed, "message", ex.Message));
			}

			return null;
		}

		void DisplayNews(IEnumerable<NewsItem> newsItems)
		{
			newsPanel.RemoveChildren();
			SetNewsStatus("");

			foreach (var item in newsItems)
			{
				var newsItem = newsTemplate.Clone();

				var titleLabel = newsItem.Get<LabelWidget>("TITLE");
				titleLabel.GetText = () => item.Title;

				var authorDateTimeLabel = newsItem.Get<LabelWidget>("AUTHOR_DATETIME");
				var authorDateTime = FluentProvider.GetMessage(AuthorDateTime,
					"author", item.Author,
					"datetime", item.DateTime.ToLocalTime().ToString(CultureInfo.CurrentCulture));

				authorDateTimeLabel.GetText = () => authorDateTime;

				var contentLabel = newsItem.Get<LabelWidget>("CONTENT");
				var content = item.Content.Replace("\\n", "\n");
				content = WidgetUtils.WrapText(content, contentLabel.Bounds.Width, Game.Renderer.Fonts[contentLabel.Font]);
				contentLabel.GetText = () => content;
				contentLabel.Bounds.Height = Game.Renderer.Fonts[contentLabel.Font].Measure(content).Y;
				newsItem.Bounds.Height += contentLabel.Bounds.Height;

				newsPanel.AddChild(newsItem);
				newsPanel.Layout.AdjustChildren();
				newsPanel.Bounds.Height = Math.Min(newsPanel.ContentHeight, maxNewsHeight);
			}
		}

		void RemoveShellmapUI()
		{
			rootMenu.Parent.RemoveChild(rootMenu);
		}

		void StartSkirmishGame()
		{
			SwitchMenu(MenuType.None);

			var map = modData.MapCache.ChooseInitialMap(modData.MapCache.PickLastModifiedMap(MapVisibility.Lobby) ?? Game.Settings.Server.Map, Game.CosmeticRandom);
			Game.Settings.Server.Map = map;
			Game.Settings.Save();

			ConnectionLogic.Connect(Game.CreateLocalServer(map, isSkirmish: true),
				"",
				OpenSkirmishLobbyPanel,
				() => { Game.CloseServer(); SwitchMenu(SingleplayerOrMain); });
		}

		internal static void RememberSkirmishRoom(World world)
		{
			if (world.Type != WorldType.Regular || world.IsReplay || !world.LobbyInfo.GlobalSettings.Skirmish ||
				world.LobbyInfo.GlobalSettings.Dedicated || world.LobbyInfo.NonBotClients.Count() != 1)
				return;

			skirmishRoomToRestore = Session.Deserialize(world.LobbyInfo.Serialize(), nameof(RememberSkirmishRoom));
			lastGameState = MenuPanel.Skirmish;
		}

		void RestoreSkirmishRoom()
		{
			var room = skirmishRoomToRestore;
			skirmishRoomToRestore = null;
			if (room == null)
			{
				SwitchMenu(MenuType.Main);
				return;
			}

			var map = modData.MapCache.GetUpdatedMap(room.GlobalSettings.Map);
			if (map == null || map != room.GlobalSettings.Map || modData.MapCache[map].Status != MapStatus.Available)
			{
				StartSkirmishGame();
				return;
			}

			SwitchMenu(MenuType.None);
			void OnFailure()
			{
				Game.Disconnect();
				SwitchMenu(SingleplayerOrMain);
			}

			ConnectionLogic.Connect(Game.CreateLocalServer(map, isSkirmish: true), "", () =>
			{
				var manager = Game.ActiveOrderManager;
				var previousPlayer = room.NonBotClients.Single();
				if (previousPlayer.Index == manager.LocalClient.Index)
				{
					previousPlayer.State = Session.ClientState.NotReady;
					room.GlobalSettings.RandomSeed = Game.CosmeticRandom.Next();
					manager.IssueOrder(Order.Command($"sync_lobby {room.Serialize()}"));
				}

				OpenSkirmishLobbyPanel();
			}, OnFailure, (_, _) => OnFailure());
		}

		void OpenMissionBrowserPanel(string map, MenuType? returnMenu = null)
		{
			if (ReleaseEditionNotice.BlockRestrictedMode()) return;
			SwitchMenu(MenuType.None);
			Game.OpenWindow("MISSIONBROWSER_PANEL", new WidgetArgs
			{
				{ "onExit", () => { Game.Disconnect(); SwitchMenu(returnMenu ?? SingleplayerOrMain); } },
				{ "onStart", () => { RemoveShellmapUI(); lastGameState = MenuPanel.Missions; } },
				{ "initialMap", map }
			});
		}

		void OpenEncyclopediaPanel()
		{
			SwitchMenu(MenuType.None);
			Game.OpenWindow("ENCYCLOPEDIA_PANEL", new WidgetArgs
			{
				{ "onExit", () => SwitchMenu(SingleplayerOrMain) }
			});
		}

		void OpenSkirmishLobbyPanel()
		{
			SwitchMenu(MenuType.None);
			Game.OpenWindow("SERVER_LOBBY", new WidgetArgs
			{
				{ "onExit", () => { Game.Disconnect(); SwitchMenu(SingleplayerOrMain); } },
				{ "onStart", () => { RemoveShellmapUI(); lastGameState = MenuPanel.Skirmish; } },
				{ "skirmishMode", true }
			});
		}

		void OpenMultiplayerPanel()
		{
			SwitchMenu(MenuType.None);
			OpenMultiplayerHub();
		}

		void OpenMultiplayerHub()
		{
			Ui.OpenWindow("MULTIPLAYER_HUB", new WidgetArgs
			{
				{ "onExit", () => SwitchMenu(MenuType.Main) },
				{ "openOnline", () => OpenRoomBrowser(MultiplayerServerMode.Online) },
				{ "openLocal", () => OpenRoomBrowser(MultiplayerServerMode.Local) },
				{ "openRanked", OpenRankedPanel },
				{ "openLeaderboard", OpenRankedLeaderboard },
			});
		}

		void OpenRoomBrowser(MultiplayerServerMode mode)
		{
			Ui.OpenWindow("MULTIPLAYER_PANEL", new WidgetArgs
			{
				{ "onStart", () => { RemoveShellmapUI(); lastGameState = MenuPanel.Multiplayer; } },
				{ "onExit", OpenMultiplayerHub },
				{ "directConnectEndPoint", null },
				{ "initialMode", mode },
			});
		}

		void OpenRankedPanel()
		{
			if (ReleaseEditionNotice.BlockRestrictedMode()) return;
			Ui.OpenWindow("RANKED_MATCH_PANEL", new WidgetArgs
			{
				{ "onExit", OpenMultiplayerHub },
				{ "onAssigned", (Action<RankedMatchAssignment>)ConnectRankedAssignment },
			});
		}

		void OpenRankedLeaderboard()
		{
			if (ReleaseEditionNotice.BlockRestrictedMode()) return;
			Ui.OpenWindow("RANKED_LEADERBOARD_PANEL", new WidgetArgs
			{
				{ "onExit", OpenMultiplayerHub },
			});
		}

		void OpenRankedResult(string matchId, string opponent)
		{
			SwitchMenu(MenuType.None);
			Ui.OpenWindow("RANKED_RESULT_PANEL", new WidgetArgs
			{
				{ "matchId", matchId },
				{ "opponent", opponent },
				{ "onExit", OpenMultiplayerHub },
			});
		}

		void ConnectRankedAssignment(RankedMatchAssignment assignment)
		{
			void OnLobbyExit()
			{
				pendingRankedResultMatchId = null;
				pendingRankedResultOpponent = null;
				Game.Disconnect();
				SwitchMenu(MenuType.Main);
			}

			ConnectionLogic.ConnectRanked(assignment,
				() => Game.OpenWindow("SERVER_LOBBY", new WidgetArgs
				{
					{ "onStart", () =>
						{
							RemoveShellmapUI();
							pendingRankedResultMatchId = assignment.MatchId;
							pendingRankedResultOpponent = assignment.Opponent;
							lastGameState = MenuPanel.Multiplayer;
						} },
					{ "onExit", (Action)OnLobbyExit },
					{ "skirmishMode", false }
				}),
				() => SwitchMenu(MenuType.Main));
		}

		void OpenGameRecommendationsPanel()
		{
			var returnMenu = menuType == MenuType.Singleplayer ? MenuType.Singleplayer : MenuType.Main;
			var panel = Game.OpenWindow("GAME_RECOMMENDATIONS_PANEL", new WidgetArgs());
			var screen = IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution);
			new GameRecommendationsLayout(screen).Apply(panel);
			panel.Get<LogicTickerWidget>("LAYOUT_WATCHER").OnTick = () =>
			{
				var current = IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution);
				if (screen.Equals(current)) return;
				screen = current;
				new GameRecommendationsLayout(current).Apply(panel);
			};
			foreach (var id in GameRecommendationsCatalog.ProjectIds)
			{
				var url = GameRecommendationsCatalog.ProjectUrl(id);
				panel.Get<ButtonWidget>("PROJECT_" + id).OnClick = () =>
				{
					if (Platform.IsIOS) Game.OpenRecommendedProject(url);
					else OpenOfficialPage(url);
				};
			}
			panel.Get<ButtonWidget>("BACK_BUTTON").OnClick = () =>
			{
				Ui.CloseWindow();
				SwitchMenu(returnMenu);
			};
			SwitchMenu(MenuType.None);
		}

		void OpenReplayBrowserPanel()
		{
			var returnMenu = menuType == MenuType.Singleplayer ? MenuType.Singleplayer : MenuType.Main;
			SwitchMenu(MenuType.None);
			Ui.OpenWindow("REPLAYBROWSER_PANEL", new WidgetArgs
			{
				{ "onExit", () => SwitchMenu(returnMenu) },
				{ "onStart", () => { RemoveShellmapUI(); lastGameState = MenuPanel.Replays; } }
			});
		}

		void OpenGameSaveBrowserPanel()
		{
			SwitchMenu(MenuType.None);
			Ui.OpenWindow("GAMESAVE_BROWSER_PANEL", new WidgetArgs
			{
				{ "onExit", () => SwitchMenu(SingleplayerOrMain) },
				{ "onStart", () => { RemoveShellmapUI(); lastGameState = MenuPanel.GameSaves; } },
				{ "isSavePanel", false },
				{ "world", null }
			});
		}

		void OpenResourceManagement()
		{
			Game.Settings.Save();
			if (Platform.IsIOS)
			{
				Game.OpenContentManagement();
				return;
			}

			if (contentInstaller != null)
				Game.RunAfterTick(() => Game.InitializeMod(contentInstaller.ContentInstallerMod, new Arguments()));
		}

		void OpenSettingsPanel() => OpenSettingsPanel(null);

		void OpenSettingsPanel(string initialPanel)
		{
			SwitchMenu(MenuType.None);
			var settings = Game.OpenWindow("SETTINGS_PANEL", new WidgetArgs
			{
				{ "onExit", () => SwitchMenu(MenuType.Main) }
			});
			if (initialPanel != null)
				settings.Get("SETTINGS_TAB_CONTAINER").GetOrNull<ButtonWidget>(initialPanel)?.OnClick();
		}

		void OpenSpecialThanksPanel()
		{
			var panel = Game.OpenWindow("SPECIAL_THANKS_PANEL", new WidgetArgs());
			panel.Get<ButtonWidget>("SUPPORT_BUTTON").OnClick = () =>
				OpenSpecialThanksLink(Game.OpenSupportPage, "https://nukehour.com/supporters#support");
			panel.Get<ButtonWidget>("MORE_BUTTON").OnClick = () =>
				OpenSpecialThanksLink(Game.OpenSupportersPage, "https://nukehour.com/supporters");
			panel.Get<ButtonWidget>("BACK_BUTTON").OnClick = () =>
			{
				Ui.CloseWindow();
				SwitchMenu(MenuType.Main);
			};

			SwitchMenu(MenuType.None);
		}

		static void OpenSpecialThanksLink(Action openOnIOS, string url)
		{
			if (Platform.IsIOS)
			{
				openOnIOS();
				return;
			}

			OpenOfficialPage(url);
		}

		static void OpenOfficialPage(string url)
		{
			try
			{
				using var browser = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("/usr/bin/open")
				{
					UseShellExecute = false,
					ArgumentList = { url }
				});
			}
			catch (Exception ex)
			{
				Log.Write("debug", $"Unable to open NUKE HOUR website: {ex.Message}");
			}
		}

		void OpenAboutPanel()
		{
			var aboutPanel = Game.OpenWindow("ABOUT_PANEL", new WidgetArgs());
			var aboutScreen = IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution);
			new AboutPanelLayout(aboutScreen, Game.Settings.Game.MenuTheme == MenuThemeMode.TacticalRounded).Apply(aboutPanel);
			aboutPanel.Get<LogicTickerWidget>("ABOUT_LAYOUT_WATCHER").OnTick = () =>
			{
				var current = IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution);
				if (aboutScreen.Equals(current))
					return;
				aboutScreen = current;
				new AboutPanelLayout(current, Game.Settings.Game.MenuTheme == MenuThemeMode.TacticalRounded).Apply(aboutPanel);
			};
			aboutPanel.Get<ButtonWidget>("WEBSITE_BUTTON").OnClick = () => OpenOfficialPage("https://nukehour.com");
			aboutPanel.Get<ButtonWidget>("BACK_BUTTON").OnClick = () =>
			{
				Ui.CloseWindow();
				SwitchMenu(MenuType.Main);
			};

			SwitchMenu(MenuType.None);
		}

		void LaunchIntoRequestedPanel()
		{
			var target = Game.Settings.Game.LaunchInto;
			if (string.IsNullOrEmpty(target))
				return;

			Game.Settings.Game.LaunchInto = "";

			// Local patch: support deep-link targets of the form "<command> <argument>"
			// so external launchers can jump straight into a specific replay or saved game.
			var separator = target.IndexOf(' ');
			var command = separator < 0 ? target.ToLowerInvariant() : target.Substring(0, separator).ToLowerInvariant();
			var argument = separator < 0 ? null : target.Substring(separator + 1);

			switch (command)
			{
				case "replay" when !string.IsNullOrEmpty(argument):
					Game.JoinReplay(argument);
					break;
				case "loadsave" when !string.IsNullOrEmpty(argument):
					LoadSavedGame(argument);
					break;
				case "skirmish" when !string.IsNullOrEmpty(argument):
					StartSkirmishGameDeepLink(argument);
					break;
				case "connect" when !string.IsNullOrEmpty(argument):
					ConnectToServerDeepLink(argument);
					break;
				case "recommendations":
					OpenGameRecommendationsPanel();
					break;
				case "singleplayer":
					SwitchMenu(SingleplayerOrMain);
					break;
				case "skirmish":
					StartSkirmishGame();
					break;
				case "multiplayer":
					OpenMultiplayerPanel();
					break;
				case "ranked":
					SwitchMenu(MenuType.None);
					OpenRankedPanel();
					break;
				case "leaderboard":
					SwitchMenu(MenuType.None);
					OpenRankedLeaderboard();
					break;
				case "load":
					OpenGameSaveBrowserPanel();
					break;
				case "ai-settings":
					OpenSettingsPanel("AI_PANEL");
					break;
				case "settings":
					OpenSettingsPanel();
					break;
				case "thanks":
					OpenSpecialThanksPanel();
					break;
				case "replays":
					OpenReplayBrowserPanel();
					break;
				case "missions":
					var hasMissions = modData.MapCache
						.Any(p => p.Status == MapStatus.Available && p.Visibility.HasFlag(MapVisibility.MissionSelector));
					if (hasMissions)
						OpenMissionBrowserPanel(modData.MapCache.PickLastModifiedMap(MapVisibility.MissionSelector));

					break;
				case "editor":
					SwitchMenu(MenuType.MapEditor);
					break;
				case "assetbrowser":
					SwitchMenu(MenuType.None);
					Game.OpenWindow("ASSETBROWSER_PANEL", new WidgetArgs
					{
						{ "onExit", () => SwitchMenu(MenuType.Main) }
					});
					break;
				case "credits":
					Game.OpenWindow("CREDITS_PANEL", new WidgetArgs
					{
						{ "onExit", () => SwitchMenu(MenuType.Main) }
					});
					break;
				case "music":
					SwitchMenu(MenuType.None);
					var musicPanel = Game.OpenWindow("MUSIC_PANEL", new WidgetArgs
					{
						{ "onExit", () => SwitchMenu(MenuType.Main) }
					});
					IosTouchMenuLogic.ApplyIosFonts(musicPanel);
					var musicScreen = IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution);
					new IngameCommandLayout(musicScreen).ApplyMusic(musicPanel,
						new BackgroundWidget { Background = Game.Settings.Game.MenuTheme == MenuThemeMode.TacticalRounded
							? "tactical-harbor-background" : "menu-panel" }, modData);
					if (Game.Settings.Game.MenuTheme == MenuThemeMode.TacticalRounded)
					{
						musicPanel.Get<BackgroundWidget>("COMMAND_MUSIC_SHELL").Background = "tactical-harbor-background";
						musicPanel.Get<ScrollPanelWidget>("MUSIC_LIST").Background = "lobby-metal-panel";
						musicPanel.Get<ScrollPanelWidget>("COMMAND_MUSIC_SCROLL").Background = "lobby-metal-panel";
						musicPanel.Get<SliderWidget>("MUSIC_SLIDER").Thumb = "cc-mp-control";
					}
					break;
				case "content":
					if (contentInstaller != null)
						Game.RunAfterTick(() => Game.InitializeMod(contentInstaller.ContentInstallerMod, new Arguments()));

					break;
			}
		}

		// Local patch: replicate GameSaveBrowserLogic's load flow so LaunchInto
		// can deep-link into a specific saved game ("loadsave <filename>").
		void LoadSavedGame(string saveFilename)
		{
			try
			{
				var root = Path.Combine(Platform.SupportDir, "Saves", modData.Manifest.Id, modData.UserContentStorageVersion);
				var path = SaveDirectory.Resolve(root, saveFilename, true);
				var settings = GameSave.ReadPreviewSettings(path);
				var map = string.IsNullOrEmpty(settings.Map) ? null : modData.MapCache[settings.Map];
				if (map?.Status != MapStatus.Available)
				{
					ConfirmationDialogs.ButtonPrompt(modData, "dialog-save-error-title", "notification-save-map-unavailable",
						onConfirm: () => { }, confirmText: "button-back");
					return;
				}

				var orders = new[]
				{
					Order.FromTargetString("LoadGameSave", saveFilename, true),
					Order.Command($"state {Session.ClientState.Ready}")
				};

				Game.CreateAndStartLocalServer(map.Uid, orders, settings.Skirmish);
			}
			catch (Exception ex)
			{
				Log.Write("debug", ex.ToString());
				ConfirmationDialogs.ButtonPrompt(modData, "dialog-save-error-title", "notification-save-load-failed",
					onConfirm: () => { }, confirmText: "button-back");
			}
		}

		// Local patch: deep-link straight into a running skirmish, bypassing the lobby UI.
		// Argument format: "<mapUid> <lobby command 1>|<lobby command 2>|..."
		// Lobby commands follow LobbyCommands grammar (option/slot_bot/faction/team/spawn...).
		// A final "state Ready" is appended, which auto-starts local (singleplayer-enabled) games.
		void StartSkirmishGameDeepLink(string argument)
		{
			SwitchMenu(MenuType.None);

			var parts = argument.Split(new[] { ' ' }, 2);
			var mapUid = parts[0];

			// Resolve by UID first, then by package folder / title so external launchers
			// can reference maps without replicating the SHA1-based UID algorithm.
			// PackageName is a full path; match on the final path segment like Game.Initialize.
			var preview = modData.MapCache.FirstOrDefault(p =>
				p.Status == MapStatus.Available &&
				(p.Uid == mapUid ||
				 string.Equals(Path.GetFileName(p.PackageName), mapUid, StringComparison.OrdinalIgnoreCase) ||
				 string.Equals(Path.GetFileNameWithoutExtension(p.PackageName), mapUid, StringComparison.OrdinalIgnoreCase) ||
				 string.Equals(p.Title, mapUid, StringComparison.OrdinalIgnoreCase)));
			if (preview == null)
			{
				// Do not fall back to Settings.Server.Map — that silently starts the wrong
				// (often smaller) map and then lobby commands like slot_bot Multi2 crash.
				Log.Write("debug", $"Skirmish deep-link map not found: '{mapUid}'");
				StartSkirmishGame();
				return;
			}

			mapUid = preview.Uid;

			Game.Settings.Server.Map = mapUid;
			Game.Settings.Save();

			var setupOrders = new List<Order>();
			if (parts.Length > 1)
				foreach (var cmd in parts[1].Split('|'))
					if (!string.IsNullOrWhiteSpace(cmd))
						setupOrders.Add(Order.Command(cmd.Trim()));

			setupOrders.Add(Order.Command($"state {Session.ClientState.Ready}"));
			Game.CreateAndStartLocalServer(mapUid, setupOrders, isSkirmish: true);
		}

		// Local patch: deep-link straight into a multiplayer server lobby, bypassing
		// the server browser UI. Argument format: "<host>" or "<host>:<port>".
		void ConnectToServerDeepLink(string endpoint)
		{
			SwitchMenu(MenuType.None);

			var host = endpoint;
			var port = 1234;
			var idx = endpoint.LastIndexOf(':');
			if (idx > 0 && int.TryParse(endpoint.Substring(idx + 1), out var parsed))
			{
				host = endpoint.Substring(0, idx);
				port = parsed;
			}

			void OnLobbyExit()
			{
				Game.Disconnect();
				SwitchMenu(MenuType.Main);
			}

			ConnectionLogic.Connect(new ConnectionTarget(host, port), "",
				() => Game.OpenWindow("SERVER_LOBBY", new WidgetArgs
				{
					{ "onStart", () => { RemoveShellmapUI(); lastGameState = MenuPanel.Multiplayer; } },
					{ "onExit", (Action)OnLobbyExit },
					{ "skirmishMode", false }
				}),
				() => SwitchMenu(MenuType.Main));
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing)
			{
				Game.OnRemoteDirectConnect -= OnRemoteDirectConnect;
				Game.BeforeGameStart -= RemoveShellmapUI;
			}

			Game.OnShellmapLoaded -= OpenMenuBasedOnLastGame;
			base.Dispose(disposing);
		}

		void OpenMenuBasedOnLastGame()
		{
			switch (lastGameState)
			{
				case MenuPanel.Missions:
					OpenMissionBrowserPanel(null);
					break;

				case MenuPanel.Replays:
					OpenReplayBrowserPanel();
					break;

				case MenuPanel.Skirmish:
					RestoreSkirmishRoom();
					break;

				case MenuPanel.Multiplayer:
					if (pendingRankedResultMatchId != null)
					{
						var matchId = pendingRankedResultMatchId;
						var opponent = pendingRankedResultOpponent;
						pendingRankedResultMatchId = null;
						pendingRankedResultOpponent = null;
						OpenRankedResult(matchId, opponent);
					}
					else
						OpenMultiplayerPanel();
					break;

				case MenuPanel.MapEditor:
					SwitchMenu(MenuType.MapEditor);
					break;

				case MenuPanel.GameSaves:
					SwitchMenu(SingleplayerOrMain);
					break;
			}

			lastGameState = MenuPanel.None;
		}
	}
}
