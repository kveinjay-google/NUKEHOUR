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
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public class DisplaySettingsLogic : ChromeLogic
	{
		[FluentReference]
		const string InterfaceStyleClassic = "button-main-menu-ui-style-classic";

		[FluentReference]
		const string InterfaceStyleHighDefinition = "button-main-menu-ui-style-hd";

		[FluentReference]
		const string Close = "options-camera.close";

		[FluentReference]
		const string Medium = "options-camera.medium";

		[FluentReference]
		const string Far = "options-camera.far";

		[FluentReference]
		const string Furthest = "options-camera.furthest";

		[FluentReference]
		const string Extended = "options-camera.extended";

		[FluentReference]
		const string Windowed = "options-display-mode.windowed";

		[FluentReference]
		const string LegacyFullscreen = "options-display-mode.legacy-fullscreen";

		[FluentReference]
		const string Fullscreen = "options-display-mode.fullscreen";

		[FluentReference("number")]
		const string Display = "label-video-display-index";

		[FluentReference]
		const string Standard = "options-status-bars.standard";

		[FluentReference]
		const string ShowOnDamage = "options-status-bars.show-on-damage";

		[FluentReference]
		const string AlwaysShow = "options-status-bars.always-show";

		[FluentReference]
		const string Automatic = "options-target-lines.automatic";

		[FluentReference]
		const string Manual = "options-target-lines.manual";

		[FluentReference]
		const string Disabled = "options-target-lines.disabled";

		[FluentReference("fps")]
		const string FrameLimiter = "checkbox-frame-limiter";
		static class GraphicsBaseline
		{
			public static readonly int VideoDisplay;
			public static readonly WindowMode Mode;
			public static readonly int2 WindowedSize;
			public static readonly int2 FullscreenSize;
			public static readonly GLProfile GLProfile;

			static GraphicsBaseline()
			{
				var original = Game.Settings.Graphics;
				Mode = original.Mode;
				VideoDisplay = original.VideoDisplay;
				WindowedSize = original.WindowedSize;
				FullscreenSize = original.FullscreenSize;
				GLProfile = original.GLProfile;
			}
		}

		readonly ModData modData;
		readonly WorldRenderer worldRenderer;
		readonly WorldViewportSizes viewportSizes;
		readonly string originalLanguagePreference;
		readonly string originalEffectiveLanguage;

		readonly string showOnDamage;
		readonly string alwaysShow;

		readonly string automatic;
		readonly string manual;
		readonly string disabled;

		readonly string legacyFullscreen;
		readonly string fullscreen;

		[ObjectCreator.UseCtor]
		public DisplaySettingsLogic(
			Action<string, string, Func<Widget, Func<bool>>, Func<Widget, Action>> registerPanel,
			string panelID, string label, ModData modData, WorldRenderer worldRenderer)
		{
			this.worldRenderer = worldRenderer;
			this.modData = modData;
			viewportSizes = modData.Manifest.Get<WorldViewportSizes>();
			originalLanguagePreference = LanguageSelectionPolicy.NormalizePreference(Game.Settings.Game.Language);
			originalEffectiveLanguage = FluentProvider.CurrentLanguage;

			legacyFullscreen = FluentProvider.GetMessage(LegacyFullscreen);
			fullscreen = FluentProvider.GetMessage(Fullscreen);

			registerPanel(panelID, label, InitPanel, ResetPanel);

			showOnDamage = FluentProvider.GetMessage(ShowOnDamage);
			alwaysShow = FluentProvider.GetMessage(AlwaysShow);

			automatic = FluentProvider.GetMessage(Automatic);
			manual = FluentProvider.GetMessage(Manual);
			disabled = FluentProvider.GetMessage(Disabled);
		}

		public static string GetViewportSizeName(ModData modData, WorldViewport worldViewport)
		{
			switch (worldViewport)
			{
				case WorldViewport.Close:
					return FluentProvider.GetMessage(Close);
				case WorldViewport.Medium:
					return FluentProvider.GetMessage(Medium);
				case WorldViewport.Far:
					return FluentProvider.GetMessage(Far);
				case WorldViewport.Native:
					return FluentProvider.GetMessage(Furthest);
				case WorldViewport.Extended:
					return FluentProvider.GetMessage(Extended);
				default:
					return "";
			}
		}

		internal static CheckboxWidget CreateQuickbarToggle(ModData modData, string id)
		{
			var settings = Game.Settings;
			return new CheckboxWidget(modData)
			{
				Id = id, LabelOnLeft = true, ToggleSwitch = true, VisualHeight = 0, Font = "SettingsRegular",
				GetText = () => FluentProvider.CurrentLanguage.StartsWith("zh", StringComparison.OrdinalIgnoreCase)
					? "快捷栏仅显示图标" : "Quickbar icons only",
				IsChecked = () => settings.Game.QuickbarIconsOnly,
				OnClick = () =>
				{
					settings.Game.QuickbarIconsOnly = !settings.Game.QuickbarIconsOnly;
					settings.Save();
				}
			};
		}

		Func<bool> InitPanel(Widget panel)
		{
			var ds = Game.Settings.Graphics;
			var gs = Game.Settings.Game;
			var world = worldRenderer.World;
			var scrollPanel = panel.Get<ScrollPanelWidget>("SETTINGS_SCROLLPANEL");

			if (Platform.IsIOS && modData.Manifest.Id == "ra2" && scrollPanel.GetOrNull("QUICKBAR_ICONS_ONLY_CONTAINER") == null)
			{
				var cell = new ContainerWidget { Id = "QUICKBAR_ICONS_ONLY_CONTAINER" };
				cell.AddChild(CreateQuickbarToggle(modData, "QUICKBAR_ICONS_ONLY"));
				scrollPanel.AddChild(cell);
			}

			SettingsUtils.BindCheckboxPref(panel, "CURSORDOUBLE_CHECKBOX", ds, "CursorDouble");
			SettingsUtils.BindCheckboxPref(panel, "FOG_OVERLAY_CHECKBOX", ds, "ShowFogOverlay");
			SettingsUtils.BindCheckboxPref(panel, "VSYNC_CHECKBOX", ds, "VSync");
			SettingsUtils.BindCheckboxPref(panel, "FRAME_LIMIT_CHECKBOX", ds, "CapFramerate");
			SettingsUtils.BindCheckboxPref(panel, "FRAME_LIMIT_GAMESPEED_CHECKBOX", ds, "CapFramerateToGameFps");
			SettingsUtils.BindIntSliderPref(panel, "FRAME_LIMIT_SLIDER", ds, "MaxFramerate");
			SettingsUtils.BindCheckboxPref(panel, "PLAYER_STANCE_COLORS_CHECKBOX", gs, "UsePlayerStanceColors");

			var cb = panel.Get<CheckboxWidget>("PLAYER_STANCE_COLORS_CHECKBOX");
			cb.IsChecked = () => gs.UsePlayerStanceColors;
			cb.OnClick = () =>
			{
				gs.UsePlayerStanceColors = cb.IsChecked() ^ true;
				Player.SetupRelationshipColors(world.Players, world.LocalPlayer, worldRenderer, false);
			};

			if (panel.GetOrNull<CheckboxWidget>("PAUSE_SHELLMAP_CHECKBOX") != null)
				SettingsUtils.BindCheckboxPref(panel, "PAUSE_SHELLMAP_CHECKBOX", gs, "PauseShellmap");

			SettingsUtils.BindCheckboxPref(panel, "HIDE_REPLAY_CHAT_CHECKBOX", gs, "HideReplayChat");

			var memoryDropdown = panel.GetOrNull<DropDownButtonWidget>("IOS_MEMORY_MODE_DROPDOWN");
			if (memoryDropdown != null)
			{
				panel.Get("IOS_MEMORY_MODE_ROW").IsVisible = () => Platform.IsIOS;
				memoryDropdown.GetText = () => FluentProvider.GetMessage("ios-memory-mode-" + ds.IosMemoryMode.ToString().ToLowerInvariant());
				memoryDropdown.OnMouseDown = _ =>
				{
					ScrollItemWidget Setup(IosMemoryMode mode, ScrollItemWidget template)
					{
						var item = ScrollItemWidget.Setup(template, () => ds.IosMemoryMode == mode, () => ds.IosMemoryMode = mode);
						item.Get<LabelWidget>("LABEL").GetText = () => FluentProvider.GetMessage("ios-memory-mode-" + mode.ToString().ToLowerInvariant());
						return item;
					}

					memoryDropdown.ShowDropDown("LABEL_DROPDOWN_TEMPLATE", 300,
						new[] { IosMemoryMode.Automatic, IosMemoryMode.Standard, IosMemoryMode.Low }, Setup);
				};
			}

			var windowModeDropdown = panel.Get<DropDownButtonWidget>("MODE_DROPDOWN");
			windowModeDropdown.OnMouseDown = _ => ShowWindowModeDropdown(windowModeDropdown, ds, scrollPanel);
			windowModeDropdown.GetText = () => ds.Mode == WindowMode.Windowed
				? FluentProvider.GetMessage(Windowed)
				: ds.Mode == WindowMode.Fullscreen ? legacyFullscreen : fullscreen;

			var displaySelectionDropDown = panel.Get<DropDownButtonWidget>("DISPLAY_SELECTION_DROPDOWN");
			displaySelectionDropDown.OnMouseDown = _ => ShowDisplaySelectionDropdown(displaySelectionDropDown, ds);
			var displaySelectionLabel = new CachedTransform<int, string>(i => FluentProvider.GetMessage(Display, "number", i + 1));
			displaySelectionDropDown.GetText = () => displaySelectionLabel.Update(ds.VideoDisplay);
			displaySelectionDropDown.IsDisabled = () => Game.Renderer.DisplayCount < 2;

			var glProfileLabel = new CachedTransform<GLProfile, string>(p => p == GLProfile.Automatic ? FluentProvider.GetMessage(Automatic) : p.ToString());
			var glProfileDropdown = panel.Get<DropDownButtonWidget>("GL_PROFILE_DROPDOWN");
			var disableProfile = Game.Renderer.SupportedGLProfiles.Length < 2 && ds.GLProfile == GLProfile.Automatic;
			glProfileDropdown.OnMouseDown = _ => ShowGLProfileDropdown(glProfileDropdown, ds);
			glProfileDropdown.GetText = () => glProfileLabel.Update(ds.GLProfile);
			glProfileDropdown.IsDisabled = () => disableProfile;

			var languageDropdown = panel.Get<DropDownButtonWidget>("LANGUAGE_DROPDOWN");
			languageDropdown.OnMouseDown = _ => ShowLanguageDropdown(languageDropdown, gs);
			languageDropdown.GetText = () => LanguageSelectionPolicy.GetDisplayName(
				string.IsNullOrWhiteSpace(gs.Language) ? originalLanguagePreference : gs.Language,
				FluentProvider.CurrentLanguage);

			var themeButton = panel.GetOrNull<DropDownButtonWidget>("MENU_THEME_BUTTON");
			if (themeButton != null)
			{
				string ThemeLabel(MenuThemeMode theme) => FluentProvider.GetMessage(theme switch
				{
					MenuThemeMode.ClassicSoviet => "label-menu-theme-classic",
					MenuThemeMode.TacticalRounded => "label-menu-theme-tactical",
					_ => "label-menu-theme-soviet"
				});
				themeButton.GetText = () => ThemeLabel(gs.MenuTheme);
				themeButton.OnMouseDown = _ =>
				{
					ScrollItemWidget Setup(MenuThemeMode theme, ScrollItemWidget template)
					{
						var item = ScrollItemWidget.Setup(template, () => gs.MenuTheme == theme, () => { gs.MenuTheme = theme; Game.Settings.Save(); });
						item.Get<LabelWidget>("LABEL").GetText = () => ThemeLabel(theme);
						return item;
					}
					themeButton.ShowDropDown("LABEL_DROPDOWN_TEMPLATE", 240, new[] { MenuThemeMode.SovietMetal, MenuThemeMode.ClassicSoviet, MenuThemeMode.TacticalRounded }, Setup);
				};
			}

			var interfaceStyleButton = panel.GetOrNull<ButtonWidget>("UI_STYLE_BUTTON");
			if (interfaceStyleButton != null)
			{
				interfaceStyleButton.GetText = () => FluentProvider.GetMessage(
					MainMenuLogic.InterfaceStyleLabelKey(gs.EffectiveInterfaceStyle));
				if (interfaceStyleButton is DropDownButtonWidget styleDropdown)
					styleDropdown.OnMouseDown = _ => ShowInterfaceStyleDropdown(styleDropdown, gs);
				else
					interfaceStyleButton.OnClick = () => MainMenuLogic.ToggleInterfaceStyle(gs, Game.Settings.Save);
			}

			var statusBarsDropDown = panel.Get<DropDownButtonWidget>("STATUS_BAR_DROPDOWN");
			statusBarsDropDown.OnMouseDown = _ => ShowStatusBarsDropdown(statusBarsDropDown, gs);
			statusBarsDropDown.GetText = () => gs.StatusBars == StatusBarsType.Standard
				? FluentProvider.GetMessage(Standard)
				: gs.StatusBars == StatusBarsType.DamageShow
					? showOnDamage
					: alwaysShow;

			var targetLinesDropDown = panel.Get<DropDownButtonWidget>("TARGET_LINES_DROPDOWN");
			targetLinesDropDown.OnMouseDown = _ => ShowTargetLinesDropdown(targetLinesDropDown, gs);
			targetLinesDropDown.GetText = () => gs.TargetLines == TargetLinesType.Automatic
				? automatic
				: gs.TargetLines == TargetLinesType.Manual
					? manual
					: disabled;

			var battlefieldCameraDropDown = panel.Get<DropDownButtonWidget>("BATTLEFIELD_CAMERA_DROPDOWN");
			var battlefieldCameraLabel = new CachedTransform<WorldViewport, string>(vs => GetViewportSizeName(modData, vs));
			battlefieldCameraDropDown.OnMouseDown = _ => ShowBattlefieldCameraDropdown(
				modData, battlefieldCameraDropDown, viewportSizes, ds, worldRenderer.Viewport.Tick);
			battlefieldCameraDropDown.GetText = () => battlefieldCameraLabel.Update(ds.ViewportDistance);

			BindTextNotificationPoolFilterSettings(panel, gs);

			// Update vsync immediately
			var vsyncCheckbox = panel.Get<CheckboxWidget>("VSYNC_CHECKBOX");
			var vsyncOnClick = vsyncCheckbox.OnClick;
			vsyncCheckbox.OnClick = () =>
			{
				vsyncOnClick();
				Game.Renderer.SetVSyncEnabled(ds.VSync);
			};

			var uiScaleDropdown = panel.Get<DropDownButtonWidget>("UI_SCALE_DROPDOWN");
			var uiScaleLabel = new CachedTransform<float, string>(s => $"{(int)(100 * s)}%");
			uiScaleDropdown.OnMouseDown = _ => ShowUIScaleDropdown(uiScaleDropdown, ds);
			uiScaleDropdown.GetText = () => uiScaleLabel.Update(ds.UIScale);

			var minResolution = viewportSizes.MinEffectiveResolution;
			var resolution = Game.Renderer.Resolution;
			var disableUIScale = world.Type != WorldType.Shellmap ||
				resolution.Width * ds.UIScale < 1.25f * minResolution.Width ||
				resolution.Height * ds.UIScale < 1.25f * minResolution.Height;

			uiScaleDropdown.IsDisabled = () => disableUIScale;
			panel.Get("UI_SCALE_DROPDOWN_CONTAINER").IsVisible = () => !Platform.IsTouchFirst;

			panel.Get("DISPLAY_SELECTION_CONTAINER").IsVisible = () => ds.Mode != WindowMode.Windowed;
			panel.Get("WINDOW_RESOLUTION_CONTAINER").IsVisible = () => ds.Mode == WindowMode.Windowed;
			var windowWidth = panel.Get<TextFieldWidget>("WINDOW_WIDTH");
			var origWidthText = windowWidth.Text = ds.WindowedSize.X.ToString(NumberFormatInfo.CurrentInfo);

			var windowHeight = panel.Get<TextFieldWidget>("WINDOW_HEIGHT");
			var origHeightText = windowHeight.Text = ds.WindowedSize.Y.ToString(NumberFormatInfo.CurrentInfo);
			windowHeight.Text = ds.WindowedSize.Y.ToString(NumberFormatInfo.CurrentInfo);

			var restartDesc = panel.Get("VIDEO_RESTART_REQUIRED_DESC");
			restartDesc.IsVisible = () => (Platform.IsIOS && ds.IosMemoryMode != IosMemoryPolicy.Current.Mode) ||
				ds.Mode != GraphicsBaseline.Mode ||
				ds.VideoDisplay != GraphicsBaseline.VideoDisplay || ds.GLProfile != GraphicsBaseline.GLProfile ||
				LanguageRequiresRestart(originalEffectiveLanguage,
					gs.Language, Game.Settings.SystemLanguageTag) ||
				(ds.Mode == WindowMode.Windowed && (origWidthText != windowWidth.Text || origHeightText != windowHeight.Text));

			var frameLimitGamespeedCheckbox = panel.Get<CheckboxWidget>("FRAME_LIMIT_GAMESPEED_CHECKBOX");
			var frameLimitCheckbox = panel.Get<CheckboxWidget>("FRAME_LIMIT_CHECKBOX");
			var frameLimitLabel = new CachedTransform<int, string>(fps => FluentProvider.GetMessage(FrameLimiter, "fps", fps));
			frameLimitCheckbox.GetText = () => frameLimitLabel.Update(ds.MaxFramerate);
			frameLimitCheckbox.IsDisabled = () => ds.CapFramerateToGameFps;

			panel.Get<SliderWidget>("FRAME_LIMIT_SLIDER").IsDisabled = () => !frameLimitCheckbox.IsChecked() || frameLimitGamespeedCheckbox.IsChecked();

			// Player profile
			var ps = Game.Settings.Player;

			var escPressed = false;
			var nameTextfield = panel.Get<TextFieldWidget>("PLAYERNAME");
			nameTextfield.SelectAllOnTouchFocus = true;
			nameTextfield.CenterText = true;
			nameTextfield.IsDisabled = () => world.Type != WorldType.Shellmap;
			nameTextfield.Text = Settings.SanitizedPlayerName(ps.Name);
			nameTextfield.OnLoseFocus = () =>
			{
				if (escPressed)
				{
					escPressed = false;
					return;
				}

				nameTextfield.Text = nameTextfield.Text.Trim();
				if (nameTextfield.Text.Length == 0)
					nameTextfield.Text = Settings.SanitizedPlayerName(ps.Name);
				else
				{
					nameTextfield.Text = Settings.SanitizedPlayerName(nameTextfield.Text);
					ps.Name = nameTextfield.Text;
				}
			};

			nameTextfield.OnEnterKey = _ => { nameTextfield.YieldKeyboardFocus(); return true; };
			nameTextfield.OnEscKey = _ =>
			{
				nameTextfield.Text = Settings.SanitizedPlayerName(ps.Name);
				escPressed = true;
				nameTextfield.YieldKeyboardFocus();
				return true;
			};

			var colorManager = modData.DefaultRules.Actors[SystemActors.World].TraitInfo<IColorPickerManagerInfo>();

			var colorDropdown = panel.Get<DropDownButtonWidget>("PLAYERCOLOR");
			colorDropdown.IsDisabled = () => world.Type != WorldType.Shellmap;
			colorDropdown.OnMouseDown = _ => colorManager.ShowClassicColorDropDown(colorDropdown, ps.Color, color =>
			{
				ps.Color = color;
				Game.Settings.Save();
			});
			colorDropdown.Get<ColorBlockWidget>("COLORBLOCK").GetColor = () => ps.Color;
			var swatches = new ContainerWidget { Id = "APPROVED_COLOR_SWATCHES" };
			colorDropdown.Parent.AddChild(swatches);
			foreach (var color in colorManager.PresetColors.Take(9))
			{
				var swatch = new ColorSwatchButtonWidget(modData)
				{
					SwatchColor = color, VisualHeight = 0,
					IsHighlighted = () => ps.Color == color,
					IsDisabled = () => world.Type != WorldType.Shellmap,
					OnClick = () => { ps.Color = color; Game.Settings.Save(); }
				};
				swatches.AddChild(swatch);
			}
			colorDropdown.IsVisible = () => false;


			if (Game.OpenScreenOrientation != null && panel.GetOrNull<Widget>("SCREEN_ORIENTATION_CONTAINER") == null)
			{
				var template = panel.Get<Widget>("BATTLEFIELD_CAMERA_DROPDOWN_CONTAINER");
				var row = new ContainerWidget { Id = "SCREEN_ORIENTATION_ROW", Bounds = template.Parent.Bounds,
					Width = template.Parent.Width, Height = template.Parent.Height };
				var control = template.Clone();
				control.Id = "SCREEN_ORIENTATION_CONTAINER";
				var title = control.Get<LabelWidget>("BATTLEFIELD_CAMERA");
				title.Id = "SCREEN_ORIENTATION_LABEL";
				title.GetText = () => FluentProvider.CurrentLanguage.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? "屏幕方向" : "Screen orientation";
				var button = control.Get<DropDownButtonWidget>("BATTLEFIELD_CAMERA_DROPDOWN");
				button.Id = "SCREEN_ORIENTATION_BUTTON";
				button.GetText = () =>
				{
					var chinese = FluentProvider.CurrentLanguage.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
					return (Game.GetScreenOrientation?.Invoke() ?? 0) switch
					{
						1 => chinese ? "固定横屏" : "Fixed landscape",
						2 => chinese ? "反向横屏（180°）" : "Reverse landscape (180°)",
						_ => chinese ? "自动横屏" : "Automatic landscape"
					};
				};
				button.OnMouseDown = _ => Game.OpenScreenOrientation();
				row.AddChild(control);
				var index = scrollPanel.Children.FindIndex(child => child.Id == "DISPLAY_SECTION_HEADER") + 1;
				scrollPanel.AddChild(row);
				scrollPanel.Children.Remove(row);
				scrollPanel.Children.Insert(Math.Max(0, index), row);
			}

			SettingsUtils.AdjustSettingsScrollPanelLayout(scrollPanel);

			return () =>
			{
				int.TryParse(windowWidth.Text, NumberStyles.Integer, NumberFormatInfo.CurrentInfo, out var x);
				int.TryParse(windowHeight.Text, NumberStyles.Integer, NumberFormatInfo.CurrentInfo, out var y);
				ds.WindowedSize = new int2(x, y);
				nameTextfield.YieldKeyboardFocus();

				return (Platform.IsIOS && ds.IosMemoryMode != IosMemoryPolicy.Current.Mode) ||
					ds.Mode != GraphicsBaseline.Mode ||
					ds.VideoDisplay != GraphicsBaseline.VideoDisplay ||
					ds.WindowedSize != GraphicsBaseline.WindowedSize ||
					ds.FullscreenSize != GraphicsBaseline.FullscreenSize ||
					ds.GLProfile != GraphicsBaseline.GLProfile ||
					LanguageRequiresRestart(originalEffectiveLanguage,
						gs.Language, Game.Settings.SystemLanguageTag);
			};
		}

		Action ResetPanel(Widget panel)
		{
			var ds = Game.Settings.Graphics;
			var ps = Game.Settings.Player;
			var gs = Game.Settings.Game;
			var dds = new GraphicSettings();
			var dps = new PlayerSettings();
			var dgs = new GameSettings();
			return () =>
			{
				ds.IosMemoryMode = dds.IosMemoryMode;
				ds.CapFramerate = dds.CapFramerate;
				ds.MaxFramerate = dds.MaxFramerate;
				ds.CapFramerateToGameFps = dds.CapFramerateToGameFps;
				ds.GLProfile = dds.GLProfile;
				ds.Mode = dds.Mode;
				ds.VideoDisplay = dds.VideoDisplay;
				ds.WindowedSize = dds.WindowedSize;
				ds.CursorDouble = dds.CursorDouble;
				ds.ShowFogOverlay = dds.ShowFogOverlay;
				ds.ViewportDistance = dds.ViewportDistance;

				if (ds.UIScale != dds.UIScale)
				{
					var oldScale = ds.UIScale;
					ds.UIScale = dds.UIScale;
					Game.Renderer.SetUIScale(dds.UIScale);
					RecalculateWidgetLayout(Ui.Root);
					Viewport.LastMousePos = (Viewport.LastMousePos.ToFloat2() * oldScale / ds.UIScale).ToInt2();
				}

				ps.Color = dps.Color;
				ps.Name = dps.Name;

				gs.TextNotificationPoolFilters = dgs.TextNotificationPoolFilters;
				gs.Language = dgs.Language;
				gs.UseHighDefinitionUI = dgs.UseHighDefinitionUI;
				gs.QuickbarIconsOnly = dgs.QuickbarIconsOnly;
				gs.MenuTheme = dgs.MenuTheme;
				gs.InterfaceStyle = dgs.InterfaceStyle;
			};
		}

		static void ShowInterfaceStyleDropdown(DropDownButtonWidget dropdown, GameSettings settings)
		{
			var styles = MainMenuLogic.VisibleInterfaceStyles();
			ScrollItemWidget Setup(InterfaceStyleMode style, ScrollItemWidget template)
			{
				var item = ScrollItemWidget.Setup(template, () => settings.EffectiveInterfaceStyle == style, () =>
				{
					settings.InterfaceStyle = style;
					settings.UseHighDefinitionUI = style != InterfaceStyleMode.Classic;
					Game.Settings.Save();
				});
				item.Get<LabelWidget>("LABEL").GetText = () => FluentProvider.GetMessage(MainMenuLogic.InterfaceStyleLabelKey(style));
				return item;
			}
			dropdown.ShowDropDown("LABEL_DROPDOWN_TEMPLATE", 240, styles, Setup);
		}

		static void ShowWindowModeDropdown(DropDownButtonWidget dropdown, GraphicSettings s, ScrollPanelWidget scrollPanel)
		{
			var options = new Dictionary<string, WindowMode>()
			{
				{ FluentProvider.GetMessage(Fullscreen), WindowMode.PseudoFullscreen },
				{ FluentProvider.GetMessage(LegacyFullscreen), WindowMode.Fullscreen },
				{ FluentProvider.GetMessage(Windowed), WindowMode.Windowed },
			};

			ScrollItemWidget SetupItem(string o, ScrollItemWidget itemTemplate)
			{
				var item = ScrollItemWidget.Setup(itemTemplate,
					() => s.Mode == options[o],
					() =>
					{
						s.Mode = options[o];
						SettingsUtils.AdjustSettingsScrollPanelLayout(scrollPanel);
					});

				item.Get<LabelWidget>("LABEL").GetText = () => o;
				return item;
			}

			dropdown.ShowDropDown("LABEL_DROPDOWN_TEMPLATE", 500, options.Keys, SetupItem);
		}

		public static bool LanguageRequiresRestart(
			string originalEffectiveLanguage,
			string currentPreference,
			string systemLanguageTag)
		{
			return LanguageSelectionPolicy.RequiresReload(
				originalEffectiveLanguage,
				LanguageSelectionPolicy.NormalizePreference(currentPreference),
				systemLanguageTag);
		}

		static void ShowLanguageDropdown(DropDownButtonWidget dropdown, GameSettings s)
		{
			var options = LanguageSelectionPolicy.SupportedPreferences;

			ScrollItemWidget SetupItem(string preference, ScrollItemWidget itemTemplate)
			{
				var normalizedPreference = LanguageSelectionPolicy.NormalizePreference(preference);
				var item = ScrollItemWidget.Setup(itemTemplate,
					() => LanguageSelectionPolicy.NormalizePreference(s.Language) == normalizedPreference,
					() => s.Language = normalizedPreference);

				item.Get<LabelWidget>("LABEL").GetText = () =>
					LanguageSelectionPolicy.GetDisplayName(normalizedPreference, FluentProvider.CurrentLanguage);
				return item;
			}

			dropdown.ShowDropDown("LABEL_DROPDOWN_TEMPLATE", 500, options, SetupItem);
		}

		public static void BindTextNotificationPoolFilterSettings(Widget panel, GameSettings gs)
		{
			void ToggleFilterFlag(TextNotificationPoolFilters f)
			{
				gs.TextNotificationPoolFilters ^= f;
				Game.Settings.Save();
			}

			var feedbackCheckbox = panel.GetOrNull<CheckboxWidget>("UI_FEEDBACK_CHECKBOX");
			if (feedbackCheckbox != null)
			{
				feedbackCheckbox.IsChecked = () => gs.TextNotificationPoolFilters.HasFlag(TextNotificationPoolFilters.Feedback);
				feedbackCheckbox.OnClick = () => ToggleFilterFlag(TextNotificationPoolFilters.Feedback);
			}

			var transientsCheckbox = panel.GetOrNull<CheckboxWidget>("TRANSIENTS_CHECKBOX");
			if (transientsCheckbox != null)
			{
				transientsCheckbox.IsChecked = () => gs.TextNotificationPoolFilters.HasFlag(TextNotificationPoolFilters.Transients);
				transientsCheckbox.OnClick = () => ToggleFilterFlag(TextNotificationPoolFilters.Transients);
			}
		}

		static void ShowStatusBarsDropdown(DropDownButtonWidget dropdown, GameSettings s)
		{
			var options = new Dictionary<string, StatusBarsType>()
			{
				{ FluentProvider.GetMessage(Standard), StatusBarsType.Standard },
				{ FluentProvider.GetMessage(ShowOnDamage), StatusBarsType.DamageShow },
				{ FluentProvider.GetMessage(AlwaysShow), StatusBarsType.AlwaysShow },
			};

			ScrollItemWidget SetupItem(string o, ScrollItemWidget itemTemplate)
			{
				var item = ScrollItemWidget.Setup(itemTemplate,
					() => s.StatusBars == options[o],
					() => s.StatusBars = options[o]);

				item.Get<LabelWidget>("LABEL").GetText = () => o;
				return item;
			}

			dropdown.ShowDropDown("LABEL_DROPDOWN_TEMPLATE", 500, options.Keys, SetupItem);
		}

		static void ShowDisplaySelectionDropdown(DropDownButtonWidget dropdown, GraphicSettings s)
		{
			ScrollItemWidget SetupItem(int o, ScrollItemWidget itemTemplate)
			{
				var item = ScrollItemWidget.Setup(itemTemplate,
					() => s.VideoDisplay == o,
					() => s.VideoDisplay = o);

				var label = FluentProvider.GetMessage(Display, "number", o + 1);
				item.Get<LabelWidget>("LABEL").GetText = () => label;
				return item;
			}

			dropdown.ShowDropDown("LABEL_DROPDOWN_TEMPLATE", 500, Enumerable.Range(0, Game.Renderer.DisplayCount), SetupItem);
		}

		static void ShowGLProfileDropdown(DropDownButtonWidget dropdown, GraphicSettings s)
		{
			ScrollItemWidget SetupItem(GLProfile o, ScrollItemWidget itemTemplate)
			{
				var item = ScrollItemWidget.Setup(itemTemplate,
					() => s.GLProfile == o,
					() => s.GLProfile = o);

				var label = o == GLProfile.Automatic ? FluentProvider.GetMessage(Automatic) : o.ToString();
				item.Get<LabelWidget>("LABEL").GetText = () => label;
				return item;
			}

			var profiles = new[] { GLProfile.Automatic }.Concat(Game.Renderer.SupportedGLProfiles);
			dropdown.ShowDropDown("LABEL_DROPDOWN_TEMPLATE", 500, profiles, SetupItem);
		}

		static void ShowTargetLinesDropdown(DropDownButtonWidget dropdown, GameSettings s)
		{
			var options = new Dictionary<string, TargetLinesType>()
			{
				{ FluentProvider.GetMessage(Automatic), TargetLinesType.Automatic },
				{ FluentProvider.GetMessage(Manual), TargetLinesType.Manual },
				{ FluentProvider.GetMessage(Disabled), TargetLinesType.Disabled },
			};

			ScrollItemWidget SetupItem(string o, ScrollItemWidget itemTemplate)
			{
				var item = ScrollItemWidget.Setup(itemTemplate,
					() => s.TargetLines == options[o],
					() => s.TargetLines = options[o]);

				item.Get<LabelWidget>("LABEL").GetText = () => o;
				return item;
			}

			dropdown.ShowDropDown("LABEL_DROPDOWN_TEMPLATE", 500, options.Keys, SetupItem);
		}

		public static List<WorldViewport> GetAvailableViewportSizes(WorldViewportSizes viewportSizes, int windowHeight)
		{
			return new List<WorldViewport> { WorldViewport.Close, WorldViewport.Medium, WorldViewport.Far, WorldViewport.Extended };
		}

		public static void ApplyBattlefieldCameraSelection(
			GraphicSettings gs, WorldViewport selection, Action applyViewport, Action saveSettings)
		{
			gs.ViewportDistance = selection;
			applyViewport();
			saveSettings();
		}

		public static void ShowBattlefieldCameraDropdown(
			ModData modData, DropDownButtonWidget dropdown, WorldViewportSizes viewportSizes,
			GraphicSettings gs, Action applyViewport)
		{
			ScrollItemWidget SetupItem(WorldViewport o, ScrollItemWidget itemTemplate)
			{
				var item = ScrollItemWidget.Setup(itemTemplate,
					() => gs.ViewportDistance == o,
					() => ApplyBattlefieldCameraSelection(gs, o, applyViewport, Game.Settings.Save));

				var label = GetViewportSizeName(modData, o);
				item.Get<LabelWidget>("LABEL").GetText = () => label;
				return item;
			}

			var validSizes = GetAvailableViewportSizes(viewportSizes, Game.Renderer.NativeResolution.Height);

			dropdown.ShowDropDown("LABEL_DROPDOWN_TEMPLATE", 500, validSizes, SetupItem);
		}

		static void RecalculateWidgetLayout(Widget w, bool insideScrollPanel = false)
		{
			// HACK: Recalculate the widget bounds to fit within the new effective window bounds
			// This is fragile, and only works when called when Settings is opened via the main menu.

			// HACK: Skip children badges container on the main menu and settings tab container
			// These have a fixed size, with calculated size and children positions that break if we adjust them here
			if (w.Id == "BADGES_CONTAINER" || w.Id == "SETTINGS_TAB_CONTAINER")
				return;

			var parentBounds = w.Parent == null
				? new WidgetBounds(0, 0, Game.Renderer.Resolution.Width, Game.Renderer.Resolution.Height)
				: w.Parent.Bounds;

			var substitutions = new Dictionary<string, int>
			{
				{ "WINDOW_WIDTH", Game.Renderer.Resolution.Width },
				{ "WINDOW_HEIGHT", Game.Renderer.Resolution.Height },
				{ "PARENT_WIDTH", parentBounds.Width },
				{ "PARENT_HEIGHT", parentBounds.Height }
			};

			var readOnlySubstitutions = new ReadOnlyDictionary<string, int>(substitutions);
			var width = w.Width?.Evaluate(readOnlySubstitutions) ?? 0;
			var height = w.Height?.Evaluate(readOnlySubstitutions) ?? 0;

			substitutions.Add("WIDTH", width);
			substitutions.Add("HEIGHT", height);

			if (insideScrollPanel)
				w.Bounds = new WidgetBounds(w.Bounds.X, w.Bounds.Y, width, w.Bounds.Height);
			else
				w.Bounds = new WidgetBounds(
					w.X?.Evaluate(readOnlySubstitutions) ?? 0,
					w.Y?.Evaluate(readOnlySubstitutions) ?? 0,
					width,
					height);

			foreach (var c in w.Children)
				RecalculateWidgetLayout(c, insideScrollPanel || w is ScrollPanelWidget);
		}

		public static void ShowUIScaleDropdown(DropDownButtonWidget dropdown, GraphicSettings gs)
		{
			ScrollItemWidget SetupItem(float o, ScrollItemWidget itemTemplate)
			{
				var item = ScrollItemWidget.Setup(itemTemplate,
					() => gs.UIScale == o,
					() =>
					{
						Game.RunAfterTick(() =>
						{
							var oldScale = gs.UIScale;
							gs.UIScale = o;

							Game.Renderer.SetUIScale(o);
							RecalculateWidgetLayout(Ui.Root);
							Viewport.LastMousePos = (Viewport.LastMousePos.ToFloat2() * oldScale / gs.UIScale).ToInt2();
						});
					});

				var label = $"{(int)(100 * o)}%";
				item.Get<LabelWidget>("LABEL").GetText = () => label;
				return item;
			}

			var viewportSizes = Game.ModData.Manifest.Get<WorldViewportSizes>();
			var maxScales = new float2(Game.Renderer.NativeResolution) / new float2(viewportSizes.MinEffectiveResolution);
			var maxScale = Math.Min(maxScales.X, maxScales.Y);

			var validScales = new[] { 1f, 1.25f, 1.5f, 1.75f, 2f }.Where(x => x <= maxScale);
			dropdown.ShowDropDown("LABEL_DROPDOWN_TEMPLATE", 500, validScales, SetupItem);
		}
	}
}
