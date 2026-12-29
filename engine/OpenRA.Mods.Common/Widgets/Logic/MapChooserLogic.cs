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
using System.IO;
using System.Linq;
using System.Text.Json;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public class MapChooserLogic : ChromeLogic
	{
		[FluentReference]
		const string AllMaps = "label-all-maps";

		[FluentReference]
		const string NoMatches = "label-no-matches";

		[FluentReference("players")]
		const string Players = "label-player-count";

		[FluentReference("author")]
		const string CreatedBy = "label-created-by";

		[FluentReference]
		const string MapSizeHuge = "label-map-size-huge";

		[FluentReference]
		const string MapSizeLarge = "label-map-size-large";

		[FluentReference]
		const string MapSizeMedium = "label-map-size-medium";

		[FluentReference]
		const string MapSizeSmall = "label-map-size-small";

		[FluentReference("count")]
		const string MapSearchingCount = "label-map-searching-count";

		[FluentReference("count")]
		const string MapUnavailableCount = "label-map-unavailable-count";

		[FluentReference("map")]
		const string MapDeletionFailed = "notification-map-deletion-failed";

		[FluentReference]
		const string DeleteMapTitle = "dialog-delete-map.title";

		[FluentReference("title")]
		const string DeleteMapPrompt = "dialog-delete-map.prompt";

		[FluentReference]
		const string DeleteMapAccept = "dialog-delete-map.confirm";

		[FluentReference]
		const string DeleteAllMapsTitle = "dialog-delete-all-maps.title";

		[FluentReference]
		const string DeleteAllMapsPrompt = "dialog-delete-all-maps.prompt";

		[FluentReference]
		const string DeleteAllMapsAccept = "dialog-delete-all-maps.confirm";

		[FluentReference]
		const string OrderMapsByPlayers = "options-order-maps.player-count";

		[FluentReference]
		const string OrderMapsByTitle = "options-order-maps.title";

		[FluentReference]
		const string OrderMapsByDate = "options-order-maps.date";

		[FluentReference]
		const string OrderMapsBySize = "options-order-maps.size";

		readonly string allMaps;

		readonly Widget widget;
		readonly DropDownButtonWidget gameModeDropdown;
		readonly ModData modData;
		readonly HashSet<string> remoteMapPool;
		readonly ScrollItemWidget itemTemplate;

		MapClassification currentTab;
		bool disposed;
		int remoteSearching = 0;
		int remoteUnavailable = 0;

		readonly Dictionary<MapClassification, ScrollPanelWidget> scrollpanels = new();

		readonly Dictionary<MapClassification, MapPreview[]> tabMaps = new();
		string[] visibleMaps;

		string selectedUid;
		readonly Action<string> onSelect;

		string category;
		string mapFilter;
		bool favoritesOnly;
		bool showAllMaps = true;
		string selectedCategoryFilter = "all";

		Func<MapPreview, long> orderByFunc;
		Size lastResolution;
		Size lastNativePointSize;
		Rectangle lastSafeBounds;
		bool SovietList => CommandCenter && LobbyPosterArt.SovietConsole;
		bool CommandCenter => widget.GetOrNull("MAPCHOOSER_CONTENT") != null;

		[ObjectCreator.UseCtor]
		internal MapChooserLogic(Widget widget, ModData modData, string initialMap, HashSet<string> remoteMapPool,
			MapClassification initialTab, Action onExit, Action<string> onSelect, MapVisibility filter)
		{
			this.widget = widget;
			this.modData = modData;
			this.onSelect = onSelect;
			this.remoteMapPool = remoteMapPool;

			allMaps = FluentProvider.GetMessage(AllMaps);

			var approving = new Action(() =>
			{
				if (onSelect == null || string.IsNullOrEmpty(selectedUid) ||
					modData.MapCache[selectedUid].Status != MapStatus.Available)
					return;

				Ui.CloseWindow();
				onSelect(selectedUid);
			});

			var canceling = new Action(() => { Ui.CloseWindow(); onExit(); });

			var okButton = widget.Get<ButtonWidget>("BUTTON_OK");
			okButton.IsDisabled = () => this.onSelect == null || string.IsNullOrEmpty(selectedUid) ||
				modData.MapCache[selectedUid].Status != MapStatus.Available;
			okButton.OnClick = approving;
			widget.Get<ButtonWidget>("BUTTON_CANCEL").OnClick = canceling;

			gameModeDropdown = widget.GetOrNull<DropDownButtonWidget>("GAMEMODE_FILTER");

			itemTemplate = widget.Get<ScrollItemWidget>("MAP_TEMPLATE");
			itemTemplate.Parent.HideChild(itemTemplate);
			ApplyIosLayout();

			SetupOrderByDropdown();
			var categoryDropdown = widget.GetOrNull<DropDownButtonWidget>("MAP_CATEGORY_FILTER");
			if (categoryDropdown != null)
			{
				categoryDropdown.GetText = () => FluentProvider.GetMessage("map-category-" + selectedCategoryFilter);
				ScrollItemWidget SetupCategory(string key, ScrollItemWidget template)
				{
					var item = ScrollItemWidget.Setup(template, () => selectedCategoryFilter == key, () =>
					{
						selectedCategoryFilter = key;
						EnumerateMaps(currentTab);
					});
					item.Get<LabelWidget>("LABEL").GetText = () => FluentProvider.GetMessage("map-category-" + key);
					return item;
				}
				categoryDropdown.OnMouseDown = _ => categoryDropdown.ShowDropDown(
					"LABEL_DROPDOWN_TEMPLATE", 400, MapCategoryFilter.Keys, SetupCategory);
			}

			var favorites = widget.GetOrNull<ButtonWidget>("FAVORITES_FILTER");
			if (favorites != null)
			{
				favorites.IsHighlighted = () => favoritesOnly;
				favorites.IsVisible = () => remoteMapPool == null;
				favorites.OnClick = () => { favoritesOnly = true; showAllMaps = false; EnumerateMaps(currentTab); };
			}
			var allTabButton = widget.GetOrNull<ButtonWidget>("ALL_MAPS_TAB_BUTTON");
			if (allTabButton != null)
			{
				allTabButton.IsHighlighted = () => showAllMaps && !favoritesOnly;
				allTabButton.IsVisible = () => remoteMapPool == null;
				allTabButton.OnClick = () => { showAllMaps = true; favoritesOnly = false; EnumerateMaps(currentTab); };
			}
			var favoriteToggle = widget.GetOrNull<ButtonWidget>("FAVORITE_TOGGLE");
			if (favoriteToggle != null)
			{
				favoriteToggle.IsDisabled = () => string.IsNullOrEmpty(selectedUid);
				if (SovietList)
					favoriteToggle.IsVisible = () => !string.IsNullOrEmpty(selectedUid);
				ConfigureFavoriteIcon(favoriteToggle, () => Game.Settings.Game.FavoriteMaps.Contains(selectedUid));
				favoriteToggle.OnClick = () =>
				{
					if (string.IsNullOrEmpty(selectedUid)) return;
					var saved = Game.Settings.Game.FavoriteMaps.ToHashSet(StringComparer.Ordinal);
					if (!saved.Remove(selectedUid)) saved.Add(selectedUid);
					Game.Settings.Game.FavoriteMaps = saved.OrderBy(uid => uid, StringComparer.Ordinal).ToArray();
					Game.Settings.Save();
					EnumerateMaps(currentTab);
				};
			}
			var mapFilterInput = widget.GetOrNull<TextFieldWidget>("MAPFILTER_INPUT");
			if (mapFilterInput != null)
			{

				mapFilterInput.OnEscKey = _ =>
				{
					if (mapFilterInput.Text.Length == 0)
						canceling();
					else
					{
						mapFilter = mapFilterInput.Text = null;
						EnumerateMaps(currentTab);
					}

					return true;
				};
				mapFilterInput.OnEnterKey = _ => { approving(); return true; };
				mapFilterInput.OnTextEdited = () =>
				{
					mapFilter = mapFilterInput.Text;
					EnumerateMaps(currentTab);
				};
			}

			var randomMapButton = widget.GetOrNull<ButtonWidget>("RANDOMMAP_BUTTON");
			if (randomMapButton != null)
			{
				randomMapButton.OnClick = () =>
				{
					var uid = visibleMaps.Random(Game.CosmeticRandom);
					selectedUid = uid;
					scrollpanels[currentTab].ScrollToItem(uid, smooth: true);
				};
				randomMapButton.IsDisabled = () => visibleMaps == null || visibleMaps.Length == 0;
			}

			BindSequentialButton("PREVIOUS_MAP_BUTTON", -1);
			BindSequentialButton("NEXT_MAP_BUTTON", 1);
			BindSequentialButton("PREVIEW_PREVIOUS_MAP", -1);
			BindSequentialButton("PREVIEW_NEXT_MAP", 1);

			widget.Get<MapPreviewWidget>("SELECTED_MAP_PREVIEW").OnPreviewSwipe = SelectAdjacentMap;

			void SelectAdjacentMap(int direction)
			{
				var uid = AdjacentVisibleMap(visibleMaps, selectedUid, direction);
				if (uid == null)
					return;
				selectedUid = uid;
				scrollpanels[currentTab].ScrollToItem(uid, smooth: true);
			}

			void BindSequentialButton(string id, int direction)
			{
				var button = widget.GetOrNull<ButtonWidget>(id);
				if (button == null)
					return;
				var paging = CommandCenter && (id == "PREVIOUS_MAP_BUTTON" || id == "NEXT_MAP_BUTTON");
				button.IsDisabled = () => paging
					? visibleMaps == null || (direction < 0 ? scrollpanels[currentTab].ScrolledToTop : scrollpanels[currentTab].ScrolledToBottom)
					: AdjacentVisibleMap(visibleMaps, selectedUid, direction) == null;
				button.OnClick = () =>
				{
					if (paging)
					{
						scrollpanels[currentTab].ScrollByPage(direction);
						return;
					}

					SelectAdjacentMap(direction);
				};
			}

			var deleteMapButton = widget.Get<ButtonWidget>("DELETE_MAP_BUTTON");
			deleteMapButton.IsDisabled = () => currentTab != MapClassification.User || selectedUid == null || modData.MapCache[selectedUid].Class != MapClassification.User;
			deleteMapButton.IsVisible = () => currentTab == MapClassification.User;
			deleteMapButton.OnClick = () =>
			{
				DeleteOneMap(selectedUid, newUid =>
				{
					RefreshMaps(currentTab, filter);
					EnumerateMaps(currentTab);
					(currentTab, selectedUid) = ChooseVisibleSelection(tabMaps, newUid, currentTab);
					SwitchTab(currentTab);
				});
			};

			var deleteAllMapsButton = widget.Get<ButtonWidget>("DELETE_ALL_MAPS_BUTTON");
			deleteAllMapsButton.IsVisible = () => currentTab == MapClassification.User;
			deleteAllMapsButton.OnClick = () =>
			{
				DeleteAllMaps(visibleMaps, (string newUid) =>
				{
					RefreshMaps(currentTab, filter);
					EnumerateMaps(currentTab);
					(currentTab, selectedUid) = ChooseVisibleSelection(tabMaps, newUid, currentTab);
					SwitchTab(currentTab);
				});
			};

			var remoteMapLabel = widget.Get<LabelWidget>("REMOTE_MAP_LABEL");
			var remoteMapText = new CachedTransform<(int Searching, int Unavailable), string>(counts =>
			{
				if (counts.Searching > 0)
					return FluentProvider.GetMessage(MapSearchingCount, "count", counts.Searching);

				return FluentProvider.GetMessage(MapUnavailableCount, "count", counts.Unavailable);
			});

			remoteMapLabel.IsVisible = () => remoteMapPool != null && (remoteSearching > 0 || remoteUnavailable > 0);
			remoteMapLabel.GetText = () => remoteMapText.Update((remoteSearching, remoteUnavailable));

			// SetupMapTab (through RefreshMap) depends on the map search having already started
			if (remoteMapPool != null && Game.Settings.Game.AllowDownloading)
			{
				var services = modData.Manifest.Get<WebServices>();
				modData.MapCache.QueryRemoteMapDetails(services.MapRepository, remoteMapPool);
			}

			SetupMapTab(MapClassification.User, filter, "USER_MAPS_TAB_BUTTON", "USER_MAPS_TAB");
			SetupMapTab(MapClassification.System, filter, "SYSTEM_MAPS_TAB_BUTTON", "SYSTEM_MAPS_TAB");
			SetupMapTab(MapClassification.Remote, filter, "REMOTE_MAPS_TAB_BUTTON", "REMOTE_MAPS_TAB");
			ApplyIosLayout();

			// System and user map tabs are hidden when the server forces a restricted pool
			if (remoteMapPool != null)
			{
				currentTab = MapClassification.Remote;
				selectedUid = initialMap;
			}
			else
				(currentTab, selectedUid) = ChooseVisibleSelection(tabMaps, initialMap, initialTab);

			EnumerateMaps(currentTab);
			BindSelectedMap();
		}

		public override void Tick()
		{
			if (!Platform.IsIOS && !CommandCenter)
				return;

			var resolution = Game.Renderer.Resolution;
			var snapshot = SovietOnlineLayout.Screen(resolution);
			if (resolution == lastResolution && snapshot.NativePointSize == lastNativePointSize &&
				snapshot.SafeBounds == lastSafeBounds)
				return;

			ApplyIosLayout();
			if (scrollpanels.ContainsKey(currentTab))
				EnumerateMaps(currentTab);
		}


		static void ConfigureFavoriteIcon(ButtonWidget button, Func<bool> isFavorite, bool alignTopRight = false)
		{
			button.GetText = () => "";
			var icon = new ImageWidget { ImageName = "icon", StretchToFit = true, ClickThrough = true };
			icon.GetImageCollection = () => isFavorite() ? "map-browser-favorite-gold" : "map-browser-favorite-silver";
			icon.IsVisible = () =>
			{
				var size = Math.Max(1, Math.Min(28, Math.Min(button.Bounds.Width, button.Bounds.Height) - 8));
				icon.Bounds = alignTopRight
					? new WidgetBounds(button.Bounds.Width - size - 3, 3, size, size)
					: new WidgetBounds((button.Bounds.Width - size) / 2, (button.Bounds.Height - size) / 2, size, size);
				return true;
			};
			button.AddChild(icon);
		}

		void ApplyIosLayout()
		{
			if (!Platform.IsIOS && !CommandCenter)
				return;

			var resolution = Game.Renderer.Resolution;
			var snapshot = SovietOnlineLayout.Screen(resolution);
			var layout = SovietList ? IosMapChooserLayout.SovietList(snapshot) :
				IosMapChooserLayout.Create(snapshot, CommandCenter, useMobileSurface: Platform.IsIOS);
			widget.Bounds = CommandCenter ? new WidgetBounds(0, 0, resolution.Width, resolution.Height) : Bounds(layout.Panel);
			if (CommandCenter)
				widget.Get("MAPCHOOSER_CONTENT").Bounds = Bounds(layout.Panel);
			var searchLabel = widget.Get<LabelWidget>("MAPCHOOSER_TITLE");
			if (CommandCenter)
			{
				searchLabel.GetText = () => FluentProvider.GetMessage("label-mapchooser-panel-title");
				searchLabel.Bounds = layout.UsesList ? Bounds(layout.Title) : new WidgetBounds(resolution.Width * 38 / 100 - layout.Panel.X,
					resolution.Height * 2 / 100 - layout.Panel.Y, resolution.Width * 24 / 100, resolution.Height * 5 / 100);
				widget.Get("MAPFILTER_INPUT").Bounds = Bounds(layout.Search);
				var hint = widget.GetOrNull("MAP_SEARCH_HINT");
				if (hint != null)
				{
					hint.Bounds = new WidgetBounds(layout.Search.X + layout.MinimumTarget, layout.Search.Y,
						Math.Max(1, layout.Search.Width - layout.MinimumTarget - Math.Max(6, layout.Panel.Width * 12 / 1600)), layout.Search.Height);
					hint.IsVisible = () => string.IsNullOrEmpty(widget.Get<TextFieldWidget>("MAPFILTER_INPUT").Text);
				}
	
				widget.Get("FAVORITES_FILTER").Bounds = Bounds(layout.FavoritesTab);
				widget.Get("FAVORITE_TOGGLE").Bounds = Bounds(layout.FavoriteAction);
				var allTab = widget.GetOrNull<ButtonWidget>("ALL_MAPS_TAB_BUTTON");
				if (allTab != null) allTab.Bounds = Bounds(layout.AllTab);
				var resultCount = widget.GetOrNull<LabelWidget>("MAP_RESULT_COUNT");
				if (resultCount != null)
				{
					resultCount.Bounds = Bounds(layout.ResultCount);
					resultCount.IsVisible = () => remoteMapPool == null;
					resultCount.GetText = () => FluentProvider.GetMessage("map-browser-result-count", "count", visibleMaps?.Length ?? 0);
				}
			}
			else
				searchLabel.Bounds = Bounds(layout.Title);

			widget.Get<ButtonWidget>("SYSTEM_MAPS_TAB_BUTTON").Bounds = Bounds(layout.SystemTab);
			widget.Get<ButtonWidget>("REMOTE_MAPS_TAB_BUTTON").Bounds = Bounds(layout.RemoteTab);
			widget.Get<ButtonWidget>("USER_MAPS_TAB_BUTTON").Bounds = Bounds(layout.UserTab);
			widget.Get<LabelWidget>("REMOTE_MAP_LABEL").Bounds = Bounds(layout.RemoteStatus);
			var previous = widget.GetOrNull("PREVIOUS_MAP_BUTTON");
			var next = widget.GetOrNull("NEXT_MAP_BUTTON");
			if (previous != null) previous.Bounds = Bounds(layout.PreviousMap);
			if (next != null) next.Bounds = Bounds(layout.NextMap);

			var gridFrame = widget.GetOrNull("MAP_GRID_FRAME");
			if (gridFrame != null) gridFrame.Bounds = Bounds(layout.MapPane);
			var panes = widget.Get<ContainerWidget>("MAP_TAB_PANES");
			panes.Bounds = Bounds(layout.MapPane);
			foreach (var id in new[] { "SYSTEM_MAPS_TAB", "REMOTE_MAPS_TAB", "USER_MAPS_TAB" })
			{
				var tab = panes.Get<ContainerWidget>(id);
				tab.Bounds = new WidgetBounds(0, 0, layout.MapPane.Width, layout.MapPane.Height);
				var list = tab.Get<ScrollPanelWidget>("MAP_LIST");
				list.Bounds = new WidgetBounds(0, 0, layout.MapPane.Width, layout.MapPane.Height);
				list.ScrollbarWidth = layout.ScrollbarWidth;
				list.MinimumThumbSize = Math.Max(list.MinimumThumbSize, layout.MinimumTarget);
				list.ContentDragThreshold = snapshot.LogicalPoints(8);
				list.EnableContentDragging = true;
				if (CommandCenter)
				{
					list.ScrollBar = ScrollBar.Right;
					list.EnableInertialScrolling = true;
					list.ItemSpacing = layout.UsesList ? layout.Gap : Math.Max(6, layout.Panel.Width * 12 / 1600);
					list.TopBottomSpacing = layout.UsesList ? layout.Gap / 2 : list.ItemSpacing;
				}
			}

			var filters = widget.Get<ContainerWidget>("FILTER_ORDER_CONTROLS");
			filters.Bounds = Bounds(layout.FilterRow);
			if (CommandCenter)
			{
				filters.IsVisible = () => true;
				foreach (var id in new[] { "FILTER_DESC", "FILTER_DESC_JOINER", "ORDERBY_LABEL" })
					filters.Get(id).IsVisible = () => false;
			}
			filters.Get<LabelWidget>("FILTER_DESC").Bounds = LocalBounds(layout.FilterLabel, layout.FilterRow);
			var filterControl = filters.GetOrNull("MAP_CATEGORY_FILTER") ?? filters.Get("MAPFILTER_INPUT");
			filterControl.Bounds = LocalBounds(layout.FilterInput, layout.FilterRow);
			filters.Get<LabelWidget>("FILTER_DESC_JOINER").Bounds = LocalBounds(layout.FilterJoiner, layout.FilterRow);
			filters.Get<DropDownButtonWidget>("GAMEMODE_FILTER").Bounds = LocalBounds(layout.GameModeFilter, layout.FilterRow);
			filters.Get<LabelWidget>("ORDERBY_LABEL").Bounds = LocalBounds(layout.OrderByLabel, layout.FilterRow);
			filters.Get<DropDownButtonWidget>("ORDERBY").Bounds = LocalBounds(layout.OrderBy, layout.FilterRow);

			var footerIds = new[]
			{
				"RANDOMMAP_BUTTON", "DELETE_MAP_BUTTON", "DELETE_ALL_MAPS_BUTTON", "BUTTON_OK", "BUTTON_CANCEL"
			};
			for (var i = 0; i < footerIds.Length; i++)
				widget.Get<ButtonWidget>(footerIds[i]).Bounds = Bounds(layout.FooterButtonBounds(i));

			IosTouchMenuLogic.ApplyIosFonts(widget);
			if (CommandCenter)
			{
				LobbyLogic.ApplySovietLobbyStyle(widget, Platform.IsIOS);
				LobbyLogic.ApplySovietLobbyStyle(itemTemplate, Platform.IsIOS);
				foreach (var arrow in new[] { previous, next }.OfType<ButtonWidget>())
				{
					arrow.Background = "map-browser-control";
					arrow.GetText = () => FluentProvider.GetMessage(arrow == previous ? "map-browser-previous-page" : "map-browser-next-page");
					arrow.Font = Platform.IsIOS ? "IosTitle" : "SettingsTitle";
				}
				var compactTypography = layout.Panel.Width < 1300;
				foreach (var label in widget.Children.SelectMany(Descendants).OfType<LabelWidget>())
					label.Font = compactTypography ? "MapBrowserText" : "MapBrowserWideText";
				foreach (var button in widget.Children.SelectMany(Descendants).OfType<ButtonWidget>())
				{
					button.Font = compactTypography ? "MapBrowserText" : "MapBrowserWideText";
					if (!string.IsNullOrEmpty(button.Background)) button.Background = "map-browser-control";
				}
				widget.Get<ButtonWidget>("BUTTON_OK").Background = "map-browser-primary";
				widget.Get<LabelWidget>("MAPCHOOSER_TITLE").Font = compactTypography ? "MapBrowserTitle" : "IosTitle";
				widget.Get<LabelWidget>("SELECTED_MAP_TITLE").Font = compactTypography ? "MapBrowserTitle" : "IosTitle";
				var pageNumber = widget.GetOrNull<LabelWidget>("MAP_PAGE_NUMBER");
				if (pageNumber != null)
				{
					pageNumber.Bounds = Bounds(layout.PageNumber);
					pageNumber.GetText = () =>
					{
						var pages = Math.Max(1, ((visibleMaps?.Length ?? 0) + layout.MapsPerPage - 1) / layout.MapsPerPage);
						var page = scrollpanels.TryGetValue(currentTab, out var panel) ? panel.VisiblePage + 1 : 1;
						return $"{Math.Clamp(page, 1, pages)} / {pages}";
					};
				}
				widget.Get<ButtonWidget>("FAVORITE_TOGGLE").Background = null;
				widget.Get<BackgroundWidget>("SELECTED_MAP_PANEL").Background = "map-browser-panel";
				widget.Get<BackgroundWidget>("MAP_GRID_FRAME").Background = "map-browser-panel";
				var search = widget.Get<TextFieldWidget>("MAPFILTER_INPUT");
				search.Background = "map-browser-control";
				search.Font = compactTypography ? "MapBrowserText" : "MapBrowserWideText";
				search.LeftMargin = layout.MinimumTarget;
				var searchIcon = widget.Get<ImageWidget>("MAP_SEARCH_ICON");
				var iconSize = Math.Max(18, layout.MinimumTarget / 2);
				searchIcon.Bounds = new WidgetBounds(layout.Search.X + (layout.MinimumTarget - iconSize) / 2,
					layout.Search.Y + (layout.Search.Height - iconSize) / 2, iconSize, iconSize);
				widget.Get<ButtonWidget>("FAVORITES_FILTER").GetText = () => FluentProvider.GetMessage("map-browser-favorites");
				var footerFrame = widget.Get<BackgroundWidget>("MAP_FOOTER_FRAME");
				footerFrame.Background = "map-browser-panel";
				footerFrame.Bounds = new WidgetBounds(layout.MapPane.X, layout.Footer.Y - Math.Max(6, layout.Panel.Width * 12 / 1600),
					layout.MapPane.Width + Math.Max(6, layout.Panel.Width * 12 / 1600) + layout.SelectedMap.Width, layout.Footer.Height + 2 * Math.Max(6, layout.Panel.Width * 12 / 1600));
				var divider = widget.Get("MAP_DETAILS_DIVIDER");
				divider.Bounds = new WidgetBounds(layout.SelectedPreview.X, layout.SelectedDetails.Y,
					layout.SelectedPreview.Width, 1);

				foreach (var list in scrollpanels.Values) list.Background = null;
				widget.Get("BROWSER_TOOLS").IsVisible = () => false;
				widget.Get("BROWSER_TOOLS_PANEL").IsVisible = () => false;
				foreach (var id in new[] { "RANDOMMAP_BUTTON", "DELETE_MAP_BUTTON", "DELETE_ALL_MAPS_BUTTON", "GAMEMODE_FILTER", "ORDERBY" })
					widget.Get(id).IsVisible = () => false;
				filters.Bounds = new WidgetBounds(layout.ResultCount.X, layout.Footer.Y,
					Math.Max(layout.MinimumTarget, layout.MapPane.Right - layout.ResultCount.X), layout.MinimumTarget);
				filterControl.Bounds = new WidgetBounds(0, 0, filters.Bounds.Width, filters.Bounds.Height);
				widget.Get("MAP_RESULT_COUNT").IsVisible = () => false;
				LayoutMapCard(itemTemplate, layout);
				widget.Get("SELECTED_MAP_PANEL").Bounds = Bounds(layout.SelectedMap);
				widget.Get("SELECTED_MAP_PREVIEW").Bounds = Bounds(layout.SelectedPreview);
				widget.Get("SELECTED_MAP_TITLE").Bounds = Bounds(layout.SelectedTitle);
				widget.Get("SELECTED_MAP_DETAILS").Bounds = Bounds(layout.SelectedDetails);
				widget.Get("SELECTED_MAP_AUTHOR").Bounds = Bounds(layout.SelectedAuthor);
				widget.Get("PREVIEW_PREVIOUS_MAP").Bounds = Bounds(layout.PreviewPreviousMap);
				widget.Get("PREVIEW_NEXT_MAP").Bounds = Bounds(layout.PreviewNextMap);
				widget.Get("SELECTED_MAP_TITLE").IsVisible = () => true;
				widget.Get("SELECTED_MAP_AUTHOR").IsVisible = () => false;
				if (layout.UsesList)
					ApplyConsole(layout);
			}

			lastResolution = resolution;
			lastNativePointSize = snapshot.NativePointSize;
			lastSafeBounds = snapshot.SafeBounds;
		}

		void ApplyConsole(IosMapChooserLayout layout)
		{
			var compact = layout.Panel.Width < 1000;
			var font = compact ? "SettingsBold" : "BigBold";
			var content = widget.Get("MAPCHOOSER_CONTENT");
			var title = widget.Get<LabelWidget>("MAPCHOOSER_TITLE");
			SovietOnlineLayout.Plate(content, "CONSOLE_TITLE_PLATE", title.Bounds, SovietOnlineLayout.Header);
			title.Font = layout.Title.Height < 36 ? "SettingsBold" : "BigBold";
			title.CenterVerticallyOnGlyphs = true;
			title.TextColor = Color.White;
			widget.Get<BackgroundWidget>("MAP_FOOTER_FRAME").Background = "";
			widget.Get<BackgroundWidget>("MAP_GRID_FRAME").Background = "soviet-console-panel";
			var selected = widget.Get<BackgroundWidget>("SELECTED_MAP_PANEL");
			selected.Background = "soviet-console-panel";
			selected.Get<LabelWidget>("SELECTED_MAP_TITLE").Font = font;
			selected.Get<LabelWidget>("SELECTED_MAP_DETAILS").Font = compact ? "MapBrowserCard" : "SettingsBold";
			selected.Get("MAP_DETAILS_DIVIDER").IsVisible = () => false;
			var search = content.Get<TextFieldWidget>("MAPFILTER_INPUT");
			search.Background = "soviet-console-card";
			var hint = content.Get<LabelWidget>("MAP_SEARCH_HINT");
			hint.Font = "MapBrowserCard";
			hint.GetText = () => WidgetUtils.TruncateText(FluentProvider.GetMessage("map-browser-search-hint"),
				hint.Bounds.Width, Game.Renderer.Fonts[hint.Font]);
			foreach (var list in scrollpanels.Values)
			{
				list.Button = "soviet-console-control";
				list.ScrollBarBackground = "soviet-console-card";
			}

			foreach (var id in new[] { "ALL_MAPS_TAB_BUTTON", "SYSTEM_MAPS_TAB_BUTTON", "USER_MAPS_TAB_BUTTON",
				"REMOTE_MAPS_TAB_BUTTON", "FAVORITES_FILTER", "BUTTON_CANCEL", "BUTTON_OK", "PREVIOUS_MAP_BUTTON",
				"NEXT_MAP_BUTTON", "PREVIEW_PREVIOUS_MAP", "PREVIEW_NEXT_MAP", "MAP_CATEGORY_FILTER" })
			{
				var button = widget.Get<ButtonWidget>(id);
				button.Background = id == "BUTTON_OK" ? "soviet-console-primary" : "soviet-console-control";
				button.VisualHeight = 0;
				button.Font = font;
				button.TextColor = Color.White;
				if (id is "PREVIOUS_MAP_BUTTON" or "NEXT_MAP_BUTTON" or "PREVIEW_PREVIOUS_MAP" or "PREVIEW_NEXT_MAP")
				{
					button.Font = "MapBrowserTitle";
					button.GetText = () => id.Contains("PREVIOUS", StringComparison.Ordinal) ? "‹" : "›";
				}
				else if (button is DropDownButtonWidget dropdown)
				{
					button.Font = compact ? "MapBrowserCard" : "SettingsBold";
					dropdown.PreparePanel = SovietOnlineLayout.Skin;
					button.TruncateLabel = true;
				}
				else
				{
					var text = button.GetText() ?? "";
					if (Game.Renderer.Fonts[button.Font].Measure(text).X > button.Bounds.Width - 16)
						button.Font = Game.Renderer.Fonts["SettingsBold"].Measure(text).X <= button.Bounds.Width - 16 ? "SettingsBold" : "Bold";
					button.TruncateLabel = true;
				}
			}

			var empty = content.Get<LabelWidget>("MAP_RESULT_COUNT");
			PlaceEmptyResult(content, empty);
			empty.Bounds = Bounds(layout.MapPane);
			empty.Align = TextAlign.Center;
			empty.VAlign = TextVAlign.Middle;
			empty.Font = font;
			empty.IsVisible = () => visibleMaps?.Length == 0 && remoteSearching == 0;
			var page = content.Get<LabelWidget>("MAP_PAGE_NUMBER");
			page.Font = compact ? "MapBrowserCard" : "SettingsBold";
			var zoom = selected.GetOrNull<ButtonWidget>("MAP_ZOOM");
			if (zoom == null)
			{
				zoom = new ButtonWidget(modData)
				{
					Id = "MAP_ZOOM", Background = "soviet-console-control", GetText = () => "",
					IsVisible = () => !string.IsNullOrEmpty(selectedUid) && modData.MapCache[selectedUid].Status == MapStatus.Available,
					OnClick = ExpandMap
				};
				zoom.AddChild(new ImageWidget
				{
					ImageCollection = "tactical-radar-tools", ImageName = "magnifier", StretchToFit = true, ClickThrough = true
				});
				selected.AddChild(zoom);
			}

			zoom.Background = SovietOnlineLayout.Control;
			zoom.VisualHeight = 0;
			zoom.Bounds = Bounds(layout.PreviewZoom);
			var side = zoom.Bounds.Width / 2;
			zoom.Children[0].Bounds = new WidgetBounds(side / 2, side / 2, side, side);
		}

		// The shared template puts the count before the opaque list frame.
		// Move only the Soviet empty state, preserving the order of later controls.
		internal static void PlaceEmptyResult(Widget content, Widget empty)
		{
			var panes = content.Get("MAP_TAB_PANES");
			var children = content.Children;
			if (children.IndexOf(empty) < children.IndexOf(panes))
			{
				children.Remove(empty);
				children.Insert(children.IndexOf(panes) + 1, empty);
			}

			empty.IgnoreMouseOver = true;
		}

		void ExpandMap()
		{
			if (string.IsNullOrEmpty(selectedUid) || widget.GetOrNull("EXPANDED_MAP") != null)
				return;

			var map = modData.MapCache[selectedUid];
			if (map.Status != MapStatus.Available)
				return;

			var modal = new LobbyPosterModalWidget { Id = "EXPANDED_MAP", CloseOnClickOutside = false };
			modal.Close = () => widget.RemoveChild(modal);
			var surface = new BackgroundWidget { Background = "soviet-console-card" };
			var preview = new MapPreviewWidget { Preview = () => map, ShowTerrain = true };
			var back = new ButtonWidget(modData)
			{
				Id = "MAP_ZOOM_BACK", Background = "soviet-console-control", Font = "SettingsBold",
				GetText = () => FluentProvider.GetMessage("button-back"), OnClick = modal.Close
			};
			modal.AddChild(surface);
			modal.AddChild(preview);
			modal.AddChild(back);
			modal.Refresh = () =>
			{
				var snapshot = SovietOnlineLayout.Screen(Game.Renderer.Resolution);
				var safe = IosTouchDialogLayout.Inset(snapshot.SafeBounds, snapshot.LogicalPoints(8));
				var height = snapshot.LogicalPoints(48);
				var width = Math.Min(safe.Width, 3 * height);
				surface.Bounds = modal.Bounds = new WidgetBounds(0, 0, widget.Bounds.Width, widget.Bounds.Height);
				preview.Bounds = new WidgetBounds(safe.X, safe.Y, safe.Width, Math.Max(1, safe.Height - height - 4));
				back.Bounds = new WidgetBounds(safe.X + (safe.Width - width) / 2, safe.Bottom - height, width, height);
			};
			modal.Refresh();
			widget.AddChild(modal);
		}

		static IEnumerable<Widget> Descendants(Widget root)
		{
			yield return root;
			foreach (var child in root.Children.SelectMany(Descendants))
				yield return child;
		}

		internal static void LayoutMapCard(Widget row, IosMapChooserLayout layout)
		{
			row.Bounds = new WidgetBounds(0, 0, layout.CardWidth, layout.CardHeight);
			if (layout.UsesList)
			{
				((ScrollItemWidget)row).SetBackground("soviet-console-card");
				row.Get("PREVIEW").Bounds = Bounds(layout.CardPreview);
				var name = row.Get<LabelWidget>("TITLE");
				name.Bounds = Bounds(layout.CardTitle);
				name.WordWrap = false;
				name.Align = TextAlign.Left;
				name.Font = layout.CardWidth < 330 ? "MapBrowserCard" : layout.CardWidth < 510 ? "SettingsBold" : "BigBold";
				var count = row.Get<LabelWidget>("DETAILS");
				count.Bounds = Bounds(layout.CardPlayerCount);
				count.Font = layout.CardWidth < 510 ? "MapBrowserCard" : "SettingsBold";
				var favorite = row.Get<ButtonWidget>("CARD_FAVORITE");
				favorite.Background = null;
				favorite.Bounds = Bounds(layout.CardFavorite);
				return;
			}

			if (row is ScrollItemWidget card) card.SetBackground("map-browser-card");
			foreach (var label in Descendants(row).OfType<LabelWidget>()) label.Font = layout.CardWidth < 180 ? "Small" : layout.CardWidth < 280 ? "MapBrowserCard" : "MapBrowserWideText";
			row.Get("PREVIEW").Bounds = Bounds(layout.CardPreview);
			row.Get("DETAILS").Bounds = Bounds(layout.CardPlayerCount);
			var star = row.GetOrNull<ButtonWidget>("CARD_FAVORITE");
			if (star != null)
			{
				star.Background = null;
				star.VisualHeight = 0;
				var size = Math.Min(layout.MinimumTarget, Math.Min(layout.CardPreview.Width, layout.CardPreview.Height));
				star.Bounds = new WidgetBounds(layout.CardWidth - layout.CardPreview.Left - size, layout.CardPreview.Top, size, size);
			}

			row.Get<LabelWidget>("DETAILS").Align = TextAlign.Center;
			var title = row.GetOrNull<LabelWidget>("TITLE");
			if (title != null)
			{
				title.Bounds = Bounds(layout.CardTitle);
				title.Font = layout.CardWidth < 180 ? "Small" : layout.CardWidth < 280 ? "MapBrowserCard" : "MapBrowserWideText";
				title.Align = TextAlign.Center;
				title.AlignIndividualLines = true;
				title.WordWrap = true;
				title.IsVisible = () => true;
			}

			row.Get<LabelWidget>("DETAILS").Font = layout.CardWidth < 180 ? "Small" : layout.CardWidth < 280 ? "MapBrowserCard" : "MapBrowserWideText";
			foreach (var id in new[] { "AUTHOR", "SIZE" })
			{
				var label = row.GetOrNull(id);
				if (label != null)
					label.IsVisible = () => false;
			}
		}

		internal static string MapCardCaption(string playerCount, string mapTitle) =>
			string.IsNullOrWhiteSpace(mapTitle) ? playerCount : $"{playerCount}  {mapTitle}";

		string DisplayMapTitle(MapPreview map) => ImportedTitle(map) ?? modData.Manifest.Get<ReplayMapTitleCatalog>().DisplayTitle(map);

		void BindSelectedMap()
		{
			if (!CommandCenter)
				return;

			MapPreview Selected() => string.IsNullOrEmpty(selectedUid) ? null : modData.MapCache[selectedUid];
			widget.Get<MapPreviewWidget>("SELECTED_MAP_PREVIEW").Preview = Selected;
			void Bind(string id, Func<MapPreview, string> text)
			{
				var label = widget.Get<LabelWithTooltipWidget>(id);
				var cache = ResponsiveTextCache.WithTooltip(label);
				label.GetText = () => cache.Update(Selected() is MapPreview map ? text(map) : "",
					label.Bounds.Width, Game.Renderer.Fonts[label.Font]);
			}

			Bind("SELECTED_MAP_TITLE", map => DisplayMapTitle(map));
			Bind("SELECTED_MAP_DETAILS", map => FluentProvider.GetMessage("map-browser-player-count", "count", map.PlayerCount) + " · " +
				FluentProvider.GetMessage(DisplayClassification(map.Class, map.Author, map.PackageName) == MapClassification.System ? "button-mapchooser-panel-system-maps-tab" : "button-mapchooser-panel-third-party-maps-tab"));
			Bind("SELECTED_MAP_AUTHOR", map => string.IsNullOrEmpty(map.Author) ? "" :
				FluentProvider.GetMessage(CreatedBy, "author", DisplayAuthor(map.Author)));
		}

		static WidgetBounds Bounds(Rectangle rectangle) =>
			new(rectangle.X, rectangle.Y, rectangle.Width, rectangle.Height);

		static WidgetBounds LocalBounds(Rectangle rectangle, Rectangle parent) =>
			new(rectangle.X - parent.X, rectangle.Y - parent.Y, rectangle.Width, rectangle.Height);

		internal static string AdjacentVisibleMap(string[] maps, string currentUid, int direction)
		{
			if (maps == null || maps.Length == 0)
				return null;
			var index = Array.IndexOf(maps, currentUid);
			var target = index < 0 ? (direction > 0 ? 0 : maps.Length - 1) : index + direction;
			return target >= 0 && target < maps.Length ? maps[target] : null;
		}

		// Select only from the chooser's filtered pool: cache entries can be stale,
		// hidden test maps, or excluded by this window's visibility filter.
		internal static (MapClassification Tab, string Uid) ChooseVisibleSelection(
			IReadOnlyDictionary<MapClassification, MapPreview[]> maps, string initialUid, MapClassification preferredTab)
		{
			if (!string.IsNullOrEmpty(initialUid))
				foreach (var pair in maps)
					if (pair.Value.Any(m => m.Uid == initialUid))
						return (pair.Key, initialUid);

			if (maps.TryGetValue(preferredTab, out var preferred) && preferred.Length > 0)
				return (preferredTab, preferred[0].Uid);

			foreach (var pair in maps)
				if (pair.Value.Length > 0)
					return (pair.Key, pair.Value[0].Uid);

			return (maps.ContainsKey(preferredTab) ? preferredTab : MapClassification.System, null);
		}

		void SwitchTab(MapClassification tab)
		{
			if (!tabMaps.ContainsKey(tab))
				(currentTab, selectedUid) = ChooseVisibleSelection(tabMaps, selectedUid, MapClassification.System);
			else
				currentTab = tab;
			showAllMaps = false;
			favoritesOnly = false;
			EnumerateMaps(currentTab);
		}

		public static bool IsInternalTestMap(string title, string author) =>
			author == "NUKE HOUR" && title != null && (title == "NUKE HOUR Crates Lab" ||
				title == "NUKE HOUR Infantry Lab" || title == "NUKE HOUR Vehicles Lab" ||
				title == "NUKE HOUR Hidden Heroes Test Field");

		public static bool IsProjectMap(string author) =>
			string.Equals(author?.Trim(), "Nuke Hour", StringComparison.OrdinalIgnoreCase);

		// Converted retail and imported maps share the same writable directory.
		public static MapClassification DisplayClassification(MapClassification storage, string author, string packageName = null)
		{
			if (storage == MapClassification.Remote)
				return storage;

			var name = Path.GetFileName(packageName ?? string.Empty);
			if (storage == MapClassification.User && (name.StartsWith("third-party-", StringComparison.OrdinalIgnoreCase) ||
				name.StartsWith("user-", StringComparison.OrdinalIgnoreCase)))
				return MapClassification.User;

			return IsProjectMap(author) ? MapClassification.User : MapClassification.System;
		}

		readonly Dictionary<string, string> importedTitles = new(StringComparer.OrdinalIgnoreCase);

		string ImportedTitle(MapPreview map)
		{
			if (map.Class != MapClassification.User || string.IsNullOrEmpty(map.PackageName))
				return null;

			var stem = Path.GetFileNameWithoutExtension(map.PackageName);
			const string prefix = "third-party-";
			if (stem.Length != prefix.Length + 64 || !stem.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
				return null;

			if (!importedTitles.TryGetValue(stem, out var title))
				importedTitles[stem] = title = ReadImportedTitle(Platform.SupportDir, stem[prefix.Length..]);

			return title;
		}

		internal static string ReadImportedTitle(string support, string hash)
		{
			if (hash.Length != 64 || !hash.All(Uri.IsHexDigit))
				return null;

			// SourceName is first. Never load the potentially multi-MB compatibility log.
			try
			{
				using var file = File.OpenRead(Path.Combine(support, "Content", "ra2-third-party-maps-v1", "accepted", hash + ".json"));
				var buffer = new byte[8192];
				var count = 0;
				while (count < buffer.Length)
				{
					var n = file.Read(buffer, count, buffer.Length - count);
					if (n == 0)
						break;

					count += n;
				}

				var reader = new Utf8JsonReader(buffer.AsSpan(0, count), false, default);
				if (reader.Read() && reader.TokenType == JsonTokenType.StartObject &&
					reader.Read() && reader.TokenType == JsonTokenType.PropertyName && reader.ValueTextEquals("SourceName") &&
					reader.Read() && reader.TokenType == JsonTokenType.String)
				{
					var title = Path.GetFileNameWithoutExtension(reader.GetString().Replace((char)92, '/'));
					if (!string.IsNullOrWhiteSpace(title) && !title.Any(char.IsControl))
						return title;
				}
			}
			catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
			{
				// Missing or malformed receipts fall back to the embedded map title.
			}

			return null;
		}

		static string DisplayAuthor(string author) => IsProjectMap(author) ? "Nuke Hour" : author;

		void RefreshMaps(MapClassification tab, MapVisibility filter)
		{
			if (tab != MapClassification.Remote)
				tabMaps[tab] = modData.MapCache.Where(m => m.Status == MapStatus.Available &&
					DisplayClassification(m.Class, m.Author, m.PackageName) == tab && (m.Visibility & filter) != 0 && !IsInternalTestMap(m.Title, m.Author)).ToArray();
			else if (remoteMapPool != null)
			{
				var loaded = new List<MapPreview>();
				remoteSearching = 0;
				remoteUnavailable = 0;
				foreach (var uid in remoteMapPool)
				{
					var preview = modData.MapCache[uid];
					var status = preview.Status;
					if (status == MapStatus.Searching)
						remoteSearching++;
					else if (status == MapStatus.Unavailable)
						remoteUnavailable++;
					else
						loaded.Add(preview);
				}

				tabMaps[tab] = loaded.ToArray();

				if (remoteSearching > 0)
				{
					Game.RunAfterDelay(1000, () =>
					{
						if (disposed)
							return;

						var missingBefore = remoteSearching + remoteUnavailable;
						RefreshMaps(MapClassification.Remote, filter);
						var missingAfter = remoteSearching + remoteUnavailable;
						if (currentTab == MapClassification.Remote && missingBefore != missingAfter)
							EnumerateMaps(MapClassification.Remote);
					});
				}
			}
			else
				tabMaps[tab] = Array.Empty<MapPreview>();
		}

		void SetupMapTab(MapClassification tab, MapVisibility filter, string tabButtonName, string tabContainerName)
		{
			var tabContainer = widget.Get<ContainerWidget>(tabContainerName);
			tabContainer.IsVisible = () => currentTab == tab;
			var tabScrollpanel = tabContainer.Get<ScrollPanelWidget>("MAP_LIST");
			tabScrollpanel.Layout = new GridLayout(tabScrollpanel);
			if (Platform.IsIOS || CommandCenter)
			{
				tabScrollpanel.EnableContentDragging = true;
				tabScrollpanel.ScrollbarWidth = Math.Max(tabScrollpanel.ScrollbarWidth,
					IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution).LogicalPoints(48));
			}


			scrollpanels.Add(tab, tabScrollpanel);

			var tabButton = widget.Get<ButtonWidget>(tabButtonName);
			tabButton.IsHighlighted = () => currentTab == tab && (!CommandCenter || !showAllMaps) && !favoritesOnly;

			if (remoteMapPool != null)
			{
				var isRemoteTab = tab == MapClassification.Remote;
				tabButton.IsVisible = () => isRemoteTab;
			}
			else
				tabButton.IsVisible = () => tabMaps[tab].Length > 0;

			tabButton.OnClick = () => SwitchTab(tab);

			RefreshMaps(tab, filter);
		}

		void SetupGameModeDropdown(MapClassification tab, DropDownButtonWidget gameModeDropdown)
		{
			if (gameModeDropdown != null)
			{
				var categoryDict = new Dictionary<string, int>();
				foreach (var map in tabMaps[tab])
				{
					foreach (var category in map.Categories)
					{
						categoryDict.TryGetValue(category, out var count);
						categoryDict[category] = count + 1;
					}
				}

				// Order categories alphabetically
				var categories = categoryDict
					.Select(kv => (Category: kv.Key, Count: kv.Value))
					.OrderBy(p => p.Category)
					.ToList();

				// 'all game types' extra item
				categories.Insert(0, (null, tabMaps[tab].Length));

				string ShowItem((string Category, int Count) x) => (x.Category ?? allMaps) + $" ({x.Count})";

				ScrollItemWidget SetupItem((string Category, int Count) ii, ScrollItemWidget template)
				{
					var item = ScrollItemWidget.Setup(template,
						() => category == ii.Category,
						() => { category = ii.Category; EnumerateMaps(tab); });
					item.Get<LabelWidget>("LABEL").GetText = () => ShowItem(ii);
					return item;
				}

				gameModeDropdown.OnClick = () =>
					gameModeDropdown.ShowDropDown("LABEL_DROPDOWN_TEMPLATE", 210, categories, SetupItem);

				gameModeDropdown.GetText = () =>
				{
					var item = categories.FirstOrDefault(m => m.Category == category);
					if (item == default((string, int)))
						item.Category = FluentProvider.GetMessage(NoMatches);

					return ShowItem(item);
				};
			}
		}

		void SetupOrderByDropdown()
		{
			var orderByDropdown = widget.GetOrNull<DropDownButtonWidget>("ORDERBY");
			if (orderByDropdown == null)
				return;

			var orderByPlayer = FluentProvider.GetMessage(OrderMapsByPlayers);

			var orderByDict = new Dictionary<string, Func<MapPreview, long>>()
			{
				{ orderByPlayer, m => m.PlayerCount },
				{ FluentProvider.GetMessage(OrderMapsByTitle), null },
				{ FluentProvider.GetMessage(OrderMapsByDate), m => -m.ModifiedDate.Ticks },
				{ FluentProvider.GetMessage(OrderMapsBySize), m => m.Bounds.Width * m.Bounds.Height },
			};

			orderByFunc = orderByDict[orderByPlayer];

			ScrollItemWidget SetupItem(string o, ScrollItemWidget template)
			{
				var item = ScrollItemWidget.Setup(template,
					() => orderByFunc == orderByDict[o],
					() => { orderByFunc = orderByDict[o]; EnumerateMaps(currentTab); });
				item.Get<LabelWidget>("LABEL").GetText = () => o;

				return item;
			}

			orderByDropdown.OnClick = () =>
				orderByDropdown.ShowDropDown("LABEL_DROPDOWN_TEMPLATE", 500, orderByDict.Keys, SetupItem);

			orderByDropdown.GetText = () =>
				orderByDict.FirstOrDefault(m => m.Value == orderByFunc).Key;
		}

		void EnumerateMaps(MapClassification tab)
		{
			if (!int.TryParse(mapFilter, out var playerCountFilter))
				playerCountFilter = -1;

			var maps = ((favoritesOnly || (CommandCenter && showAllMaps && remoteMapPool == null)) ? tabMaps.Where(t => t.Key != MapClassification.Remote).SelectMany(t => t.Value).Distinct() : tabMaps[tab])
				.Where(m => (MapCategoryFilter.Matches(selectedCategoryFilter, m.PlayerCount, m.TileSet, m.Categories) ||
					(selectedCategoryFilter == "naval" && MapCategoryFilter.IsKnownNaval(m.Title, m.Author))) &&
					(selectedCategoryFilter != "land" || !MapCategoryFilter.IsKnownNaval(m.Title, m.Author)) &&
					(favoritesOnly || category == null || m.Categories.Contains(category)) &&
					(!favoritesOnly || Game.Settings.Game.FavoriteMaps.Contains(m.Uid)) &&
					(mapFilter == null ||
					MapSearch.Matches(m.Title, mapFilter) ||
					MapSearch.Matches(DisplayMapTitle(m), mapFilter) ||
					(m.Author != null && m.Author.Contains(mapFilter, StringComparison.CurrentCultureIgnoreCase)) ||
					m.PlayerCount == playerCountFilter));


			// Remote pools advertise exact UIDs; retain those entries unchanged.
			if (tab != MapClassification.Remote)
			{
				var catalog = modData.Manifest.Get<ReplayMapTitleCatalog>();
				maps = maps.GroupBy(m => catalog.ListIdentity(m.Uid, m.Title, m.Author, m.PackageName,
					m.PlayerCount, m.TileSet, m.Bounds + "|" + string.Join(";", m.SpawnPoints.OrderBy(p => p.ToString()))))
					.Select(g => g.OrderByDescending(m => m.Uid == selectedUid)
						.ThenByDescending(m => (m.PackageName ?? string.Empty).Contains("retail-multimd-", StringComparison.OrdinalIgnoreCase))
						.ThenBy(m => m.Uid, StringComparer.Ordinal).First());
			}

			if (orderByFunc == null)
				maps = maps.OrderBy(DisplayMapTitle);
			else
				maps = maps.OrderBy(orderByFunc).ThenBy(DisplayMapTitle);

			maps = maps.ToList();

			scrollpanels[tab].RemoveChildren();
			var catalogMaps = maps.ToArray();


			foreach (var loop in maps)
			{
				var preview = loop;

				// Access the minimap to trigger async generation of the minimap.
				preview.GetMinimap();

				void DblClick()
				{
					if (onSelect != null)
					{
						Ui.CloseWindow();
						onSelect(preview.Uid);
					}
				}

				var item = ScrollItemWidget.Setup(preview.Uid, itemTemplate, () => selectedUid == preview.Uid,
					() => selectedUid = preview.Uid, DblClick);
				item.IsVisible = () => item.RenderBounds.IntersectsWith(scrollpanels[tab].RenderBounds);
				var star = item.GetOrNull<ButtonWidget>("CARD_FAVORITE");
				if (star != null)
				{
					ConfigureFavoriteIcon(star, () => Game.Settings.Game.FavoriteMaps.Contains(preview.Uid), !SovietList);
					star.OnClick = () =>
					{
						var saved = Game.Settings.Game.FavoriteMaps.ToHashSet(StringComparer.Ordinal);
						if (!saved.Remove(preview.Uid)) saved.Add(preview.Uid);
						Game.Settings.Game.FavoriteMaps = saved.OrderBy(uid => uid, StringComparer.Ordinal).ToArray();
						Game.Settings.Save();
						if (favoritesOnly) EnumerateMaps(currentTab);
					};
				}


				var titleLabel = item.GetOrNull<LabelWithTooltipWidget>("TITLE");
				if (titleLabel != null)
				{
					if (CommandCenter && !SovietList)
						titleLabel.GetText = () => DisplayMapTitle(preview);
					else
						WidgetUtils.TruncateLabelToTooltip(titleLabel, DisplayMapTitle(preview));
				}

				var previewWidget = item.Get<MapPreviewWidget>("PREVIEW");
				previewWidget.Preview = () => preview;
				if (SovietList)
					previewWidget.ShowSpawnPoints = false;

				var detailsWidget = item.GetOrNull<LabelWidget>("DETAILS");
				if (detailsWidget != null)
				{
					var type = preview.Categories.FirstOrDefault();
					var playerCount = CommandCenter ? FluentProvider.GetMessage("map-browser-player-count", "count", preview.PlayerCount) :
						FluentProvider.GetMessage(Players, "players", preview.PlayerCount);
					var details = CommandCenter ? (titleLabel != null ? playerCount : MapCardCaption(playerCount, DisplayMapTitle(preview))) :
						(type == null ? "" : type + " ") + playerCount;
					if (detailsWidget is LabelWithTooltipWidget tooltipDetails)
						WidgetUtils.TruncateLabelToTooltip(tooltipDetails, details);
					else
						detailsWidget.GetText = () => details;
				}

				var authorWidget = item.GetOrNull<LabelWithTooltipWidget>("AUTHOR");
				if (authorWidget != null && !string.IsNullOrEmpty(preview.Author))
					WidgetUtils.TruncateLabelToTooltip(authorWidget, FluentProvider.GetMessage(CreatedBy, "author", DisplayAuthor(preview.Author)));

				var sizeWidget = item.GetOrNull<LabelWidget>("SIZE");
				if (sizeWidget != null)
				{
					var size = preview.Bounds.Width + "x" + preview.Bounds.Height;
					var numberPlayableCells = preview.Bounds.Width * preview.Bounds.Height;
					if (numberPlayableCells >= 120 * 120) size += " " + FluentProvider.GetMessage(MapSizeHuge);
					else if (numberPlayableCells >= 90 * 90) size += " " + FluentProvider.GetMessage(MapSizeLarge);
					else if (numberPlayableCells >= 60 * 60) size += " " + FluentProvider.GetMessage(MapSizeMedium);
					else size += " " + FluentProvider.GetMessage(MapSizeSmall);
					sizeWidget.GetText = () => size;
				}

				scrollpanels[tab].AddChild(item);
			}

			if (tab == currentTab)
			{
				visibleMaps = catalogMaps.Select(m => m.Uid).ToArray();
				if (SovietList && !visibleMaps.Contains(selectedUid))
					selectedUid = visibleMaps.FirstOrDefault();
				SetupGameModeDropdown(currentTab, gameModeDropdown);
			}

			if (visibleMaps.Contains(selectedUid))
				scrollpanels[tab].ScrollToItem(selectedUid);
		}

		string DeleteMap(string map)
		{
			try
			{
				if (modData.MapCache[map].Class != MapClassification.User)
					return selectedUid;
				modData.MapCache[map].Delete();
				if (selectedUid == map)
					selectedUid = Game.ModData.MapCache.ChooseInitialMap(tabMaps[currentTab].Select(mp => mp.Uid).FirstOrDefault(),
						Game.CosmeticRandom);
			}
			catch (Exception ex)
			{
				TextNotificationsManager.Debug(FluentProvider.GetMessage(MapDeletionFailed, "map", map));
				Log.Write("debug", ex.ToString());
			}

			return selectedUid;
		}

		void DeleteOneMap(string map, Action<string> after)
		{
			ConfirmationDialogs.ButtonPrompt(modData,
				title: DeleteMapTitle,
				text: DeleteMapPrompt,
				textArguments: new object[] { "title", DisplayMapTitle(modData.MapCache[map]) },
				onConfirm: () =>
				{
					var newUid = DeleteMap(map);
					after?.Invoke(newUid);
				},
				confirmText: DeleteMapAccept,
				onCancel: () => { });
		}

		void DeleteAllMaps(string[] maps, Action<string> after)
		{
			ConfirmationDialogs.ButtonPrompt(modData,
				title: DeleteAllMapsTitle,
				text: DeleteAllMapsPrompt,
				onConfirm: () =>
				{
					foreach (var map in maps)
						DeleteMap(map);

					after?.Invoke(Game.ModData.MapCache.ChooseInitialMap(null, Game.CosmeticRandom));
				},
				confirmText: DeleteAllMapsAccept,
				onCancel: () => { });
		}

		protected override void Dispose(bool disposing)
		{
			disposed = true;
			base.Dispose(disposing);
		}
	}
}
