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
using OpenRA.Mods.Common.Traits;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public class LobbyOptionsLogic : ChromeLogic
	{
		[FluentReference]
		const string NotAvailable = "label-not-available";

		[FluentReference]
		const string AllowSpectators = "checkbox-lobby-allow-spectators";

		bool showSpectatorPermission;
		readonly ModData modData;
		Widget categoryRoot;
		LobbyPosterPanelWidget categorySurface;
		LabelWidget categoryTitle;
		ImageWidget titlePlate;
		ColorBlockWidget headerDivider, navDivider, footerDivider;
		ButtonWidget returnButton;
		readonly List<ButtonWidget> categoryButtons = new();
		int selectedCategory;
		static string ControlSkin => LobbyPosterArt.SovietConsole ? LobbyPosterArt.RoomControl : "match-options-control";

		internal void AttachCategories(Widget lobby, ButtonWidget reset, Action onBack)
		{
			categoryRoot = panel.Parent;
			// Reparent without Removed(), which disposes map-loading callbacks and touch layout.
			categoryRoot.Parent.Children.Remove(categoryRoot);
			lobby.AddChild(categoryRoot);
			if (categoryRoot.GetOrNull("TITLE") is Widget oldTitle)
				oldTitle.IsVisible = () => false;
			categorySurface = new LobbyPosterPanelWidget { Id = "MATCH_OPTIONS_SKIN", Background = LobbyPosterArt.SovietConsole ? LobbyPosterArt.Matte : "match-options-panel", BorderSize = 12 };
			categoryRoot.AddChild(categorySurface);
			categoryRoot.Children.Remove(categorySurface);
			categoryRoot.Children.Insert(0, categorySurface);
			headerDivider = MakeDivider();
			navDivider = MakeDivider();
			footerDivider = MakeDivider();
			categoryRoot.AddChild(headerDivider);
			categoryRoot.AddChild(navDivider);
			categoryRoot.AddChild(footerDivider);
			if (!LobbyPosterArt.SovietConsole)
			{
				titlePlate = new ImageWidget { ImageCollection = "match-options-title-image", ImageName = "plate", StretchToFit = true };
				categoryRoot.AddChild(titlePlate);
			}
			categoryTitle = new LabelWidget(modData) { Align = TextAlign.Center, Font = "SettingsBold", GetText = () => FluentProvider.GetMessage("match-options-title") };
			categoryRoot.AddChild(categoryTitle);
			for (var i = 0; i < 5; i++)
			{
				var category = i;
				var button = MakeButton(() => FluentProvider.GetMessage("match-options-category-" + category));
				button.IsHighlighted = () => selectedCategory == category;
				button.OnClick = () => { selectedCategory = category; RebuildOptions(); };
				categoryButtons.Add(button);
				categoryRoot.AddChild(button);
			}
			returnButton = MakeButton(() => FluentProvider.GetMessage("match-options-back"));
			returnButton.Background = LobbyPosterArt.SovietConsole ? LobbyPosterArt.RoomPrimary : "match-options-red";
			returnButton.OnClick = onBack;
			categoryRoot.AddChild(returnButton);
			inlineResetButton = reset;
			if (reset != null)
			{
				reset.Parent?.Children.Remove(reset);
				reset.GetText = () => FluentProvider.GetMessage("match-options-reset");
				reset.Background = ControlSkin;
				reset.StretchBackground = false;
				reset.Font = "SettingsBold";
				categoryRoot.AddChild(reset);
			}
			RebuildOptions();
			LayoutCategories();
		}

		ButtonWidget MakeButton(Func<string> text) => new ButtonWidget(modData)
		{
			Background = ControlSkin, StretchBackground = false,
			Font = "SettingsRegular", GetText = text
		};

		ColorBlockWidget MakeDivider() => new ColorBlockWidget(modData) { Color = LobbyPosterArt.SovietConsole ? Color.FromArgb(255, 79, 106, 122) : Color.FromArgb(255, 88, 90, 91) };

		void LayoutCategories()
		{
			if (categoryRoot == null)
				return;
			categoryRoot.Bounds = new WidgetBounds(0, 0, categoryRoot.Parent.Bounds.Width, categoryRoot.Parent.Bounds.Height);
			categorySurface.Bounds = new WidgetBounds(0, 0, categoryRoot.Bounds.Width, categoryRoot.Bounds.Height);
			var snapshot = IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution, forTouchControls: true);
			var safe = snapshot.SafeBounds;
			var left = Math.Max(16, safe.Left - categoryRoot.RenderOrigin.X + 12);
			var right = Math.Min(categoryRoot.Bounds.Width - 16, safe.Right - categoryRoot.RenderOrigin.X - 12);
			var phone = snapshot.IsCompactPhone;
			var gap = Math.Max(8, snapshot.LogicalPoints(phone ? 8 : 12));
			var target = Math.Max(36, snapshot.LogicalPoints(phone ? 40 : 46));
			var console = LobbyPosterArt.SovietConsole;
			if (console)
				target = Math.Max(target, snapshot.LogicalPoints(44));
			// Reserve the outer silver rail and a separate dark gutter around the title.
			var railClearance = console ? gap : Math.Max(24, snapshot.LogicalPoints(24));
			var top = Math.Max(railClearance, safe.Top - categoryRoot.RenderOrigin.Y + gap);
			var bottom = Math.Min(categoryRoot.Bounds.Height - 12, safe.Bottom - categoryRoot.RenderOrigin.Y - 8);
			var navWidth = Math.Max(120, (right - left) * 16 / 100);
			categoryTitle.Bounds = new WidgetBounds(left, top, right - left, target);
			if (console)
			{
				var titleBounds = new WidgetBounds(8, 8, categorySurface.Bounds.Width - 16, top + target + gap - 8);
				SovietOnlineLayout.Plate(categorySurface, "CONSOLE_TITLE_PLATE", titleBounds, LobbyPosterArt.MatteBar);
				LobbyPosterArt.ArrangeMatteTitle(categorySurface.Get<BackgroundWidget>("CONSOLE_TITLE_PLATE"), categoryTitle);
			}
			if (titlePlate != null)
			{
				var titleWidth = Math.Min(right - left, Math.Max(220, (right - left) * 27 / 100));
				titlePlate.Bounds = new WidgetBounds(left + (right - left - titleWidth) / 2, top, titleWidth, target);
			}
			var headerBottom = top + target + gap;
			var contentTop = headerBottom + gap * (console && phone ? 1 : phone ? 2 : 3);
			var footerY = bottom - target - gap;
			var contentHeight = Math.Max(1, footerY - gap * 3 - contentTop);
			var tabHeight = Math.Max(1, Math.Min(snapshot.LogicalPoints(phone ? 48 : 64), (contentHeight - (categoryButtons.Count - 1) * gap) / categoryButtons.Count));
			var tabPitch = Math.Max(tabHeight + gap, (contentHeight - tabHeight) / Math.Max(1, categoryButtons.Count - 1));
			for (var i = 0; i < categoryButtons.Count; i++)
			{
				var tab = categoryButtons[i];
				tab.Bounds = new WidgetBounds(left, contentTop + i * tabPitch, navWidth, tabHeight);
				if (console)
				{
					var text = tab.GetText();
					tab.Font = Game.Renderer.Fonts["IosTouchLabel"].Measure(text).X <= navWidth - 20 ? "IosTouchLabel"
						: Game.Renderer.Fonts["SettingsBold"].Measure(text).X <= navWidth - 16 ? "SettingsBold" : "Bold";
				}
			}
			var contentLeft = left + navWidth + 3 * gap;
			headerDivider.Bounds = new WidgetBounds(left, headerBottom, right - left, 1);
			navDivider.Bounds = new WidgetBounds(left + navWidth + gap, headerBottom, 1, bottom - headerBottom);
			footerDivider.Bounds = new WidgetBounds(left + navWidth + gap, footerY - gap * 2, right - left - navWidth - gap, 1);
			if (console)
			{
				var footerTop = footerY - 2 * gap;
				SovietOnlineLayout.Plate(categorySurface, "CONSOLE_FOOTER_PLATE",
					new WidgetBounds(8, footerTop, categorySurface.Bounds.Width - 16, categorySurface.Bounds.Height - footerTop - 8), LobbyPosterArt.MatteBar);
				headerDivider.Bounds = new WidgetBounds(8, headerBottom, categoryRoot.Bounds.Width - 16, 1);
				navDivider.Bounds.Height = footerTop - headerBottom;
				footerDivider.Bounds = new WidgetBounds(8, footerTop, categoryRoot.Bounds.Width - 16, 1);
				returnButton.Font = phone ? "SettingsBold" : "IosTouchLabel";
				if (inlineResetButton != null)
					inlineResetButton.Font = returnButton.Font;
			}

			panel.Bounds = new WidgetBounds(contentLeft, contentTop, Math.Max(1, right - contentLeft), contentHeight);
			panel.Background = null;
			panel.ScrollBarBackground = ControlSkin;
			panel.Button = ControlSkin;
			panel.EnableContentDragging = true;
			panel.ScrollBar = ScrollBar.Hidden;
			panel.ScrollbarWidth = Math.Max(12, gap * 2);
			optionsContainer.Bounds = new WidgetBounds(gap, 0, Math.Max(1, panel.Bounds.Width - panel.ScrollbarWidth - gap * 2), 0);
			optionsContainer.Bounds.Height = MatchOptionsLayout.LayoutControls(optionsContainer, optionsContainer.Bounds.Width, console ? target : Math.Max(30, target - 6), gap,
				contentHeight, snapshot.LogicalPoints(phone ? 86 : 180), console);
			panel.ContentHeight = optionsContainer.Bounds.Height;
			panel.ScrollBar = panel.ContentHeight > panel.Bounds.Height ? ScrollBar.Right : ScrollBar.Hidden;
			foreach (var label in optionsContainer.Children.SelectMany(r => r.Children).OfType<LabelWidget>())
				label.Font = console ? "SettingsBold" : "SettingsRegular";
			foreach (var check in optionsContainer.Children.SelectMany(r => r.Children).OfType<CheckboxWidget>())
			{
				check.Font = console ? "SettingsBold" : "SettingsRegular";
				check.Background = "settings-v2-checkbox";
				check.BoxSize = 24;
				if (console && check.IsVisible())
					check.ConfigureConsoleSwitch(Math.Min(snapshot.LogicalPoints(phone ? 106 : 150), check.Bounds.Width * 46 / 100), target);
			}
			foreach (var button in optionsContainer.Children.SelectMany(r => r.Children).OfType<DropDownButtonWidget>())
			{
				button.Font = console ? "SettingsBold" : "SettingsRegular";
				button.Background = ControlSkin;
				button.StretchBackground = false;
				button.ShowSeparator = false;
				if (console)
					button.ArrowWidth = snapshot.LogicalPoints(28);
			}
			returnButton.Bounds = new WidgetBounds(right - Math.Max(navWidth, (right - left) / 5), footerY, Math.Max(navWidth, (right - left) / 5), target);
			if (inlineResetButton != null)
				inlineResetButton.Bounds = new WidgetBounds(contentLeft, footerY, Math.Max(navWidth, (right - left) / 4), target);
		}
		readonly ScrollPanelWidget panel;
		readonly Widget optionsContainer;
		readonly Widget checkboxRowTemplate;
		readonly Widget dropdownRowTemplate;
		ButtonWidget inlineResetButton;
		readonly int yMargin;

		readonly Func<MapPreview> getMap;
		readonly OrderManager orderManager;
		readonly Func<bool> configurationDisabled;
		MapPreview mapPreview;
		ActorInfo displayedWorldInfo;
		ActorInfo displayedPlayerInfo;
		bool rebuildPending;
		bool disposed;
		World ingameWorld;
		PopulationLimits ingamePopulationLimits;

		[ObjectCreator.UseCtor]
		internal LobbyOptionsLogic(Widget widget, OrderManager orderManager, Func<MapPreview> getMap,
			Func<bool> configurationDisabled, ModData modData)
		{
			this.modData = modData;
			this.getMap = getMap;
			this.orderManager = orderManager;
			this.configurationDisabled = configurationDisabled;

			panel = (ScrollPanelWidget)widget;
			optionsContainer = widget.Get("LOBBY_OPTIONS");
			yMargin = optionsContainer.Bounds.Y;
			checkboxRowTemplate = optionsContainer.Get("CHECKBOX_ROW_TEMPLATE");
			dropdownRowTemplate = optionsContainer.Get("DROPDOWN_ROW_TEMPLATE");

			mapPreview = getMap();
			RebuildOptions();
		}

		internal void AttachSpectatorPermission()
		{
			showSpectatorPermission = true;
			RebuildOptions();
		}

		internal void AttachIngameWorld(World world)
		{
			ingameWorld = world;
			ingamePopulationLimits = world.WorldActor.TraitOrDefault<PopulationLimits>();
			RebuildOptions();
		}

		internal void AttachInlineReset(ButtonWidget button)
		{
			inlineResetButton = button;
			RebuildOptions();
		}

		public override void Tick()
		{
			LayoutCategories();
			var newMapPreview = getMap();
			if (rebuildPending || (newMapPreview == mapPreview &&
				ReferenceEquals(displayedWorldInfo, newMapPreview?.WorldActorInfo) &&
				ReferenceEquals(displayedPlayerInfo, newMapPreview?.PlayerActorInfo)))
				return;

			// We are currently enumerating the widget tree and so can't modify any layout
			// Defer it to the end of tick instead
			rebuildPending = true;
			Game.RunAfterTick(() =>
			{
				rebuildPending = false;
				if (disposed)
					return;
				mapPreview = getMap();
				RebuildOptions();
			});
		}

		protected override void Dispose(bool disposing)
		{
			disposed = true;
			base.Dispose(disposing);
		}

		void SetPeaceTime(string value, Func<bool> disabled)
		{
			if (disabled())
				return;
			if (value != "custom")
			{
				orderManager.IssueOrder(Order.Command($"option {PeaceTime.OptionId} {value}"));
				return;
			}
			ConfirmationDialogs.TextInputPrompt(modData, "match-options-peace", "match-options-peace-custom", "10",
				text =>
				{
					if (!disposed && getMap() == mapPreview && !disabled() && PeaceTime.ValidCustomMinutes(text))
						orderManager.IssueOrder(Order.Command($"option {PeaceTime.OptionId} {int.Parse(text, CultureInfo.InvariantCulture)}"));
				}, inputValidator: PeaceTime.ValidCustomMinutes, promptTemplate: "MATCH_OPTIONS_PEACE_PROMPT", modalParent: categoryRoot);
		}

		void ShowPeacePicker(DropDownButtonWidget dropdown, LobbyOption option)
		{
			var choices = new[] { "0", "5", "10", "15", "custom" };
			ScrollItemWidget Setup(string value, ScrollItemWidget template)
			{
				var item = ScrollItemWidget.Setup(template,
					() => orderManager.LobbyInfo.GlobalSettings.OptionOrDefault(PeaceTime.OptionId, "0") == value,
					() =>
					{
						SetPeaceTime(value, dropdown.IsDisabled);
					});
				item.Get<LabelWidget>("LABEL").GetText = () => value == "custom" ? FluentProvider.GetMessage("match-options-custom") : option.Values[value];
				return item;
			}
			dropdown.GetPopupSafeBounds = () => IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution, forTouchControls: true).SafeBounds;
			dropdown.PreparePanel = popup => LobbyOptionPickerLayout.Prepare((ScrollPanelWidget)popup, IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution, forTouchControls: true), Platform.IsTouchFirst);
			dropdown.ShowDropDown("LABEL_DROPDOWN_TEMPLATE", 250, choices, Setup);
		}

		void RebuildOptions()
		{
			displayedWorldInfo = mapPreview?.WorldActorInfo;
			displayedPlayerInfo = mapPreview?.PlayerActorInfo;
			if (displayedWorldInfo == null || displayedPlayerInfo == null)
				return;

			if (categoryRoot == null && inlineResetButton?.Parent != null)
				inlineResetButton.Parent.Children.Remove(inlineResetButton);

			optionsContainer.RemoveChildren();
			optionsContainer.Bounds.Height = 0;
			var allOptions = mapPreview.PlayerActorInfo.TraitInfos<ILobbyOptions>()
					.Concat(mapPreview.WorldActorInfo.TraitInfos<ILobbyOptions>())
					.SelectMany(t => t.LobbyOptions(mapPreview))
					.Where(o => (o.Id != "inputmode" && o.Id != "friendlyfire") || !MultiplayerCheatPolicy.AllowsCheats(orderManager.LobbyInfo))
					.Where(o => !SkirmishHeroUnlockPolicy.IsLocalSkirmishOption(o.Id) || orderManager.LobbyInfo.GlobalSettings.Skirmish && !orderManager.LobbyInfo.GlobalSettings.Multiplayer)
					.Where(o => o.IsVisible && (o.Id != "cheats" || MultiplayerCheatPolicy.AllowsCheats(orderManager.LobbyInfo)))
					.OrderBy(o => o.DisplayOrder)
					.ToArray();

			var crateRewards = allOptions.Where(o => o is LobbyBooleanOption && LobbyCrateRewardPicker.IsReward(o.Id)).ToArray();
			// Keep the real booleans registered for server validation, reset, saves and older lobbies.
			// Only their presentation is collapsed into one multi-select grid entry.
			var visibleOptions = allOptions.Where(o => !crateRewards.Contains(o)).ToList();
			if (crateRewards.Length > 0)
				visibleOptions.Add(new LobbyOption(mapPreview, LobbyCrateRewardPicker.GroupId,
					"crate-reward-picker.label", "crate-reward-picker.description", true, 33,
					new Dictionary<string, string> { ["summary"] = "crate-reward-picker.all" }, "summary", false));

			if (categoryRoot != null)
				visibleOptions = visibleOptions.Where(o => MatchOptionsLayout.Category(o.Id) == selectedCategory).ToList();

			Widget row = null;
			var checkboxColumns = new Queue<CheckboxWidget>();
			var dropdownColumns = new Queue<DropDownButtonWidget>();

			if (showSpectatorPermission && ingameWorld == null && (categoryRoot == null || selectedCategory == 0))
			{
				row = checkboxRowTemplate.Clone();
				row.Bounds.Y = optionsContainer.Bounds.Height;
				optionsContainer.Bounds.Height += row.Bounds.Height;
				optionsContainer.AddChild(row);
				var permission = row.Children.OfType<CheckboxWidget>().First();
				permission.Id = "TOGGLE_SPECTATORS";
				permission.GetText = () => FluentProvider.GetMessage(AllowSpectators);
				permission.IsVisible = () => true;
				permission.IsChecked = () => orderManager.LobbyInfo.GlobalSettings.AllowSpectators;
				permission.IsDisabled = () => configurationDisabled() || orderManager.LocalClient?.IsAdmin != true;
				permission.OnClick = () =>
				{
					if (!permission.IsDisabled())
						orderManager.IssueOrder(Order.Command($"allow_spectators {!orderManager.LobbyInfo.GlobalSettings.AllowSpectators}"));
				};
			}

			foreach (var option in visibleOptions.OrderBy(o => o.DisplayOrder).Where(o => o is LobbyBooleanOption))
			{
				if (checkboxColumns.Count == 0)
				{
					row = checkboxRowTemplate.Clone();
					row.Bounds.Y = optionsContainer.Bounds.Height;
					optionsContainer.Bounds.Height += row.Bounds.Height;
					foreach (var child in row.Children)
						if (child is CheckboxWidget childCheckbox)
							checkboxColumns.Enqueue(childCheckbox);

					optionsContainer.AddChild(row);
				}

				var checkbox = checkboxColumns.Dequeue();
				var optionEnabled = new PredictedCachedTransform<Session.Global, bool>(
					gs => gs.OptionOrDefault(option.Id, option.DefaultValue == true.ToString()));

				var optionLocked = new CachedTransform<Session.Global, bool>(
					gs => gs.OptionStateOrDefault(option.Id, option.DefaultValue).IsLocked);

				checkbox.GetText = () => option.Name;
				if (option.Description != null)
				{
					var (text, desc) = LobbyUtils.SplitOnFirstToken(option.Description);
					checkbox.GetTooltipText = () => text;
					checkbox.GetTooltipDesc = () => desc;
				}

				checkbox.IsVisible = () => true;
				checkbox.IsChecked = () => optionEnabled.Update(orderManager.LobbyInfo.GlobalSettings);
				checkbox.IsDisabled = () => configurationDisabled() || optionLocked.Update(orderManager.LobbyInfo.GlobalSettings);
				checkbox.OnClick = () =>
				{
					var state = !optionEnabled.Update(orderManager.LobbyInfo.GlobalSettings);
					orderManager.IssueOrder(Order.Command($"option {option.Id} {state}"));
					optionEnabled.Predict(state);
				};
			}

			foreach (var option in visibleOptions.OrderBy(o => o.DisplayOrder).Where(o => o is not LobbyBooleanOption))
			{
				if (dropdownColumns.Count == 0)
				{
					row = dropdownRowTemplate.Clone();
					row.Bounds.Y = optionsContainer.Bounds.Height;
					optionsContainer.Bounds.Height += row.Bounds.Height;
					foreach (var child in row.Children)
						if (child is DropDownButtonWidget dropDown)
							dropdownColumns.Enqueue(dropDown);

					optionsContainer.AddChild(row);
				}

				var dropdown = dropdownColumns.Dequeue();
				var optionValue = new CachedTransform<Session.Global, Session.LobbyOptionState>(
					gs => gs.OptionStateOrDefault(option.Id, option.DefaultValue));

				var getOptionLabel = new CachedTransform<string, string>(id =>
				{
					if (id == null || !option.Values.TryGetValue(id, out var value))
						return FluentProvider.GetMessage(NotAvailable);

					return value;
				});

				var runtimeTotal = ingameWorld != null && ingamePopulationLimits != null && option.Id == PopulationLimits.TotalOptionId;
				string CurrentValue() => runtimeTotal ? ingamePopulationLimits.TotalLimit.ToString(CultureInfo.InvariantCulture)
					: optionValue.Update(orderManager.LobbyInfo.GlobalSettings).Value;
				dropdown.GetText = () => option.Id == LobbyCrateRewardPicker.GroupId
					? LobbyCrateRewardPicker.Summary(orderManager.LobbyInfo.GlobalSettings, crateRewards)
					: getOptionLabel.Update(CurrentValue());
				var fullOptionText = dropdown.GetText;
				dropdown.GetText = CampaignBrowserLayout.CreateTitleGetter(fullOptionText,
					() => Math.Max(1, dropdown.Background == "soviet-console-control" ? dropdown.UsableWidth - 12 : dropdown.Bounds.Width - 40), text => Game.Renderer.Fonts[dropdown.Font].Measure(text).X);
				if (option.Description != null)
				{
					var description = runtimeTotal ? FluentProvider.GetMessage(PopulationMessages.RuntimeDescription) : option.Description;
					var (text, desc) = LobbyUtils.SplitOnFirstToken(description);
					dropdown.GetTooltipText = () => text;
					dropdown.GetTooltipDesc = () => desc;
				}

				dropdown.IsVisible = () => true;
				dropdown.IsDisabled = () => option.Id == LobbyCrateRewardPicker.GroupId
					? configurationDisabled() || ingameWorld != null || orderManager.LocalClient?.IsAdmin != true
					: runtimeTotal
					? ingameWorld.IsReplay || !ingamePopulationLimits.CanControlTotal(orderManager.LocalClient?.Index ?? -1)
					: configurationDisabled() || option.IsLocked || optionValue.Update(orderManager.LobbyInfo.GlobalSettings).IsLocked
						|| ((option.Id == SuperweaponBansInfo.OptionId || option.Id == ProductionDurationPolicy.OptionId || option.Id == LobbyCrateRewardPicker.GroupId)
							&& (ingameWorld != null || orderManager.LocalClient?.IsAdmin != true));

				var editingDisabled = dropdown.IsDisabled;
				if (option.Id == SuperweaponBansInfo.OptionId || option.Id == LobbyCrateRewardPicker.GroupId)
					dropdown.IsDisabled = () => false; // Guests may inspect the selected bans.

				dropdown.OnMouseDown = _ =>
				{
					if (option.Id == PeaceTime.OptionId)
					{
						ShowPeacePicker(dropdown, option);
						return;
					}
					if (option.Id == LobbyCrateRewardPicker.GroupId)
					{
						LobbyCrateRewardPicker.Open(dropdown, orderManager, crateRewards,
							() => disposed || getMap() != mapPreview || editingDisabled());
						return;
					}
					if (option.Id == SuperweaponBansInfo.OptionId)
					{
						LobbySuperweaponBanPicker.Open(dropdown, orderManager, editingDisabled);
						return;
					}

					// Opt in only for the NUKE HOUR lobby, leaving shared mod menus unchanged.
					if (dropdown.Background == "match-options-control" || dropdown.Background == "soviet-console-control" ||
						dropdown.Background == "cc-mp-control" || dropdown.Background == "settings-v2-control")
					{
						dropdown.GetPopupSafeBounds = () => IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution, forTouchControls: true).SafeBounds;
						dropdown.PreparePanel = popup => LobbyOptionPickerLayout.Prepare((ScrollPanelWidget)popup,
							IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution, forTouchControls: true), Platform.IsTouchFirst);
					}

					ScrollItemWidget SetupItem(KeyValuePair<string, string> c, ScrollItemWidget template)
					{
						bool IsSelected() => CurrentValue() == c.Key;
						void OnClick()
						{
							if (dropdown.IsDisabled())
								return;
							if (runtimeTotal)
								ingameWorld.IssueOrder(new Order(PopulationLimits.SetTotalOrder, ingameWorld.WorldActor, false)
								{
									ExtraData = uint.Parse(c.Key, CultureInfo.InvariantCulture)
								});
							else
								orderManager.IssueOrder(Order.Command($"option {option.Id} {c.Key}"));
						}

						var item = ScrollItemWidget.Setup(template, IsSelected, OnClick);
						item.IsDisabled = dropdown.IsDisabled;
						item.Get<LabelWidget>("LABEL").GetText = () => c.Value;
						return item;
					}

					dropdown.ShowDropDown("LABEL_DROPDOWN_TEMPLATE", option.Values.Count * 30, option.Values, SetupItem);
				};

				var label = row.GetOrNull<LabelWidget>(dropdown.Id + "_DESC");
				if (label != null)
				{
					var optionName = categoryRoot != null && option.Id is "production-duration" or "superweapon-bans" or "population-player"
						? FluentProvider.GetMessage("match-options-label-" + option.Id) : option.Name;
					if (categoryRoot != null && LobbyPosterArt.SovietConsole)
					{
						label.GetText = () => optionName;
						label.VAlign = TextVAlign.Middle;
						IosResponsiveText.Configure(label, true);
					}
					else
						label.GetText = CampaignBrowserLayout.CreateTitleGetter(() => optionName + ":",
							() => Math.Max(1, label.Bounds.Width), text => Game.Renderer.Fonts[label.Font].Measure(text).X);
					label.IsVisible = () => true;
				}
			}

			if (inlineResetButton != null && categoryRoot == null)
			{
				var resetRow = new ContainerWidget
				{
					Id = "RESET_OPTIONS_ROW",
					Bounds = new WidgetBounds(0, optionsContainer.Bounds.Height,
						dropdownRowTemplate.Bounds.Width, dropdownRowTemplate.Bounds.Height)
				};
				inlineResetButton.Bounds = new WidgetBounds(10, 25,
					Math.Max(0, resetRow.Bounds.Width / 3 - 20), 25);
				resetRow.AddChild(inlineResetButton);
				optionsContainer.AddChild(resetRow);
				optionsContainer.Bounds.Height += resetRow.Bounds.Height;
			}

			panel.ContentHeight = yMargin + optionsContainer.Bounds.Height;
			optionsContainer.Bounds.Y = yMargin;

			LayoutCategories();
			panel.ScrollToTop();
		}
	}
}
