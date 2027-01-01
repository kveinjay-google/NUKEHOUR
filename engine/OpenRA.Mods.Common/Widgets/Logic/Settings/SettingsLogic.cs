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
using System.Runtime.CompilerServices;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public class SettingsLogic : ChromeLogic
	{
		static readonly ConditionalWeakTable<LabelWidget, Func<string>> UnwrappedLabelText = new();
		[FluentReference]
		const string SettingsSaveTitle = "dialog-settings-save.title";

		[FluentReference]
		const string SettingsSavePrompt = "dialog-settings-save.prompt";

		[FluentReference]
		const string SettingsSaveCancel = "dialog-settings-save.cancel";

		[FluentReference]
		const string RestartTitle = "dialog-settings-restart.title";

		[FluentReference]
		const string RestartPrompt = "dialog-settings-restart.prompt";

		[FluentReference]
		const string RestartAccept = "dialog-settings-restart.confirm";

		[FluentReference]
		const string RestartCancel = "dialog-settings-restart.cancel";

		[FluentReference("panel")]
		const string ResetTitle = "dialog-settings-reset.title";

		[FluentReference]
		const string ResetPrompt = "dialog-settings-reset.prompt";

		[FluentReference]
		const string ResetAccept = "dialog-settings-reset.confirm";

		[FluentReference]
		const string ResetCancel = "dialog-settings-reset.cancel";

		readonly Dictionary<string, Func<bool>> leavePanelActions = new();
		readonly Dictionary<string, Action> resetPanelActions = new();

		readonly Widget panelContainer, tabContainer;
		readonly ButtonWidget tabTemplate;
		readonly int2 buttonStride;
		readonly List<ButtonWidget> buttons = new();
		readonly Dictionary<string, string> panels = new();
		readonly Dictionary<Widget, WidgetBounds> iosOriginalBounds = new();
		readonly Dictionary<ScrollPanelWidget, (int TopBottom, int Item, int Scrollbar, ScrollBar Position)> iosOriginalScrollMetrics = new();
		readonly Dictionary<Widget, bool> settingsSectionVisibility = new();
		readonly Widget settingsWidget;
		readonly ContainerWidget panelTemplate;
		readonly LabelWidget contextLabel;
		readonly ContainerWidget console;
		MenuThemeMode lastTheme;
		Size lastViewportSize;
		Size lastIosNativePointSize;
		Rectangle lastIosSafeBounds;
		string activePanel;

		bool needsRestart = false;

		static SettingsLogic() { }

		[ObjectCreator.UseCtor]
		public SettingsLogic(Widget widget, Action onExit, WorldRenderer worldRenderer, Dictionary<string, MiniYaml> logicArgs, ModData modData)
		{
			settingsWidget = widget;
			contextLabel = widget.GetOrNull<LabelWidget>("SETTINGS_LABEL_CONTEXT");
			if (modData.Manifest.Id == "ra2")
			{
				// Keep decoration behind the original bound controls, even after a live theme change.
				console = new ContainerWidget { Id = "SETTINGS_CONSOLE" };
				widget.AddChild(console);
				widget.Children.Remove(console);
				widget.Children.Insert(0, console);
				console.AddChild(new SovietMenuRail { Id = "SETTINGS_RAIL" });
				console.AddChild(new ImageWidget { Id = "SETTINGS_BRAND" });
				console.AddChild(new BackgroundWidget { Id = "SETTINGS_NAVIGATION", Background = "soviet-console-panel" });
				if (contextLabel != null)
				{
					contextLabel.GetText = () => "O P T I O N S";
					contextLabel.Align = TextAlign.Left;
					contextLabel.Shadow = false;
				}
			}

			panelContainer = widget.Get("PANEL_CONTAINER");
			panelTemplate = panelContainer.Get<ContainerWidget>("PANEL_TEMPLATE");
			panelContainer.RemoveChild(panelTemplate);

			tabContainer = widget.Get("SETTINGS_TAB_CONTAINER");
			tabTemplate = tabContainer.Get<ButtonWidget>("BUTTON_TEMPLATE");
			tabContainer.RemoveChild(tabTemplate);

			if (logicArgs.TryGetValue("ButtonStride", out var buttonStrideNode))
				buttonStride = FieldLoader.GetValue<int2>("ButtonStride", buttonStrideNode.Value);

			if (logicArgs.TryGetValue("Panels", out var settingsPanels))
			{
				panels = settingsPanels.ToDictionary(kv => kv.Value);

				foreach (var panel in panels)
				{
					var container = panelTemplate.Clone() as ContainerWidget;
					container.Id = panel.Key;
					panelContainer.AddChild(container);

					Game.LoadWidget(worldRenderer.World, panel.Key, container, new WidgetArgs()
					{
						{ "registerPanel", (Action<string, string, Func<Widget, Func<bool>>, Func<Widget, Action>>)RegisterSettingsPanel },
						{ "panelID", panel.Key },
						{ "label", panel.Value }
					});
					ApplySettingsVisualStyle(container);
				}
			}

			CaptureIosOriginalLayout(widget);
			iosOriginalBounds.Add(panelTemplate, panelTemplate.Bounds);
			if (TouchLayoutFor(Game.Renderer.Resolution).Enabled)
			{
				ApplyIosLayout();
			}
			else
			{
				foreach (var panel in panels.Keys)
					ApplyPlatformVisibility(panelContainer.Get(panel), false);
				ApplyDesktopLayout();
			}

			widget.Get<ButtonWidget>("BACK_BUTTON").OnClick = () =>
			{
				needsRestart |= leavePanelActions[activePanel]();
				var current = Game.Settings;
				current.Save();

				void CloseAndExit() { Ui.CloseWindow(); onExit(); }
				if (needsRestart)
				{
					void NoRestart() => ConfirmationDialogs.ButtonPrompt(modData,
						title: SettingsSaveTitle,
						text: SettingsSavePrompt,
						onCancel: CloseAndExit,
						cancelText: SettingsSaveCancel);

					if (!Game.ExternalMods.TryGetValue(ExternalMod.MakeKey(Game.ModData.Manifest), out var external))
					{
						NoRestart();
						return;
					}

					ConfirmationDialogs.ButtonPrompt(modData,
						title: RestartTitle,
						text: RestartPrompt,
						onConfirm: () => Game.SwitchToExternalMod(external, null, NoRestart),
						confirmText: RestartAccept,
						onCancel: CloseAndExit,
						cancelText: RestartCancel);
				}
				else
					CloseAndExit();
			};

			widget.Get<ButtonWidget>("RESET_BUTTON").OnClick = () =>
			{
				void Reset()
				{
					resetPanelActions[activePanel]();
					Game.Settings.Save();
				}

				ConfirmationDialogs.ButtonPrompt(modData,
					title: ResetTitle,
					text: ResetPrompt,
					titleArguments: new object[] { "panel", FluentProvider.GetMessage(panels[activePanel]) },
					onConfirm: Reset,
					confirmText: ResetAccept,
					onCancel: () => { },
					cancelText: ResetCancel);
			};
		}

		static void ApplySettingsVisualStyle(Widget root)
		{
			foreach (var widget in DescendantsAndSelf(root))
			{
				if (widget is CheckboxWidget checkbox)
				{
					checkbox.Background = "settings-v2-checkbox";
					checkbox.VisualHeight = 0;
				}
				else if (widget is DropDownButtonWidget dropdown)
				{
					dropdown.Background = "settings-form-field";
					dropdown.VisualHeight = 0;
					dropdown.ShowSeparator = false;
					dropdown.TruncateLabel = true;
				}
				else if (widget is ButtonWidget button)
				{
					button.Background = "settings-v2-control";
					button.VisualHeight = 0;
					button.TruncateLabel = true;
				}
				else if (widget is TextFieldWidget textField)
					textField.Background = "settings-form-field";
				else if (widget is HotkeyEntryWidget hotkeyEntry)
					hotkeyEntry.Background = "settings-form-field";
				else if (widget is SliderWidget slider)
				{
					slider.Track = "settings-v2-slider-track";
					slider.FillTrack = "settings-approved-slider-fill";
					slider.Ticks = 0;
					slider.Thumb = "cc-mp-slider-thumb";
					slider.ThumbWidth = 16;
					slider.ThumbHeight = 28;
					slider.TouchBackground = "settings-v2-control";
				}
				else if (widget is ScrollPanelWidget scrollPanel)
				{
					scrollPanel.Background = null;
					scrollPanel.ScrollBarBackground = "settings-v2-scrollpanel";
					scrollPanel.Button = "cc-mp-control";
				}
			}
		}

		void CaptureIosOriginalLayout(Widget widget)
		{
			iosOriginalBounds.Add(widget, widget.Bounds);
			if (widget.Id?.EndsWith("SECTION_HEADER", StringComparison.Ordinal) == true || widget.Id?.Contains("SPACER", StringComparison.Ordinal) == true)
				settingsSectionVisibility[widget] = widget.Visible;
			if (widget is ScrollPanelWidget scrollPanel)
				iosOriginalScrollMetrics.Add(scrollPanel,
					(scrollPanel.TopBottomSpacing, scrollPanel.ItemSpacing, scrollPanel.ScrollbarWidth, scrollPanel.ScrollBar));

			foreach (var child in widget.Children)
				CaptureIosOriginalLayout(child);
		}

		void RestoreIosOriginalLayout()
		{
			foreach (var entry in settingsSectionVisibility)
				entry.Key.Visible = entry.Value;
			foreach (var entry in iosOriginalBounds)
				entry.Key.Bounds = entry.Value;

			foreach (var entry in iosOriginalScrollMetrics)
			{
				entry.Key.TopBottomSpacing = entry.Value.TopBottom;
				entry.Key.ItemSpacing = entry.Value.Item;
				entry.Key.ScrollbarWidth = entry.Value.Scrollbar;
				entry.Key.ScrollBar = entry.Value.Position;
			}
		}

		internal readonly struct ConsoleSettingsLayout
		{
			public readonly WidgetBounds Navigation, Rail, Brand, Title;

			public ConsoleSettingsLayout(Rectangle window, Rectangle safe, Rectangle tabs, Rectangle content, int gap)
			{
				// Use one line on a phone, preserving all six category hit targets and the full scroll area.
				var left = Math.Max(safe.Left, tabs.Left);
				var right = Math.Min(safe.Right, content.Right);
				var pad = Math.Max(0, Math.Min(gap, (content.Left - tabs.Right) / 2));
				var top = Math.Max(safe.Top, tabs.Top - pad);
				Navigation = new WidgetBounds(tabs.X - pad, top, tabs.Width + 2 * pad, tabs.Bottom + pad - top);
				var available = Math.Max(1, top - safe.Top - 2 * gap);
				var compact = available < Math.Max(76, 10 * gap);
				var height = compact ? available : (available - gap) / 2;
				Brand = new WidgetBounds(left, safe.Top + gap, (right - left) / 5, height);
				Rail = new WidgetBounds(0, 0, window.Width, Brand.Bottom + gap / 2);
				var x = compact ? Brand.Right + 2 * gap : left;
				Title = new WidgetBounds(x, compact ? Brand.Top : Brand.Bottom + gap, Math.Max(1, right - x), height);
			}
		}

		void ApplySettingsChrome(Rectangle window, Rectangle safe, Rectangle tabs, Rectangle content, int gap)
		{
			lastTheme = Game.Settings.Game.MenuTheme;
			var soviet = console != null && lastTheme == MenuThemeMode.SovietMetal;
			var title = settingsWidget.Get<LabelWidget>("SETTINGS_LABEL_TITLE");
			title.Visible = soviet;
			if (contextLabel != null)
				contextLabel.Visible = false;

			var contentWell = settingsWidget.GetOrNull<BackgroundWidget>("SETTINGS_CONTENT_WELL");
			if (contentWell != null)
			{
				contentWell.Bounds = RelativeTo(content, window);
				contentWell.Visible = soviet;
				if (soviet)
					contentWell.Background = "soviet-console-panel";
			}

			if (console == null)
				return;

			console.Visible = soviet;
			var reset = settingsWidget.Get<ButtonWidget>("RESET_BUTTON");
			var back = settingsWidget.Get<ButtonWidget>("BACK_BUTTON");
			reset.Background = soviet ? "soviet-console-control" : tabTemplate.Background;
			back.Background = soviet ? "soviet-console-primary" : tabTemplate.Background;
			foreach (var button in buttons.Append(reset).Append(back))
			{
				if (button != reset && button != back)
					button.Background = soviet ? "soviet-console-card" : tabTemplate.Background;
				button.Shadow = !soviet && tabTemplate.Shadow;
				button.TruncateLabel = soviet || tabTemplate.TruncateLabel;
				button.Font = "SettingsBold";
				if (!soviet)
					continue;

				var text = button.GetText();
				if (button.Bounds.Height >= 48 && Game.Renderer.Fonts["BigBold"].Measure(text).X <= button.Bounds.Width - 24)
					button.Font = "BigBold";
				else if (Game.Renderer.Fonts["SettingsBold"].Measure(text).X > button.Bounds.Width - 16)
					button.Font = "Bold";
			}

			if (!soviet)
				return;

			var layout = new ConsoleSettingsLayout(window, safe, tabs, content, gap);
			console.Bounds = ToWidgetBounds(window);
			console.Get("SETTINGS_RAIL").Bounds = layout.Rail;
			console.Get("SETTINGS_NAVIGATION").Bounds = layout.Navigation;
			SovietMenuRail.PlaceBrand(console.Get<ImageWidget>("SETTINGS_BRAND"), layout.Brand);
			title.Shadow = false;
			SovietMenuRail.PlaceTitle(title, contextLabel, layout.Title, gap);
		}

		void ApplyIosLayout()
		{
			RestoreIosOriginalLayout();

			var viewport = Game.Renderer.Resolution;
			lastViewportSize = viewport;
			var snapshot = Platform.IsIOS ? IosScreenMetrics.SnapshotFor(viewport) : default;
			var layout = Platform.IsIOS ?
				IosSettingsLayout.ForSnapshot(true, snapshot, Game.Settings.Game.MenuTheme, compactSidebar: System.OperatingSystem.IsAndroid()) :
				IosSettingsLayout.ForPreview(Environment.GetEnvironmentVariable("NUKEHOUR_SETTINGS_PREVIEW"), viewport, Game.Settings.Game.MenuTheme);
			lastIosNativePointSize = snapshot.NativePointSize;
			lastIosSafeBounds = snapshot.SafeBounds;
			settingsWidget.Bounds = ToWidgetBounds(layout.Window);

			tabContainer.Bounds = RelativeTo(layout.Tabs, layout.Window);
			tabTemplate.Font = "IosBold";
			for (var i = 0; i < buttons.Count; i++)
			{
				buttons[i].Bounds = RelativeTo(layout.TabBounds(i), layout.Tabs);
				buttons[i].Font = "SettingsBold";
			}

			panelContainer.Bounds = new WidgetBounds(0, 0, layout.Window.Width, layout.Window.Height);
			foreach (var panel in panels.Keys)
			{
				var panelWidget = panelContainer.Get(panel);
				panelWidget.Bounds = RelativeTo(layout.ContentBody, layout.Window);
				foreach (var content in panelWidget.Children.Where(c => c.Id == panel))
					content.Bounds = new WidgetBounds(0, 0, panelWidget.Bounds.Width, panelWidget.Bounds.Height);
				ApplyIosPanelContent(panelWidget, layout);
			}

			panelTemplate.Bounds = RelativeTo(layout.ContentBody, layout.Window);

			var reset = settingsWidget.Get<ButtonWidget>("RESET_BUTTON");
			reset.Bounds = RelativeTo(layout.Reset, layout.Window);
			reset.Font = "SettingsBold";

			var back = settingsWidget.Get<ButtonWidget>("BACK_BUTTON");
			back.Bounds = RelativeTo(layout.Back, layout.Window);
			back.Font = "SettingsBold";
			ApplySettingsChrome(layout.Window, layout.SafeBounds, layout.Tabs, layout.Content, layout.Scale(layout.IsPhone ? 5 : 10));
		}

		static IosSettingsLayout TouchLayoutFor(Size viewport) => Platform.IsIOS ?
			IosSettingsLayout.ForSnapshot(true, IosScreenMetrics.SnapshotFor(viewport), Game.Settings.Game.MenuTheme, compactSidebar: System.OperatingSystem.IsAndroid()) :
			IosSettingsLayout.ForPreview(Environment.GetEnvironmentVariable("NUKEHOUR_SETTINGS_PREVIEW"), viewport, Game.Settings.Game.MenuTheme);

		void ApplyDesktopLayout()
		{
			RestoreIosOriginalLayout();
			lastViewportSize = Game.Renderer.Resolution;
			var layout = DesktopSettingsLayout.ForViewport(lastViewportSize, Game.Settings.Game.MenuTheme);
			settingsWidget.Bounds = ToWidgetBounds(layout.Window);
			panelContainer.Bounds = new WidgetBounds(0, 0, layout.Window.Width, layout.Window.Height);
			panelTemplate.Bounds = ToWidgetBounds(layout.ContentBody);
			tabContainer.Bounds = ToWidgetBounds(layout.Tabs);
			for (var i = 0; i < buttons.Count; i++)
			{
				buttons[i].Bounds = RelativeTo(layout.TabBounds(i, buttons.Count), layout.Tabs);
				buttons[i].Font = "SettingsBold";
			}
			SetBounds(settingsWidget.Get<ButtonWidget>("RESET_BUTTON"), layout.Reset);
			SetBounds(settingsWidget.Get<ButtonWidget>("BACK_BUTTON"), layout.Back);
			ApplySettingsChrome(layout.Window, layout.Window, layout.Tabs, layout.Content, 10);

			foreach (var panelId in panels.Keys)
			{
				var panel = panelContainer.Get(panelId);
				panel.Bounds = ToWidgetBounds(layout.ContentBody);
				foreach (var content in panel.Children.Where(c => c.Id == panelId))
					content.Bounds = new WidgetBounds(0, 0, panel.Bounds.Width, panel.Bounds.Height);
				foreach (var widget in DescendantsAndSelf(panel)) ApplyDesktopFont(widget);
				if (panelId == "HOTKEYS_PANEL") ApplyDesktopHotkeyPanel(panel);
				var scroll = panel.GetOrNull<ScrollPanelWidget>("SETTINGS_SCROLLPANEL");
				if (scroll == null) continue;
				scroll.Bounds = new WidgetBounds(0, 0, panel.Bounds.Width, panel.Bounds.Height);
				scroll.TopBottomSpacing = 8;
				scroll.ItemSpacing = 8;
				if (panelId != "AI_PANEL")
				{
					scroll.Layout = new ApprovedSettingsFormLayout(scroll, panelId, 40, 10, "SettingsRegular");
					scroll.Layout.AdjustChildren();
					continue;
				}
				DesktopAiSettingsLayout.Apply(scroll);
				continue;

			}
		}

		static void ApplyDesktopHotkeyPanel(Widget panel)
		{
			var width = panel.Bounds.Width;
			const int Gap = 8;
			var filterWidth = SettingsLabelWidth(panel, "FILTER_INPUT_LABEL", "SettingsBold", 90, Gap);
			var contextWidth = SettingsLabelWidth(panel, "CONTEXT_DROPDOWN_LABEL", "SettingsBold", 90, Gap);
			var fieldWidth = Math.Max(80, (width - filterWidth - contextWidth - 3 * Gap) / 2);
			SetBounds(panel.GetOrNull("FILTER_INPUT_LABEL"), new Rectangle(0, 0, filterWidth, 36));
			SetBounds(panel.GetOrNull("FILTER_INPUT"), new Rectangle(filterWidth + Gap, 0, fieldWidth, 36));
			SetBounds(panel.GetOrNull("CONTEXT_DROPDOWN_LABEL"), new Rectangle(width - fieldWidth - contextWidth - Gap, 0, contextWidth, 36));
			SetBounds(panel.GetOrNull("CONTEXT_DROPDOWN"), new Rectangle(width - fieldWidth, 0, fieldWidth, 36));
			var footer = new Rectangle(0, panel.Bounds.Height - 76, width, 76);
			var listBounds = new Rectangle(0, 48, width, Math.Max(1, footer.Top - 60));
			var list = panel.Get<ScrollPanelWidget>("HOTKEY_LIST");
			SetBounds(list, listBounds);
			LayoutIosHotkeyEmptyList(panel.GetOrNull("HOTKEY_EMPTY_LIST"), listBounds);
			SetBounds(panel.GetOrNull("HOTKEY_REMAP_BGND"), footer);
			SetBounds(panel.GetOrNull("HOTKEY_REMAP_DIALOG"), new Rectangle(0, 0, footer.Width, footer.Height));
			ApplyIosHotkeyFooter(panel, footer, IosSettingsLayout.ForPlatform(false));
			LayoutDesktopHotkeyList(list);
		}


		static void ApplyDesktopFont(Widget widget)
		{
			if (widget is DropDownButtonWidget dropdown)
				dropdown.PreparePanel = popup => PrepareSettingsDropDownPanel(popup, IosSettingsLayout.ForPlatform(false));

			if (widget is LabelWidget label)
				label.Font = label.Font != null && label.Font.Contains("Bold", StringComparison.Ordinal) ? "SettingsBold" : "SettingsRegular";
			else if (widget is ButtonWidget button)
				button.Font = "SettingsBold";
			else if (widget is TextFieldWidget textField)
				textField.Font = "SettingsRegular";
			else if (widget is HotkeyEntryWidget hotkeyEntry)
				hotkeyEntry.Font = "SettingsRegular";
		}

		static void PrepareSectionHeader(Widget section, string font, int inset)
		{
			var label = section.GetOrNull<LabelWidget>("LABEL");
			if (label == null)
				return;
			label.Align = TextAlign.Left;
			label.Font = font;
			label.Bounds = new WidgetBounds(inset, 0, Math.Max(1, section.Bounds.Width - 2 * inset), section.Bounds.Height);
		}

		void ApplyIosPanelContent(Widget panel, IosSettingsLayout layout)
		{
			ApplyIosVisibility(panel);

			var settingsScrollPanel = panel.GetOrNull<ScrollPanelWidget>("SETTINGS_SCROLLPANEL");
			if (settingsScrollPanel != null)
				ApplyIosSettingsScrollPanel(panel, settingsScrollPanel, layout);

			if (panel.Id == "HOTKEYS_PANEL")
				ApplyIosHotkeyPanel(panel, layout);

			ConfigureIosTouchWidgets(panel, layout);
		}

		static void ConfigureIosTouchWidgets(Widget widget, IosSettingsLayout layout)
		{
			if (widget is CheckboxWidget check && layout.IsPhone && !layout.CompactSidebar)
			{
				check.LabelOnLeft = LobbyPosterArt.SovietConsole && check.Background == "settings-v2-checkbox";
				if (check.LabelOnLeft)
				{
					var slot = Math.Min(layout.Scale(52), check.Bounds.Width / 3);
					check.LabelWidth = Math.Max(1, check.Bounds.Width - slot);
					if (Game.Renderer != null)
					{
						var font = Game.Renderer.Fonts[check.Font];
						var text = WrapSettingsText(check.GetText(), Math.Max(1, check.LabelWidth - 8), value => font.Measure(value).X);
						check.WrapLabel = font.Measure(text).Y <= check.Bounds.Height;
					}
				}
			}
			if (widget is DropDownButtonWidget dropdown)
			{
				dropdown.PreparePanel = popup => PrepareSettingsDropDownPanel(popup, layout);
				dropdown.GetPopupSafeBounds = () => layout.SafeBounds;
			}

			if (widget is SliderWidget slider)
			{
				slider.TouchStep = IosTouchWidgetPolicy.StepForRange(
					slider.MinimumValue, slider.MaximumValue, slider.Ticks);
				slider.UseTouchStepControls = layout.IsPhone && !layout.CompactSidebar;
				slider.TouchFont = "IosBold";
			}
			else if (widget is ScrollPanelWidget scrollPanel)
			{
				scrollPanel.EnableContentDragging = true;
				scrollPanel.ContentDragThreshold = IosTouchWidgetPolicy.ContentDragThreshold(layout.LogicalPerPoint);
			}

			foreach (var child in widget.Children)
				ConfigureIosTouchWidgets(child, layout);
		}

		static void PrepareSettingsDropDownPanel(Widget widget, IosSettingsLayout layout)
		{
			if (widget is not ScrollPanelWidget panel)
				return;

			var rowHeight = layout.Enabled ? layout.MinimumTarget : 32;
			var inset = layout.Enabled ? layout.Scale(8) : 8;
			var font = layout.Enabled && !layout.CompactSidebar ? "IosRegular" : "SettingsRegular";
			panel.Background = "settings-form-field";
			panel.ScrollBarBackground = "settings-v2-scrollpanel";
			panel.Button = "cc-mp-control";
			panel.ScrollBar = layout.Enabled && layout.IsPhone ? ScrollBar.Hidden : ScrollBar.Right;
			panel.ScrollbarWidth = layout.Enabled ? layout.SettingsScrollbarWidth : 24;
			panel.TopBottomSpacing = 3;
			panel.ItemSpacing = 0;
			panel.EnableContentDragging = layout.Enabled;
			if (layout.Enabled)
			{
				panel.ContentDragThreshold = IosTouchWidgetPolicy.ContentDragThreshold(layout.LogicalPerPoint);
				panel.Bounds.Width = Math.Min(panel.Bounds.Width, layout.SafeBounds.Width);
			}

			foreach (var item in panel.Children.OfType<ScrollItemWidget>())
			{
				item.SetBackground("settings-form-field");
				item.Font = font;
				item.Bounds.X = 3;
				item.Bounds.Width = Math.Max(1, panel.Bounds.Width - panel.ScrollbarWidth - 6);
				item.Bounds.Height = Math.Max(rowHeight, item.Bounds.Height);
				foreach (var label in item.Children.OfType<LabelWidget>())
				{
					label.Font = font;
					label.Bounds = new WidgetBounds(inset, 0, Math.Max(1, item.Bounds.Width - 2 * inset), item.Bounds.Height);
				}
			}

			panel.Layout.AdjustChildren();
			panel.Bounds.Height = Math.Min(panel.ContentHeight, Math.Max(panel.Bounds.Height, 3 * rowHeight + 6));
		}

		static void ApplyIosVisibility(Widget panel) => ApplyPlatformVisibility(panel, true);

		static void ApplyPlatformVisibility(Widget panel, bool isIos)
		{
			foreach (var widget in DescendantsAndSelf(panel))
			{
				if (IosSettingsVisibilityPolicy.ShouldShowContainer(isIos, widget.Id))
					continue;

				widget.Visible = false;
				widget.IsVisible = () => false;
			}

			var scrollPanel = panel.GetOrNull<ScrollPanelWidget>("SETTINGS_SCROLLPANEL");
			if (scrollPanel == null)
				return;

			foreach (var row in scrollPanel.Children)
			{
				if (IosSettingsVisibilityPolicy.ShouldCollapseRow(isIos, row.Id))
				{
					row.Visible = false;
					row.IsVisible = () => false;
					continue;
				}

				// AI rows own their dynamic visibility, including read-only parameter summaries.
				if (row.Id?.StartsWith("AI_", StringComparison.Ordinal) == true)
					continue;

				var columns = row.Children.Where(ContainsTouchTarget).ToArray();
				if (columns.Length == 0 || columns.Any(column => column.IsVisible()))
					continue;

				row.Visible = false;
				row.IsVisible = () => false;
			}

			scrollPanel.Layout.AdjustChildren();
		}

		static IEnumerable<Widget> DescendantsAndSelf(Widget widget)
		{
			yield return widget;
			foreach (var child in widget.Children)
				foreach (var descendant in DescendantsAndSelf(child))
					yield return descendant;
		}

		void ApplyIosSettingsScrollPanel(Widget panel, ScrollPanelWidget scrollPanel, IosSettingsLayout layout)
		{
			if (layout.IsPhone && panel.Id == "DISPLAY_PANEL")
			{
				var profileHeader = scrollPanel.Children.FindIndex(c => c.Id == "PROFILE_SECTION_HEADER");
				var displayHeader = scrollPanel.Children.FindIndex(c => c.Id == "DISPLAY_SECTION_HEADER");
				if (profileHeader >= 0 && displayHeader > profileHeader)
				{
					var profile = scrollPanel.Children.GetRange(profileHeader, displayHeader - profileHeader);
					scrollPanel.Children.RemoveRange(profileHeader, profile.Count);
					scrollPanel.Children.AddRange(profile);
				}
			}
			var sourceScrollPanel = OriginalBounds(scrollPanel);
			var originalScrollbarWidth = iosOriginalScrollMetrics.TryGetValue(scrollPanel, out var originalMetrics) ?
				originalMetrics.Scrollbar : scrollPanel.ScrollbarWidth;
			var horizontalScale = layout.ScrollContentHorizontalScale(
				sourceScrollPanel.Width, originalScrollbarWidth, panel.Bounds.Width);
			scrollPanel.Bounds = new WidgetBounds(0, 0, panel.Bounds.Width, panel.Bounds.Height);
			scrollPanel.ScrollbarWidth = layout.SettingsScrollbarWidth;
			scrollPanel.ScrollBar = layout.IsPhone ? ScrollBar.Hidden : originalMetrics.Position;
			scrollPanel.TopBottomSpacing = layout.Scale(4);
			scrollPanel.ItemSpacing = layout.Scale(6);
			if (layout.CompactSidebar)
			{
				if (panel.Id == "AI_PANEL") DesktopAiSettingsLayout.Configure(scrollPanel, layout.MinimumTarget, "SettingsRegular", compactMetadata: true);
				else
				{
					scrollPanel.Layout = new ApprovedSettingsFormLayout(scrollPanel, panel.Id, layout.MinimumTarget, layout.Scale(6), "SettingsRegular", compactColumns: true);
					scrollPanel.Layout.AdjustChildren();
				}
				return;
			}
			if (!layout.IsPhone)
			{
				if (panel.Id == "AI_PANEL") DesktopAiSettingsLayout.Configure(scrollPanel, layout.MinimumTarget, "SettingsRegular", touchControls: true);
				else
				{
					scrollPanel.Layout = new ApprovedSettingsFormLayout(scrollPanel, panel.Id, layout.Scale(40), layout.Scale(8), "SettingsRegular");
					scrollPanel.Layout.AdjustChildren();
				}
				return;
			}
			if (layout.IsPhone && panel.Id == "DISPLAY_PANEL")
			{
				scrollPanel.Layout = new ApprovedSettingsFormLayout(scrollPanel, panel.Id, layout.MinimumTarget, layout.Scale(8), "IosRegular");
				scrollPanel.Layout.AdjustChildren();
				return;
			}
			if (layout.IsPhone && panel.Id == "INPUT_PANEL")
			{
				MobileInputSettingsLayout.Apply(scrollPanel, layout);
				return;
			}
			if (layout.IsPhone && panel.Id == "AI_PANEL")
			{
				MobileAiSettingsLayout.Apply(scrollPanel, layout);
				return;
			}
			if (layout.IsPhone && panel.Id == "AUDIO_PANEL")
			{
				MobileAudioSettingsLayout.Apply(scrollPanel, layout);
				return;
			}

			if (layout.IsPhone && panel.Id == "ADVANCED_PANEL")
			{
				ApplyPhoneAdvancedSettings(scrollPanel, layout);
				return;
			}

			foreach (var item in scrollPanel.Children)
			{
				var source = OriginalBounds(item);
				if (source.Height <= 0 || (layout.IsPhone && item.Id?.Contains("SPACER", StringComparison.Ordinal) == true))
				{
					item.Bounds = new WidgetBounds(
						ScaleHorizontal(source.X, horizontalScale), source.Y,
						ScaleHorizontal(source.Width, horizontalScale), layout.Scale(8));
					continue;
				}

				var minimumTouchHeight = MinimumOriginalTouchHeight(item);
				var isSectionHeader = item.Id != null && item.Id.EndsWith("SECTION_HEADER", StringComparison.Ordinal);
				var verticalScale = layout.RowVerticalScale(source.Height, minimumTouchHeight, isSectionHeader);
				ScaleWidgetTreeFromOriginal(item, layout, horizontalScale, verticalScale, false);
				ReflowIosVisibleColumns(item, layout);
				if (layout.IsPhone && item.Children.Any(IsTouchTarget))
					CompactPhoneSettingColumn(item, layout);
				if (isSectionHeader)
					PrepareSectionHeader(item, "IosBold", layout.Scale(10));
			}

			if (!layout.IsPhone && (scrollPanel.Layout is PhoneSettingsRowsLayout || MobileAiSettingsLayout.IsApplied(scrollPanel) || DesktopAiSettingsLayout.IsApplied(scrollPanel)))
				scrollPanel.Layout = new ListLayout(scrollPanel);
			scrollPanel.Layout.AdjustChildren();
			if (layout.IsPhone) PackPhoneSingleRows(scrollPanel, layout);
		}

		static void ApplyPhoneAdvancedSettings(ScrollPanelWidget scroll, IosSettingsLayout layout)
		{
			var inset = layout.Scale(10);
			var width = Math.Max(1, scroll.Bounds.Width - 2 * inset);
			var y = scroll.TopBottomSpacing;
			foreach (var row in scroll.Children)
			{
				if (row.Id == "SPACER") { row.Bounds.Height = 0; continue; }
				if (!row.IsVisible()) continue;
				var header = row.Id?.EndsWith("SECTION_HEADER", StringComparison.Ordinal) == true;
				var height = header ? layout.SectionHeaderHeight : layout.MinimumTarget;
				row.Bounds = new WidgetBounds(inset, y, width, height);
				foreach (var child in DescendantsAndSelf(row).Skip(1))
				{
					if (child is LabelWidget label)
					{
						label.Font = header ? "IosBold" : "IosRegular";
						label.WordWrap = true;
						label.Align = TextAlign.Left;
						var hint = label.Id?.EndsWith("_HINT", StringComparison.Ordinal) == true;
						var text = WidgetUtils.WrapText(label.GetText(), width, Game.Renderer.Fonts[label.Font]);
						var labelHeight = Math.Max(layout.Scale(24), Game.Renderer.Fonts[label.Font].Measure(text).Y);
						label.Bounds = new WidgetBounds(0, hint ? layout.MinimumTarget + layout.Scale(4) : 0, width, labelHeight);
						height = Math.Max(height, label.Bounds.Bottom);
					}
					else
					{
						child.Bounds = new WidgetBounds(0, 0, width, layout.MinimumTarget);
						if (child is CheckboxWidget check) check.Font = "IosRegular";
						else if (child is ButtonWidget button) button.Font = "IosBold";
					}
				}
				row.Bounds.Height = height;
				y += height + scroll.ItemSpacing;
			}
			scroll.ContentHeight = y + scroll.TopBottomSpacing;
			scroll.Layout = new ListLayout(scroll);
		}

		sealed class PhoneSettingsRowsLayout : ILayout
		{
			readonly ScrollPanelWidget scroll;
			readonly IosSettingsLayout layout;
			readonly ListLayout list;
			public PhoneSettingsRowsLayout(ScrollPanelWidget scroll, IosSettingsLayout layout)
			{
				this.scroll = scroll;
				this.layout = layout;
				list = new ListLayout(scroll);
			}
			public void AdjustChild(Widget child) => list.AdjustChild(child);
			public void AdjustChildren()
			{
				list.AdjustChildren();
				PackPhoneSingleRows(scroll, layout);
			}
		}

		internal static void PackPhoneSingleRows(ScrollPanelWidget scroll, IosSettingsLayout layout)
		{
			scroll.Layout = new PhoneSettingsRowsLayout(scroll, layout);
			var gap = layout.Scale(10);
			var width = scroll.Bounds.Width;
			var y = scroll.TopBottomSpacing;
			Widget pending = null;
			foreach (var row in scroll.Children.Where(c => c.IsVisible()))
			{
				var cells = row.Children.Where(c => c is ContainerWidget && c.IsVisible() && ContainsTouchTarget(c)).ToArray();
				var direct = row.Children.Count(c => c.IsVisible() && IsTouchTarget(c));
				var single = row is ContainerWidget && (direct == 1 || (direct == 0 && cells.Length == 1));
				if (!single)
				{
					if (pending != null) { y += pending.Bounds.Height + gap; pending = null; }
					row.Bounds.Y = y;
					y += row.Bounds.Height + scroll.ItemSpacing;
					continue;
				}

				// Use the same inset and column split as the surrounding multi-control rows.
				var columnBounds = IosSettingsVisibilityPolicy.ColumnBounds(width, 2,
					pending == null ? 0 : 1, layout.Scale(10), gap);
				ResizeColumnHorizontally(row, columnBounds.X, columnBounds.Width);
				var cell = direct == 1 ? row : cells[0];
				if (cell != row) ResizeColumnHorizontally(cell, 0, row.Bounds.Width);
				CompactPhoneSettingColumn(cell, layout);
				row.Bounds.Y = y;
				row.Bounds.Height = cell.Bounds.Height;
				if (pending == null) pending = row;
				else { y += Math.Max(pending.Bounds.Height, row.Bounds.Height) + gap; pending = null; }
			}
			if (pending != null) y += pending.Bounds.Height + gap;
			scroll.ContentHeight = y + scroll.TopBottomSpacing;
		}

		void ScaleWidgetTreeFromOriginal(
			Widget widget, IosSettingsLayout layout, double horizontalScale, double verticalScale, bool scalePosition)
		{
			var bounds = OriginalBounds(widget);
			var transformed = layout.TransformBoundsFromOriginal(
				bounds.ToRectangle(), horizontalScale, verticalScale, scalePosition, IsTouchTarget(widget));
			widget.Bounds = ToWidgetBounds(transformed);
			ApplyIosFont(widget);

			foreach (var child in widget.Children)
				ScaleWidgetTreeFromOriginal(child, layout, horizontalScale, verticalScale, true);
		}

		WidgetBounds OriginalBounds(Widget widget) =>
			iosOriginalBounds.TryGetValue(widget, out var bounds) ? bounds : widget.Bounds;

		int MinimumOriginalTouchHeight(Widget widget)
		{
			if (!widget.IsVisible())
				return 0;

			var minimum = IsTouchTarget(widget) ? OriginalBounds(widget).Height : 0;
			foreach (var child in widget.Children)
			{
				var childMinimum = MinimumOriginalTouchHeight(child);
				if (childMinimum > 0 && (minimum == 0 || childMinimum < minimum))
					minimum = childMinimum;
			}

			return minimum;
		}

		static void ReflowIosVisibleColumns(Widget row, IosSettingsLayout layout)
		{
			var columns = row.Children.Where(column => column is ContainerWidget && column.IsVisible() && ContainsTouchTarget(column)).ToArray();
			if (columns.Length == 0)
				return;

			var inset = layout.Scale(10);
			var gap = layout.Scale(10);
			if (layout.IsPhone)
			{
				const int columnsPerRow = 2;
				var y = 0;
				for (var start = 0; start < columns.Length; start += columnsPerRow)
				{
					var rowCount = Math.Min(columnsPerRow, columns.Length - start);
					var rowHeight = 0;
					for (var i = 0; i < rowCount; i++)
					{
						var column = columns[start + i];
						var target = IosSettingsVisibilityPolicy.ColumnBounds(
							row.Bounds.Width, rowCount, i, inset, gap);
						ResizeColumnHorizontally(column, target.X, target.Width);
						CompactPhoneSettingColumn(column, layout);
						column.Bounds.Y = y;
						column.Bounds.Height = Math.Max(layout.MinimumTarget, VisibleContentHeight(column));
						rowHeight = Math.Max(rowHeight, column.Bounds.Height);
					}

					y += rowHeight + gap;
				}

				row.Bounds.Height = Math.Max(layout.MinimumTarget, y - gap);
				return;
			}

			// Some desktop rows have two stacked controls on the left and a slider on the right.
			// Preserve that grouping on tablets instead of treating each control as a third column.
			if (columns.Length > 2)
				return;

			for (var i = 0; i < columns.Length; i++)
			{
				var target = IosSettingsVisibilityPolicy.ColumnBounds(
					row.Bounds.Width, columns.Length, i, inset, gap);
				ResizeColumnHorizontally(columns[i], target.X, target.Width);
			}
		}

		internal static void CompactPhoneSettingColumn(Widget column, IosSettingsLayout layout)
		{
			var controls = column.Children.Where(c => c.IsVisible() && IsTouchTarget(c)).ToArray();
			var labels = column.Children.OfType<LabelWidget>().Where(c => c.IsVisible()).ToArray();
			if (controls.Length != 1 || labels.Length > 1) return;
			var control = controls[0];
			if (control is CheckboxWidget && labels.Length == 1)
			{
				control.Bounds = new WidgetBounds(0, 0, column.Bounds.Width, layout.MinimumTarget);
				labels[0].Bounds = new WidgetBounds(layout.Scale(8), layout.MinimumTarget,
					column.Bounds.Width - layout.Scale(16), layout.Scale(24));
				labels[0].WordWrap = true;
				var font = Game.Renderer.Fonts[labels[0].Font];
				var wrapped = WidgetUtils.WrapText(labels[0].GetText(), labels[0].Bounds.Width, font);
				labels[0].Bounds.Height = Math.Max(layout.Scale(24), font.Measure(wrapped).Y);
				column.Bounds.Height = labels[0].Bounds.Bottom;
				return;
			}
			var labelWidth = labels.Length == 0 ? 0 : column.Bounds.Width * 42 / 100;
			var inset = labels.Length == 0 ? 0 : layout.Scale(6);
			control.Bounds = new WidgetBounds(labelWidth + inset, 0,
				Math.Max(layout.MinimumTarget, column.Bounds.Width - labelWidth - inset), layout.MinimumTarget);
			if (labels.Length == 1)
			{
				labels[0].Bounds = new WidgetBounds(0, 0, labelWidth, layout.MinimumTarget);
				labels[0].WordWrap = true;
			}
			column.Bounds.Height = layout.MinimumTarget;
			// The color swatch is relative to its resized dropdown, not the old desktop cell.
			var swatch = control.GetOrNull("COLORBLOCK");
			if (swatch != null)
				swatch.Bounds = new WidgetBounds(layout.Scale(5), layout.Scale(6),
					Math.Max(1, control.Bounds.Width - layout.Scale(35)), Math.Max(1, control.Bounds.Height - layout.Scale(12)));
		}

		static int VisibleContentHeight(Widget widget) => Math.Max(widget.Bounds.Height,
			widget.Children.Where(child => child.IsVisible())
				.Select(child => child.Bounds.Y + VisibleContentHeight(child)).DefaultIfEmpty(0).Max());

		static void ResizeColumnHorizontally(Widget column, int x, int width)
		{
			var sourceWidth = Math.Max(1, column.Bounds.Width);
			var scale = width / (double)sourceWidth;
			column.Bounds = new WidgetBounds(x, column.Bounds.Y, width, column.Bounds.Height);
			foreach (var child in column.Children)
				ScaleCurrentHorizontal(child, scale);
		}

		static void ScaleCurrentHorizontal(Widget widget, double scale)
		{
			widget.Bounds = new WidgetBounds(
				ScaleHorizontal(widget.Bounds.X, scale), widget.Bounds.Y,
				ScaleHorizontal(widget.Bounds.Width, scale), widget.Bounds.Height);

			foreach (var child in widget.Children)
				ScaleCurrentHorizontal(child, scale);
		}

		static bool ContainsTouchTarget(Widget widget)
		{
			if (IsTouchTarget(widget))
				return true;

			return widget.Children.Any(ContainsTouchTarget);
		}

		static bool IsTouchTarget(Widget widget) =>
			widget is ButtonWidget || widget is TextFieldWidget || widget is SliderWidget || widget is HotkeyEntryWidget;

		static void ApplyIosFont(Widget widget)
		{
			if (widget is LabelWidget label)
				label.Font = label.Font != null && label.Font.Contains("Bold", StringComparison.Ordinal) ? "IosBold" : "IosRegular";
			else if (widget is ButtonWidget button)
				button.Font = "IosBold";
			else if (widget is TextFieldWidget textField)
				textField.Font = "IosRegular";
			else if (widget is HotkeyEntryWidget hotkeyEntry)
				hotkeyEntry.Font = "IosRegular";
		}

		void ApplyIosHotkeyPanel(Widget panel, IosSettingsLayout layout)
		{
			var header = RelativeRectangle(layout.HotkeyHeader, layout.ContentBody);
			var list = RelativeRectangle(layout.HotkeyList, layout.ContentBody);
			var footer = RelativeRectangle(layout.HotkeyFooter, layout.ContentBody);
			var gap = layout.Scale(4);
			var mouseWidth = layout.CompactSidebar ? layout.Scale(124) : 0;
			if (layout.CompactSidebar) header = new Rectangle(header.X, header.Y, header.Width - mouseWidth - gap, header.Height);
			var filterLabelWidth = SettingsLabelWidth(panel, "FILTER_INPUT_LABEL", layout.IsPhone && !layout.CompactSidebar ? "IosBold" : "SettingsBold", layout.Scale(70), gap);
			var contextLabelWidth = SettingsLabelWidth(panel, "CONTEXT_DROPDOWN_LABEL", layout.IsPhone && !layout.CompactSidebar ? "IosBold" : "SettingsBold", layout.Scale(90), gap);
			var fieldWidth = Math.Max(layout.MinimumTarget,
				(header.Width - filterLabelWidth - contextLabelWidth - 3 * gap) / 2);

			SetBounds(panel.GetOrNull("FILTER_INPUT_LABEL"),
				new Rectangle(header.X, header.Y, filterLabelWidth, header.Height));
			SetBounds(panel.GetOrNull("FILTER_INPUT"),
				new Rectangle(header.X + filterLabelWidth + gap, header.Y, fieldWidth, header.Height));
			var contextLabelX = header.Right - contextLabelWidth - gap - fieldWidth;
			SetBounds(panel.GetOrNull("CONTEXT_DROPDOWN_LABEL"),
				new Rectangle(contextLabelX, header.Y, contextLabelWidth, header.Height));
			SetBounds(panel.GetOrNull("CONTEXT_DROPDOWN"),
				new Rectangle(header.Right - fieldWidth, header.Y, fieldWidth, header.Height));

			var mouseSettings = panel.GetOrNull("MOUSE_SETTINGS");
			if (mouseSettings != null)
			{
				var h = layout.MinimumTarget;
				if (layout.CompactSidebar)
				{
					SetBounds(mouseSettings, new Rectangle(header.Right + gap, header.Y, mouseWidth, h));
					if (mouseSettings is ButtonWidget mouseButton)
						mouseButton.GetText = () => FluentProvider.GetMessage("button-mouse-settings-compact");
				}
				else
				{
					SetBounds(mouseSettings, new Rectangle(list.X, list.Y, list.Width, h));
					list = new Rectangle(list.X, list.Y + h + gap, list.Width, Math.Max(1, list.Height - h - gap));
				}
			}
			var hotkeyList = panel.Get<ScrollPanelWidget>("HOTKEY_LIST");
			hotkeyList.Bounds = ToWidgetBounds(list);
			var originalScrollBar = iosOriginalScrollMetrics.TryGetValue(hotkeyList, out var originalMetrics) ?
				originalMetrics.Position : hotkeyList.ScrollBar;
			hotkeyList.ScrollBar = layout.HotkeyScrollbarVisible ? originalScrollBar : ScrollBar.Hidden;
			hotkeyList.ScrollbarWidth = layout.HotkeyScrollbarWidth;
			hotkeyList.TopBottomSpacing = layout.Scale(4);
			hotkeyList.ItemSpacing = layout.Scale(6);
			LayoutIosHotkeyEmptyList(panel.GetOrNull("HOTKEY_EMPTY_LIST"), list);
			ApplyIosHotkeyListChildren(hotkeyList, layout);

			var remapBackground = panel.GetOrNull("HOTKEY_REMAP_BGND");
			SetBounds(remapBackground, footer);
			SetBounds(panel.GetOrNull("HOTKEY_REMAP_DIALOG"), new Rectangle(0, 0, footer.Width, footer.Height));
			ApplyIosHotkeyFooter(panel, footer, layout);

			foreach (var child in DescendantsAndSelf(panel))
				if (layout.IsPhone && !layout.CompactSidebar) ApplyIosFont(child); else ApplyDesktopFont(child);
		}

		static void LayoutIosHotkeyEmptyList(Widget emptyList, Rectangle bounds)
		{
			if (emptyList == null)
				return;

			SetBounds(emptyList, bounds);
			SetBounds(emptyList.GetOrNull("HOTKEY_EMPTY_LIST_MESSAGE"),
				new Rectangle(0, 0, bounds.Width, bounds.Height));
		}

		static void ApplyIosHotkeyFooter(Widget panel, Rectangle footer, IosSettingsLayout layout)
		{
			var gap = layout.Scale(4);
			var labelWidth = Math.Max(layout.MinimumTarget, footer.Width / 5);
			var buttonsWidth = Math.Max(3 * layout.MinimumTarget + 2 * gap, footer.Width / 3);
			buttonsWidth = Math.Min(buttonsWidth, footer.Width - labelWidth - 3 * gap - layout.MinimumTarget);
			var buttonStart = footer.Width - buttonsWidth;
			var entryX = labelWidth + gap;
			var entryWidth = Math.Max(layout.MinimumTarget, buttonStart - gap - entryX);
			SetBounds(panel.GetOrNull("HOTKEY_LABEL"),
				new Rectangle(0, 0, labelWidth, layout.MinimumTarget));
			SetBounds(panel.GetOrNull("HOTKEY_ENTRY"),
				new Rectangle(entryX, 0, entryWidth, layout.MinimumTarget));
			SetBounds(panel.GetOrNull("NOTICES"),
				new Rectangle(entryX, layout.MinimumTarget, entryWidth, Math.Max(1, footer.Height - layout.MinimumTarget)));

			var buttonWidth = (buttonsWidth - 2 * gap) / 3;
			SetBounds(panel.GetOrNull("OVERRIDE_HOTKEY_BUTTON"),
				new Rectangle(buttonStart, 0, buttonWidth, layout.HotkeyActionHeight));
			SetBounds(panel.GetOrNull("CLEAR_HOTKEY_BUTTON"),
				new Rectangle(buttonStart + buttonWidth + gap, 0, buttonWidth, layout.HotkeyActionHeight));
			SetBounds(panel.GetOrNull("RESET_HOTKEY_BUTTON"),
				Rectangle.FromLTRB(buttonStart + 2 * (buttonWidth + gap), 0, footer.Width, layout.HotkeyActionHeight));
		}

		static void ApplyIosHotkeyListChildren(ScrollPanelWidget list, IosSettingsLayout layout)
		{
			var gap = layout.Scale(6);
			var columns = layout.HotkeyColumns;
			var itemWidth = layout.HotkeyItemWidth(list.Bounds.Width);
			var availableWidth = columns * itemWidth + (columns - 1) * gap;
			var y = list.TopBottomSpacing;
			var column = 0;
			var rowHeight = 0;

			foreach (var item in list.Children)
			{
				if (item.Id == "HEADER")
				{
					if (column != 0)
					{
						y += rowHeight + gap;
						column = 0;
						rowHeight = 0;
					}

					item.Bounds = new WidgetBounds(0, y, availableWidth, layout.SectionHeaderHeight);
					PrepareHotkeyHeader(item, availableWidth, layout.SectionHeaderHeight);
					y += layout.SectionHeaderHeight + gap;
					continue;
				}

				item.Bounds = new WidgetBounds(column * (itemWidth + gap), y, itemWidth, layout.MinimumTarget);
				PrepareHotkeyItem(item, itemWidth, layout.MinimumTarget, layout);
				rowHeight = Math.Max(rowHeight, item.Bounds.Height);
				column++;
				if (column == columns)
				{
					y += rowHeight + gap;
					column = 0;
					rowHeight = 0;
				}
			}

			if (column != 0)
				y += rowHeight + gap;

			list.ContentHeight = y + list.TopBottomSpacing;
		}

		internal static void LayoutIosHotkeyList(ScrollPanelWidget list)
		{
			var layout = TouchLayoutFor(Game.Renderer.Resolution);
			if (!layout.Enabled)
			{
				LayoutDesktopHotkeyList(list);
				return;
			}

			ApplyIosHotkeyListChildren(list, layout);
		}

		internal static void PrepareIosHotkeyTemplates(Widget headerTemplate, Widget itemTemplate)
		{
			var layout = TouchLayoutFor(Game.Renderer.Resolution);
			if (!layout.Enabled)
			{
				PrepareDesktopHotkeyItem(headerTemplate, headerTemplate.Bounds.Width, true);
				PrepareDesktopHotkeyItem(itemTemplate, itemTemplate.Bounds.Width, false);
				return;
			}

			var gap = layout.Scale(6);
			var columns = layout.HotkeyColumns;
			var itemWidth = layout.HotkeyItemWidth(layout.Content.Width);
			var availableWidth = columns * itemWidth + (columns - 1) * gap;
			headerTemplate.Bounds = new WidgetBounds(0, 0, availableWidth, layout.SectionHeaderHeight);
			itemTemplate.Bounds = new WidgetBounds(0, 0, itemWidth, layout.MinimumTarget);
			PrepareHotkeyHeader(headerTemplate, availableWidth, layout.SectionHeaderHeight);
			PrepareHotkeyItem(itemTemplate, itemWidth, layout.MinimumTarget, layout);
		}

		static void LayoutDesktopHotkeyList(ScrollPanelWidget list)
		{
			const int Gap = 6;
			var width = Math.Max(1, list.Bounds.Width - list.ScrollbarWidth - Gap);
			var y = list.TopBottomSpacing;
			foreach (var item in list.Children)
			{
				PrepareDesktopHotkeyItem(item, width, item.Id == "HEADER");
				item.Bounds.X = 0;
				item.Bounds.Y = y;
				y += item.Bounds.Height + Gap;
			}
			list.ContentHeight = y + list.TopBottomSpacing;
		}

		static void PrepareDesktopHotkeyItem(Widget item, int width, bool header)
		{
			ApplySettingsVisualStyle(item);
			item.Bounds.Width = width;
			item.Bounds.Height = 36;
			if (header)
			{
				SetBounds(item.GetOrNull("BACKGROUND"), new Rectangle(0, 0, width, 36));
				PrepareSectionHeader(item, "SettingsBold", 10);
			}
			else
			{
				var buttonWidth = width * 2 / 5;
				SetBounds(item.GetOrNull("FUNCTION"), new Rectangle(0, 0, width - buttonWidth - 8, 36));
				SetBounds(item.GetOrNull("HOTKEY"), new Rectangle(width - buttonWidth, 0, buttonWidth, 36));
			}

			foreach (var widget in DescendantsAndSelf(item))
				ApplyDesktopFont(widget);
			if (!header)
				PrepareHotkeyFunctionLabel(item, 8);
		}

		static void PrepareHotkeyHeader(Widget header, int width, int height)
		{
			SetBounds(header.GetOrNull("BACKGROUND"), new Rectangle(0, 0, width, height));
			SetBounds(header.GetOrNull("LABEL"), new Rectangle(0, 0, width, height));
			ApplyIosFontTree(header);
			PrepareSectionHeader(header, "IosBold", 10);
		}

		static void PrepareHotkeyItem(Widget item, int width, int height, IosSettingsLayout layout)
		{
			ApplySettingsVisualStyle(item);
			var gap = layout.Scale(4);
			var buttonWidth = Math.Max(layout.MinimumTarget, width * 2 / 5);
			SetBounds(item.GetOrNull("FUNCTION"),
				new Rectangle(0, 0, Math.Max(1, width - buttonWidth - gap), height));
			SetBounds(item.GetOrNull("HOTKEY"),
				new Rectangle(width - buttonWidth, 0, buttonWidth, height));
			foreach (var child in DescendantsAndSelf(item))
				if (layout.IsPhone && !layout.CompactSidebar) ApplyIosFont(child); else ApplyDesktopFont(child);
			PrepareHotkeyFunctionLabel(item, layout.Scale(8));
		}

		static void PrepareHotkeyFunctionLabel(Widget item, int padding)
		{
			var label = item.GetOrNull<LabelWidget>("FUNCTION");
			if (label == null)
				return;
			label.Align = TextAlign.Left;
			BindWrappedSettingsLabel(label);
			var textHeight = Game.Renderer.Fonts[label.Font].Measure(label.GetText()).Y + padding;
			item.Bounds.Height = Math.Max(item.Bounds.Height, textHeight);
			label.Bounds.Height = item.Bounds.Height;
			var button = item.GetOrNull("HOTKEY");
			if (button != null)
				button.Bounds.Y = (item.Bounds.Height - button.Bounds.Height) / 2;
		}

		static int SettingsLabelWidth(Widget panel, string id, string font, int minimum, int padding)
		{
			var label = panel.Get<LabelWidget>(id);
			label.Font = font;
			return Math.Max(minimum, Game.Renderer.Fonts[font].Measure(label.GetText()).X + padding);
		}

		internal static void BindWrappedSettingsLabel(LabelWidget label)
		{
			var original = UnwrappedLabelText.GetValue(label, source => source.GetText);
			var cache = new CachedTransform<(string Text, int Width, string Font), string>(value =>
			{
				var font = Game.Renderer.Fonts[value.Font];
				var caption = value.Text;
				// Highlight spans cannot cross a line break. Preserve the words and
				// drop markup only for help text that needs wrapping on narrow windows.
				if (label is LabelWithHighlightWidget && !string.IsNullOrEmpty(caption) && font.Measure(caption).X > value.Width)
					caption = caption.Replace("<", "").Replace(">", "");
				return WrapSettingsText(caption, value.Width, text => font.Measure(text).X);
			});
			// The engine's general word wrapper only splits ASCII spaces. Keep this
			// multilingual fallback local to settings and cache measurements between draws.
			label.WordWrap = false;
			label.GetText = () => cache.Update((original(), label.Bounds.Width, label.Font));
		}

		public static string WrapSettingsText(string text, int width, Func<string, int> measure)
		{
			if (string.IsNullOrEmpty(text))
				return text ?? "";

			var lines = new List<string>();
			var line = "";
			var elements = StringInfo.GetTextElementEnumerator(text);
			while (elements.MoveNext())
			{
				var element = elements.GetTextElement();
				if (element == "\n")
				{
					lines.Add(line.TrimEnd());
					line = "";
					continue;
				}

				if (line.Length > 0 && measure(line + element) > width)
				{
					var space = line.LastIndexOf(' ');
					if (!string.IsNullOrWhiteSpace(element) && space > 0)
					{
						lines.Add(line[..space]);
						line = line[(space + 1)..];
					}
					else
					{
						lines.Add(line.TrimEnd());
						line = "";
					}
				}

				if (line.Length != 0 || !string.IsNullOrWhiteSpace(element))
					line += element;
			}

			lines.Add(line.TrimEnd());
			return string.Join("\n", lines);
		}

		static void ApplyIosFontTree(Widget widget)
		{
			if (widget == null)
				return;

			ApplyIosFont(widget);
			foreach (var child in widget.Children)
				ApplyIosFontTree(child);
		}

		static void SetBounds(Widget widget, Rectangle bounds)
		{
			if (widget != null)
				widget.Bounds = ToWidgetBounds(bounds);
		}

		static WidgetBounds RelativeTo(Rectangle bounds, Rectangle parent) =>
			new(bounds.X - parent.X, bounds.Y - parent.Y, bounds.Width, bounds.Height);

		static Rectangle RelativeRectangle(Rectangle bounds, Rectangle parent) =>
			new(bounds.X - parent.X, bounds.Y - parent.Y, bounds.Width, bounds.Height);

		static WidgetBounds ToWidgetBounds(Rectangle bounds) =>
			new(bounds.X, bounds.Y, bounds.Width, bounds.Height);

		static int ScaleHorizontal(int value, double scale) =>
			(int)Math.Round(value * scale, MidpointRounding.AwayFromZero);

		public override void Tick()
		{
			var viewport = Game.Renderer.Resolution;
			var themeChanged = Game.Settings.Game.MenuTheme != lastTheme;
			if (!Platform.IsIOS)
			{
				if (themeChanged || viewport != lastViewportSize)
				{
					if (TouchLayoutFor(viewport).Enabled) ApplyIosLayout();
					else ApplyDesktopLayout();
				}

				return;
			}

			var snapshot = IosScreenMetrics.SnapshotFor(viewport);
			if (themeChanged || NeedsIosRelayout(viewport, lastViewportSize, snapshot,
				lastIosNativePointSize, lastIosSafeBounds))
				ApplyIosLayout();
		}

		public static bool NeedsIosRelayout(
			Size viewport, Size previousViewport, IosScreenSnapshot snapshot,
			Size previousNativePointSize, Rectangle previousSafeBounds) =>
			viewport != previousViewport || snapshot.NativePointSize != previousNativePointSize ||
			snapshot.SafeBounds != previousSafeBounds;

		public void RegisterSettingsPanel(string panelID, string label, Func<Widget, Func<bool>> init, Func<Widget, Action> reset)
		{
			var panel = panelContainer.Get(panelID);

			activePanel ??= panelID;

			panel.IsVisible = () => activePanel == panelID;

			leavePanelActions.Add(panelID, init(panel));
			resetPanelActions.Add(panelID, reset(panel));

			AddSettingsTab(panelID, label);
		}

		ButtonWidget AddSettingsTab(string id, string label)
		{
			var tab = tabTemplate.Clone() as ButtonWidget;
			var lastButton = buttons.LastOrDefault();
			if (lastButton != null)
			{
				tab.Bounds.X = lastButton.Bounds.X + buttonStride.X;
				tab.Bounds.Y = lastButton.Bounds.Y + buttonStride.Y;
			}

			tab.Id = id;
			// Panel labels in chrome YAML are Fluent keys (e.g. button-settings-tab-display).
			var tabLabel = label switch
			{
				"button-settings-tab-hotkeys" => "button-settings-tab-hotkeys-short",
				"ai-settings-tab" => "ai-settings-tab-short",
				_ => label
			};
			var resolvedLabel = FluentProvider.GetMessage(tabLabel);
			tab.GetText = () => resolvedLabel;
			tab.IsHighlighted = () => activePanel == id;
			if (Game.ModData.Manifest.Id == "ra2")
				tab.ClickSound = "MenuTab";
			tab.OnClick = () =>
			{
				needsRestart |= leavePanelActions[activePanel]();
				Game.Settings.Save();
				activePanel = id;
			};

			tabContainer.AddChild(tab);
			buttons.Add(tab);

			return tab;
		}
	}
}
