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
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BeaconLib;
using OpenRA.Mods.Common.Network;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Server;
using OpenRA.Support;
using OpenRA.Traits;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public enum MultiplayerServerMode { Local, Online }

	public static class MultiplayerServerModePolicy
	{
		public static bool UsesNearbyDiscovery(MultiplayerServerMode mode) => mode == MultiplayerServerMode.Local;
		public static bool UsesOnlineDirectory(MultiplayerServerMode mode) => mode == MultiplayerServerMode.Online;
		public static bool ShowsLocalHosting(MultiplayerServerMode mode) => mode == MultiplayerServerMode.Local;
		public static bool ShowsDirectIp(MultiplayerServerMode mode) => mode == MultiplayerServerMode.Local;
	}

	public sealed class ServerListDirectory<T>
	{
		readonly object sync = new();
		readonly Func<T, string> identity;
		List<T> internet = new();
		List<T> nearby = new();

		public ServerListDirectory(Func<T, string> identity)
		{
			this.identity = identity ?? throw new ArgumentNullException(nameof(identity));
		}

		public IReadOnlyList<T> UpdateInternet(IEnumerable<T> entries)
		{
			lock (sync)
			{
				internet = entries?.ToList() ?? new List<T>();
				return SnapshotInner();
			}
		}

		public IReadOnlyList<T> UpdateNearby(IEnumerable<T> entries)
		{
			lock (sync)
			{
				nearby = entries?.ToList() ?? new List<T>();
				return SnapshotInner();
			}
		}

		public IReadOnlyList<T> Snapshot()
		{
			lock (sync)
				return SnapshotInner();
		}

		List<T> SnapshotInner()
		{
			var nearbyKeys = new HashSet<string>(nearby.Select(identity).Where(key => key != null), StringComparer.Ordinal);
			var snapshot = internet.Where(entry =>
			{
				var key = identity(entry);
				return key == null || !nearbyKeys.Contains(key);
			}).ToList();
			snapshot.AddRange(nearby);
			return snapshot;
		}
	}

	public sealed class ServerListCallbackGeneration
	{
		int generation;
		int disposed;

		ServerListCallbackGeneration() { }

		public static ServerListCallbackGeneration Create() => new();

		public int Capture() => Volatile.Read(ref generation);

		public bool IsCurrent(int capturedGeneration) =>
			Volatile.Read(ref disposed) == 0 && capturedGeneration == Volatile.Read(ref generation);

		public void Dispose()
		{
			if (Interlocked.Exchange(ref disposed, 1) == 0)
				Interlocked.Increment(ref generation);
		}
	}

	public static class ServerListNearbyMerger
	{
		public static IReadOnlyList<T> Merge<T>(
			IEnumerable<T> lanEntries,
			IEnumerable<T> peerEntries,
			Func<T, string> identity)
		{
			ArgumentNullException.ThrowIfNull(identity);

			var seen = new HashSet<string>(StringComparer.Ordinal);
			var merged = new List<T>();

			void AddUnique(IEnumerable<T> entries)
			{
				foreach (var entry in entries ?? Enumerable.Empty<T>())
				{
					var key = identity(entry);
					if (key == null || seen.Add(key))
						merged.Add(entry);
				}
			}

			// First entry wins, so process direct LAN results before Bonjour/AWDL peers.
			AddUnique(lanEntries);
			AddUnique(peerEntries);
			return merged;
		}
	}

	public class ServerListLogic : ChromeLogic
	{
		public static (WidgetBounds ServerList, WidgetBounds Progress) ReflowNoticeSurfaces(
			WidgetBounds serverList, WidgetBounds progress, int noticeHeight, bool show, bool iosEnabled)
		{
			var direction = show ? 1 : -1;
			var reflowedList = new WidgetBounds(
				serverList.X, serverList.Y + direction * noticeHeight,
				serverList.Width, serverList.Height - direction * noticeHeight);
			var reflowedProgress = iosEnabled
				? new WidgetBounds(
					progress.X, progress.Y + direction * noticeHeight,
					progress.Width, progress.Height - direction * noticeHeight)
				: progress;
			return (reflowedList, reflowedProgress);
		}

		public static bool ReflowSelection(
			Widget selectedServer, IosMenuLayoutPolicy policy,
			bool hasSelection, int clientCount, bool hasClientContainer, bool hasClientList)
		{
			var hasClients = hasSelection && clientCount > 0 && hasClientContainer && hasClientList;
			if (policy != null)
				IosMultiplayerDetailsLayout.Apply(selectedServer, policy, hasClients);

			return hasClients;
		}

		[FluentReference]
		const string SearchStatusFailed = "label-search-status-failed";

		[FluentReference]
		const string SearchStatusNoGames = "label-search-status-no-games";

		[FluentReference]
		const string OnlineStatusNoRooms = "label-online-room-status-no-rooms";

		[FluentReference]
		const string OnlineErrorUnavailable = "label-online-room-error-unavailable";

		[FluentReference]
		const string OnlineErrorDisappeared = "label-online-room-error-disappeared";

		[FluentReference]
		const string OnlineErrorRateLimited = "label-online-room-error-rate-limited";

		[FluentReference]
		const string OnlineErrorInvalidResponse = "label-online-room-error-invalid-response";

		[FluentReference]
		const string OnlineErrorInvalidCode = "label-online-room-error-invalid-code";

		[FluentReference("players")]
		const string PlayersOnline = "label-players-online-count";

		[FluentReference]
		const string NoServerSelected = "label-no-server-selected";

		[FluentReference]
		const string MapStatusSearching = "label-map-status-searching";

		[FluentReference]
		const string MapClassificationUnknown = "label-map-classification-unknown";

		[FluentReference("players")]
		const string PlayersLabel = "label-players-count";

		[FluentReference("bots")]
		const string BotsLabel = "label-bots-count";

		[FluentReference]
		const string BotPlayer = "label-bot-player";

		[FluentReference("spectators")]
		const string SpectatorsLabel = "label-spectators-count";

		[FluentReference]
		const string Players = "label-players";

		[FluentReference("team")]
		const string TeamNumber = "label-team-name";

		[FluentReference]
		const string NoTeam = "label-no-team";

		[FluentReference]
		const string Spectators = "label-spectators";

		[FluentReference("players")]
		const string OtherPlayers = "label-other-players-count";

		[FluentReference]
		const string Playing = "label-playing";

		[FluentReference]
		const string Waiting = "label-waiting";

		[FluentReference("minutes")]
		const string InProgress = "label-in-progress-for";

		[FluentReference]
		const string PasswordProtected = "label-password-protected";

		[FluentReference]
		const string WaitingForPlayers = "label-waiting-for-players";

		[FluentReference]
		const string ServerShuttingDown = "label-server-shutting-down";

		[FluentReference]
		const string UnknownServerState = "label-unknown-server-state";

		readonly string noServerSelected;
		readonly string mapStatusSearching;
		readonly string mapClassificationUnknown;
		readonly string playing;
		readonly string waiting;

		readonly Color incompatibleVersionColor;
		readonly Color incompatibleProtectedGameColor;
		readonly Color protectedGameColor;
		readonly Color incompatibleWaitingGameColor;
		readonly Color waitingGameColor;
		readonly Color incompatibleGameStartedColor;
		readonly Color gameStartedColor;
		readonly Color incompatibleGameColor;
		readonly ModData modData;
		readonly WebServices services;
		readonly LanGameProbe lanGameProbe;
		readonly ServerLatencyProbe latencyProbe = new();
		string connectionMessage;

		public void SetConnectionMessage(string message)
		{
			connectionMessage = string.IsNullOrWhiteSpace(message) ? null : message.Trim();
		}
		readonly ServerListCallbackGeneration callbackGeneration = ServerListCallbackGeneration.Create();
		List<GameServer> lanGames = new();
		List<GameServer> peerGames = new();
		List<GameServer> onlineGames = new();
		OnlineRoomDirectoryClient onlineDirectory;
		CancellationTokenSource onlineQueryCancellation;
		long nextOnlineRefreshAt;

		readonly Widget serverList;
		readonly ScrollItemWidget serverTemplate;
		readonly ScrollItemWidget headerTemplate;
		readonly Widget noticeContainer;
		readonly Widget selectedServer;

		void ShowServerInformation()
		{
			if (currentServer == null) return;
			var previous = Ui.CurrentWindow();
			var modal = (ServerInformationModalWidget)Ui.OpenWindow("SERVER_INFORMATION_PANEL");
			modal.Backdrop = previous;
			var dialog = modal.Get("INFORMATION_DIALOG");
			var screen = SovietOnlineLayout.Screen(Game.Renderer.Resolution);
			var layout = new ServerInformationLayout(screen);
			var gap = Math.Max(6, screen.LogicalPoints(8));
			dialog.Bounds = new WidgetBounds(layout.Dialog.X, layout.Dialog.Y, layout.Dialog.Width, layout.Dialog.Height);
			dialog.Get("INFORMATION_ART").Bounds = new WidgetBounds(0, 0, layout.Dialog.Width, layout.Dialog.Height);
			var title = dialog.Get<LabelWidget>("INFORMATION_TITLE");
			title.Bounds = new WidgetBounds(layout.Title.X, layout.Title.Y, layout.Title.Width, layout.Title.Height);
			title.Font = Platform.IsIOS ? "IosBold" : "SettingsBold";
			var scroll = dialog.Get<ScrollPanelWidget>("INFORMATION_SCROLL");
			scroll.Bounds = new WidgetBounds(layout.Content.X, layout.Content.Y, layout.Content.Width, layout.Content.Height);
			var description = currentServer.OnlineRoom?.RoomDescription;
			var message = currentServer.Name + "\n\n" +
				(string.IsNullOrWhiteSpace(description) ? FluentProvider.GetMessage("label-server-information-empty") : description);
			var text = dialog.Get<LabelWidget>("INFORMATION_TEXT");
			text.GetText = () => message;
			text.Font = Platform.IsIOS ? "IosRegular" : "SettingsRegular";
			text.Bounds = new WidgetBounds(gap, gap, Math.Max(1, scroll.Bounds.Width - scroll.ScrollbarWidth - 2 * gap), 1);
			text.IncreaseHeightToFitCurrentText();
			scroll.ContentHeight = text.Bounds.Bottom + gap;
			var close = dialog.Get<ButtonWidget>("CLOSE_BUTTON");
			close.Bounds = new WidgetBounds(layout.Close.X, layout.Close.Y, layout.Close.Width, layout.Close.Height);
			close.Font = Platform.IsIOS ? "IosBold" : "SettingsBold";
			close.OnClick = () => Ui.CloseWindow();
			if (SovietOnlineLayout.Enabled)
			{
				dialog.Get("INFORMATION_ART").IsVisible = () => false;
				SovietOnlineLayout.Skin(dialog);
				SovietOnlineLayout.Chassis(dialog);
				SovietOnlineLayout.Title(dialog, title);
			}
		}
		readonly Widget clientContainer;
		readonly ScrollPanelWidget clientList;
		readonly ScrollItemWidget clientTemplate, clientHeader;
		readonly MapPreviewWidget mapPreview;
		readonly ButtonWidget joinButton;
		readonly int joinButtonY;

		readonly Action<GameServer> onJoin;

		GameServer currentServer;
		MapPreview currentMap;
		bool showNotices;
		int playerCount;
		string statusMessage;

		public MultiplayerServerMode Mode { get; private set; } = MultiplayerServerMode.Local;

		enum SearchStatus { Fetching, Failed, NoGames, Hidden }

		SearchStatus searchStatus = SearchStatus.Fetching;

		bool activeQuery;
		readonly CachedTransform<int, string> players;
		readonly CachedTransform<int, string> bots;
		readonly CachedTransform<int, string> spectators;

		readonly CachedTransform<double, string> minutes;
		readonly string passwordProtected;
		readonly string waitingForPlayers;
		readonly string serverShuttingDown;
		readonly string unknownServerState;

		public string ProgressLabelText()
		{
			if (!string.IsNullOrEmpty(statusMessage))
				return statusMessage;

			switch (searchStatus)
			{
				case SearchStatus.Failed: return FluentProvider.GetMessage(SearchStatusFailed);
				case SearchStatus.NoGames: return FluentProvider.GetMessage(SearchStatusNoGames);
				default: return "";
			}
		}

		[ObjectCreator.UseCtor]
		public ServerListLogic(Widget widget, ModData modData, Action<GameServer> onJoin)
		{
			this.modData = modData;
			this.onJoin = onJoin;

			playing = FluentProvider.GetMessage(Playing);
			waiting = FluentProvider.GetMessage(Waiting);

			noServerSelected = FluentProvider.GetMessage(NoServerSelected);
			mapStatusSearching = FluentProvider.GetMessage(MapStatusSearching);
			mapClassificationUnknown = FluentProvider.GetMessage(MapClassificationUnknown);

			players = new CachedTransform<int, string>(i => FluentProvider.GetMessage(PlayersLabel, "players", i));
			bots = new CachedTransform<int, string>(i => FluentProvider.GetMessage(BotsLabel, "bots", i));
			spectators = new CachedTransform<int, string>(i => FluentProvider.GetMessage(SpectatorsLabel, "spectators", i));

			minutes = new CachedTransform<double, string>(i => FluentProvider.GetMessage(InProgress, "minutes", i));
			passwordProtected = FluentProvider.GetMessage(PasswordProtected);
			waitingForPlayers = FluentProvider.GetMessage(WaitingForPlayers);
			serverShuttingDown = FluentProvider.GetMessage(ServerShuttingDown);
			unknownServerState = FluentProvider.GetMessage(UnknownServerState);

			services = modData.Manifest.Get<WebServices>();
			if (!string.IsNullOrWhiteSpace(services.OnlineLobby))
			{
				try
				{
					var httpClient = HttpClientFactory.Create();
					httpClient.Timeout = TimeSpan.FromSeconds(10);
					onlineDirectory = new OnlineRoomDirectoryClient(
						httpClient, OnlineRoomDirectoryClient.ParseBaseUri(services.OnlineLobby));
				}
				catch (ArgumentException ex)
				{
					Log.Write("client", $"Online Lobby configuration rejected: {ex.Message}");
				}
			}

			incompatibleVersionColor = ChromeMetrics.Get<Color>("IncompatibleVersionColor");
			incompatibleGameColor = ChromeMetrics.Get<Color>("IncompatibleGameColor");
			incompatibleProtectedGameColor = ChromeMetrics.Get<Color>("IncompatibleProtectedGameColor");
			protectedGameColor = ChromeMetrics.Get<Color>("ProtectedGameColor");
			waitingGameColor = ChromeMetrics.Get<Color>("WaitingGameColor");
			incompatibleWaitingGameColor = ChromeMetrics.Get<Color>("IncompatibleWaitingGameColor");
			gameStartedColor = ChromeMetrics.Get<Color>("GameStartedColor");
			incompatibleGameStartedColor = ChromeMetrics.Get<Color>("IncompatibleGameStartedColor");

			serverList = widget.Get<ScrollPanelWidget>("SERVER_LIST");
			headerTemplate = serverList.Get<ScrollItemWidget>("HEADER_TEMPLATE");
			serverTemplate = serverList.Get<ScrollItemWidget>("SERVER_TEMPLATE");
			selectedServer = widget.GetOrNull("SELECTED_SERVER");
			if (Game.Settings.Game.MenuTheme == MenuThemeMode.TacticalRounded)
			{
				var mapColumn = widget.GetOrNull("LABEL_CONTAINER")?.GetOrNull<LabelWidget>("LOCATION");
				if (mapColumn != null)
					mapColumn.GetText = () => FluentProvider.GetMessage("label-server-map-column");
			}
			var information = selectedServer?.GetOrNull<ButtonWidget>("SERVER_INFO_BUTTON");
			if (information != null)
			{
				information.IsDisabled = () => currentServer == null;
				information.IsVisible = () => false;
				information.OnClick = ShowServerInformation;
			}

			noticeContainer = widget.GetOrNull("NOTICE_CONTAINER");
			if (noticeContainer != null)
			{
				noticeContainer.IsVisible = () => showNotices;
				var noticeLabel = noticeContainer.Get<LabelWidget>("OUTDATED_VERSION_LABEL");
				var versionText = noticeLabel.GetText;
				var messageText = new ResponsiveTextCache();
				noticeLabel.GetText = () => connectionMessage == null ? versionText() :
					messageText.Update(connectionMessage, noticeLabel.Bounds.Width, Game.Renderer.Fonts[noticeLabel.Font]);
				noticeLabel.IsVisible = () => connectionMessage != null || services.ModVersionStatus == ModVersionStatus.Outdated;
				noticeContainer.Get("UNKNOWN_VERSION_LABEL").IsVisible = () => connectionMessage == null && services.ModVersionStatus == ModVersionStatus.Unknown;
				noticeContainer.Get("PLAYTEST_AVAILABLE_LABEL").IsVisible = () => connectionMessage == null && services.ModVersionStatus == ModVersionStatus.PlaytestAvailable;
			}

			var noticeWatcher = widget.Get<LogicTickerWidget>("NOTICE_WATCHER");
			var progressText = widget.Get<LabelWidget>("PROGRESS_LABEL");
			if (noticeWatcher != null && noticeContainer != null)
			{
				noticeWatcher.OnTick = () =>
				{
					var show = connectionMessage != null ||
						(services.ModVersionStatus != ModVersionStatus.NotChecked && services.ModVersionStatus != ModVersionStatus.Latest);
					if (show != showNotices)
					{
						var containerHeight = noticeContainer.Bounds.Height;
						var noticeLayout = ReflowNoticeSurfaces(
							serverList.Bounds, progressText.Bounds, containerHeight, show, Platform.IsIOS);
						serverList.Bounds = noticeLayout.ServerList;
						progressText.Bounds = noticeLayout.Progress;
						showNotices = show;
					}
				};
			}

			joinButton = widget.GetOrNull<ButtonWidget>("JOIN_BUTTON");
			if (joinButton != null)
			{
				joinButton.IsVisible = () => currentServer != null;
				joinButton.IsHighlighted = () => currentServer?.IsOnlineRoom == true;
				joinButton.IsDisabled = () => !currentServer.IsJoinable;
				joinButton.OnClick = () => onJoin(currentServer);
				joinButtonY = joinButton.Bounds.Y;
			}

			// Display the progress label over the server list
			// The text is only visible when the list is empty
			progressText.IsVisible = () => searchStatus != SearchStatus.Hidden;
			progressText.GetText = ProgressLabelText;

			var localModeButton = widget.GetOrNull<ButtonWidget>("LOCAL_MODE_BUTTON");
			if (localModeButton != null)
			{
				localModeButton.IsHighlighted = () => Mode == MultiplayerServerMode.Local;
				localModeButton.GetColor = () => Mode == MultiplayerServerMode.Local
					? Color.FromArgb(255, 224, 128) : localModeButton.TextColor;
				localModeButton.OnClick = () => SetMode(MultiplayerServerMode.Local);
			}

			var onlineModeButton = widget.GetOrNull<ButtonWidget>("ONLINE_MODE_BUTTON");
			if (onlineModeButton != null)
			{
				onlineModeButton.IsHighlighted = () => Mode == MultiplayerServerMode.Online;
				onlineModeButton.GetColor = () => Mode == MultiplayerServerMode.Online
					? Color.FromArgb(255, 224, 128) : onlineModeButton.TextColor;
				onlineModeButton.OnClick = () => SetMode(MultiplayerServerMode.Online);
			}

			var roomCodeInput = widget.GetOrNull<TextFieldWidget>("ROOM_CODE_INPUT");
			var roomCodeButton = widget.GetOrNull<ButtonWidget>("ROOM_CODE_BUTTON");
			if (roomCodeInput != null)
			{
				roomCodeInput.IsVisible = () => Mode == MultiplayerServerMode.Online && !ReleaseEditionPolicy.RestrictedModes;
				var roomCodeHint = roomCodeInput.GetOrNull<LabelWidget>("ROOM_CODE_HINT");
				if (roomCodeHint != null)
					roomCodeHint.IsVisible = () => string.IsNullOrEmpty(roomCodeInput.Text) && !roomCodeInput.HasKeyboardFocus;
				roomCodeInput.IsValid = () => string.IsNullOrEmpty(roomCodeInput.Text) ||
					OnlineRoomDirectoryClient.TryNormalizeRoomCode(roomCodeInput.Text, out _);
				roomCodeInput.OnEnterKey = _ =>
				{
					LookupRoomCode(roomCodeInput.Text);
					return true;
				};
			}

			if (roomCodeButton != null)
			{
				roomCodeButton.IsVisible = () => Mode == MultiplayerServerMode.Online && !ReleaseEditionPolicy.RestrictedModes;
				roomCodeButton.IsDisabled = () => activeQuery || roomCodeInput == null ||
					!OnlineRoomDirectoryClient.TryNormalizeRoomCode(roomCodeInput.Text, out _);
				roomCodeButton.OnClick = () => LookupRoomCode(roomCodeInput?.Text);
			}

			var gs = Game.Settings.Game;
			void ToggleFilterFlag(MPGameFilters f)
			{
				gs.MPGameFilters ^= f;
				Game.Settings.Save();
				RefreshServerList();
			}

			var filtersButton = widget.GetOrNull<DropDownButtonWidget>("FILTERS_DROPDOWNBUTTON");
			if (filtersButton != null)
			{
				filtersButton.IsVisible = () => Mode == MultiplayerServerMode.Local;

				// HACK: MULTIPLAYER_FILTER_PANEL doesn't follow our normal procedure for dropdown creation
				// but we still need to be able to set the dropdown width based on the parent
				// The yaml should use PARENT_WIDTH instead of DROPDOWN_WIDTH
				var filtersPanel = Ui.LoadWidget("MULTIPLAYER_FILTER_PANEL", filtersButton, new WidgetArgs());
				filtersButton.Children.Remove(filtersPanel);

				var showWaitingCheckbox = filtersPanel.GetOrNull<CheckboxWidget>("WAITING_FOR_PLAYERS");
				if (showWaitingCheckbox != null)
				{
					showWaitingCheckbox.IsChecked = () => gs.MPGameFilters.HasFlag(MPGameFilters.Waiting);
					showWaitingCheckbox.OnClick = () => ToggleFilterFlag(MPGameFilters.Waiting);
				}

				var showEmptyCheckbox = filtersPanel.GetOrNull<CheckboxWidget>("EMPTY");
				if (showEmptyCheckbox != null)
				{
					showEmptyCheckbox.IsChecked = () => gs.MPGameFilters.HasFlag(MPGameFilters.Empty);
					showEmptyCheckbox.OnClick = () => ToggleFilterFlag(MPGameFilters.Empty);
				}

				var showAlreadyStartedCheckbox = filtersPanel.GetOrNull<CheckboxWidget>("ALREADY_STARTED");
				if (showAlreadyStartedCheckbox != null)
				{
					showAlreadyStartedCheckbox.IsChecked = () => gs.MPGameFilters.HasFlag(MPGameFilters.Started);
					showAlreadyStartedCheckbox.OnClick = () => ToggleFilterFlag(MPGameFilters.Started);
				}

				var showProtectedCheckbox = filtersPanel.GetOrNull<CheckboxWidget>("PASSWORD_PROTECTED");
				if (showProtectedCheckbox != null)
				{
					showProtectedCheckbox.IsChecked = () => gs.MPGameFilters.HasFlag(MPGameFilters.Protected);
					showProtectedCheckbox.OnClick = () => ToggleFilterFlag(MPGameFilters.Protected);
				}

				var showIncompatibleCheckbox = filtersPanel.GetOrNull<CheckboxWidget>("INCOMPATIBLE_VERSION");
				if (showIncompatibleCheckbox != null)
				{
					showIncompatibleCheckbox.IsChecked = () => gs.MPGameFilters.HasFlag(MPGameFilters.Incompatible);
					showIncompatibleCheckbox.OnClick = () => ToggleFilterFlag(MPGameFilters.Incompatible);
				}

				filtersButton.IsDisabled = () => searchStatus == SearchStatus.Fetching;
				filtersButton.OnMouseDown = _ =>
				{
					filtersButton.RemovePanel();
					filtersButton.AttachPanel(filtersPanel);
				};
			}

			var reloadButton = widget.GetOrNull<ButtonWidget>("RELOAD_BUTTON");
			if (reloadButton != null)
			{
				reloadButton.IsDisabled = () => searchStatus == SearchStatus.Fetching;
				reloadButton.OnClick = RefreshServerList;

				var reloadIcon = reloadButton.GetOrNull<ImageWidget>("IMAGE_RELOAD");
				if (reloadIcon != null)
				{
					var disabledFrame = 0;
					var disabledImage = "disabled-" + disabledFrame.ToStringInvariant();
					reloadIcon.GetImageName = () => searchStatus == SearchStatus.Fetching ? disabledImage : reloadIcon.ImageName;

					var reloadTicker = reloadIcon.Get<LogicTickerWidget>("ANIMATION");
					if (reloadTicker != null)
					{
						reloadTicker.OnTick = () =>
						{
							disabledFrame = searchStatus == SearchStatus.Fetching ? (disabledFrame + 1) % 12 : 0;
							disabledImage = "disabled-" + disabledFrame.ToStringInvariant();
						};
					}
				}
			}

			var playersLabel = widget.GetOrNull<LabelWidget>("PLAYER_COUNT");
			if (playersLabel != null)
			{
				var playersText = new CachedTransform<int, string>(p => FluentProvider.GetMessage(PlayersOnline, "players", p));
				playersLabel.IsVisible = () => Mode == MultiplayerServerMode.Local && playerCount != 0;
				playersLabel.GetText = () => playersText.Update(playerCount);
			}

			mapPreview = widget.GetOrNull<MapPreviewWidget>("SELECTED_MAP_PREVIEW");
			if (mapPreview != null)
			{
				mapPreview.Preview = () => currentMap;
				mapPreview.OnMouseDown = input =>
				{
					if (input.Button == MouseButton.Left && currentServer != null)
						ShowServerInformation();
				};
			}

			var mapTitle = widget.GetOrNull<LabelWithTooltipWidget>("SELECTED_MAP");
			if (mapTitle != null)
			{
				var title = ResponsiveTextCache.WithTooltip(mapTitle);

				mapTitle.GetText = () =>
				{
					if (currentServer?.IsOnlineRoom == true)
						return title.Update(currentServer.Name, mapTitle.Bounds.Width, Game.Renderer.Fonts[mapTitle.Font]);

					if (currentMap == null)
						return noServerSelected;

					if (currentMap.Status == MapStatus.Searching)
						return mapStatusSearching;

					if (currentMap.Class == MapClassification.Unknown)
						return mapClassificationUnknown;

					return title.Update(currentMap.Title, mapTitle.Bounds.Width,
						Game.Renderer.Fonts[mapTitle.Font]);
				};
			}

			var onlineMode = widget.GetOrNull<LabelWidget>("SELECTED_ONLINE_MODE");
			if (onlineMode != null)
			{
				onlineMode.IsVisible = () => currentServer?.IsOnlineRoom == true;
				var text = new ResponsiveTextCache();
				onlineMode.GetText = () => text.Update(FluentProvider.GetMessage("label-server-detail-mode",
					"mode", currentServer?.Mod == "ra2" ? FluentProvider.GetMessage("label-server-mode-ra2") : currentServer?.ModTitle ?? ""), onlineMode.Bounds.Width, Game.Renderer.Fonts[onlineMode.Font]);
			}

			var connection = widget.GetOrNull<LabelWidget>("SELECTED_CONNECTION");
			if (connection != null)
			{
				connection.IsVisible = () => currentServer?.IsOnlineRoom == true;
				connection.GetText = () => FluentProvider.GetMessage("label-server-detail-connection",
					"latency", LatencyText.Format(latencyProbe.Read(currentServer.Address)));
			}

			var ip = widget.GetOrNull<LabelWidget>("SELECTED_IP");
			if (ip != null)
			{
				ip.IsVisible = () => currentServer != null && !currentServer.IsOnlineRoom;
				ip.GetText = () => currentServer.Address;
			}

			var status = widget.GetOrNull<LabelWidget>("SELECTED_STATUS");
			if (status != null)
			{
				status.IsVisible = () => currentServer != null && !currentServer.IsOnlineRoom;
				status.GetText = () => GetStateLabel(currentServer);
				status.GetColor = () => GetStateColor(currentServer, status);
			}

			var modVersion = widget.GetOrNull<LabelWidget>("SELECTED_MOD_VERSION");
			if (modVersion != null)
			{
				modVersion.IsVisible = () => currentServer != null && !currentServer.IsOnlineRoom;
				modVersion.GetColor = () => currentServer.IsCompatible ? modVersion.TextColor : incompatibleVersionColor;

				var version = new ResponsiveTextCache();
				modVersion.GetText = () => version.Update(currentServer.ModLabel, modVersion.Bounds.Width,
					Game.Renderer.Fonts[modVersion.Font]);
			}

			var selectedPlayers = widget.GetOrNull<LabelWidget>("SELECTED_PLAYERS");
			if (selectedPlayers != null)
			{
				selectedPlayers.IsVisible = () => currentServer != null && (clientContainer == null || currentServer.Clients.Length == 0 || currentServer.IsOnlineRoom);
				selectedPlayers.GetText = () => currentServer.IsOnlineRoom
					? FluentProvider.GetMessage("label-server-detail-players", "players", currentServer.Players + currentServer.Bots,
						"maximum", currentServer.MaxPlayers + currentServer.Bots) : PlayerLabel(currentServer);
			}

			clientContainer = widget.GetOrNull("CLIENT_LIST_CONTAINER");
			if (clientContainer != null)
			{
				clientList = Ui.LoadWidget("MULTIPLAYER_CLIENT_LIST", clientContainer, new WidgetArgs()) as ScrollPanelWidget;
				clientList.IsVisible = () => currentServer != null && currentServer.Clients.Length > 0;
				clientHeader = clientList.Get<ScrollItemWidget>("HEADER");
				clientTemplate = clientList.Get<ScrollItemWidget>("TEMPLATE");
				clientList.RemoveChildren();
			}

			try
			{
				// iOS folds the compatible UDP probe into NearbyGameNetworking so
				// the server list and automated smoke test share one directory.
				if (!Platform.IsIOS)
				{
					lanGameProbe = new LanGameProbe("OpenRALANGame");
					lanGameProbe.BeaconsUpdated += locations =>
					{
						var locationSnapshot = locations.ToArray();
						var generation = callbackGeneration.Capture();
						Game.RunAfterTick(() =>
						{
							if (callbackGeneration.IsCurrent(generation))
								RefreshNearbyServerList(locationSnapshot);
						});
					};
					lanGameProbe.Start();
				}
			}
			catch (Exception ex)
			{
				Log.Write("client", "LAN game probe: " + ex);
			}

			NearbyGameNetworking.GamesChanged += NearbyGamesChanged;
			NearbyGameNetworking.StartBrowsing();
			NearbyGamesChanged();

			SetMode(MultiplayerServerMode.Local, true);
		}

		void NearbyGamesChanged()
		{
			var snapshot = NearbyGameNetworking.Games.ToArray();
			var generation = callbackGeneration.Capture();
			Game.RunAfterTick(() =>
			{
				if (callbackGeneration.IsCurrent(generation))
					RefreshPeerServerList(snapshot);
			});
		}

		string PlayerLabel(GameServer game)
		{
			var label = players.Update(game.Players);

			if (game.Bots > 0)
				label += " " + bots.Update(game.Bots);

			if (game.Spectators > 0)
				label += " " + spectators.Update(game.Spectators);

			return label;
		}

		public void RefreshServerList()
		{
			if (Mode == MultiplayerServerMode.Local)
			{
				statusMessage = null;
				var nearby = ServerListNearbyMerger.Merge(
					lanGames, peerGames, game => game.NearbySessionId ?? game.Address);
				RefreshServerListInner(nearby.ToList());
				return;
			}

			RefreshOnlineRooms();
		}

		public void SetMode(MultiplayerServerMode mode, bool force = false)
		{
			if (!force && Mode == mode)
				return;

			Mode = mode;
			SetConnectionMessage(null);
			latencyProbe.Refresh(Array.Empty<string>());
			CancelOnlineQuery();
			activeQuery = false;
			statusMessage = null;
			playerCount = 0;
			SelectServer(null);

			if (mode == MultiplayerServerMode.Local)
				RefreshServerList();
			else
			{
				onlineGames.Clear();
				RefreshOnlineRooms();
			}
		}

		OnlineRoomCompatibilityIdentity LocalOnlineIdentity() => new(
			Game.EngineVersion,
			modData.Manifest.Id,
			modData.Manifest.Metadata.CompatibilityOrVersion,
			modData.RuntimeContract.ResourceCapability,
			ProtocolVersion.HandshakeSchema,
			ProtocolVersion.Orders);

		void RefreshOnlineRooms()
		{
			if (Mode != MultiplayerServerMode.Online || activeQuery)
				return;

			if (onlineDirectory == null)
			{
				ShowOnlineError(OnlineErrorUnavailable);
				return;
			}

			activeQuery = true;
			statusMessage = null;
			searchStatus = SearchStatus.Fetching;
			var generation = callbackGeneration.Capture();
			var cancellation = ReplaceOnlineCancellation();
			Task.Run(async () =>
			{
				try
				{
					var rooms = await onlineDirectory.GetRoomsAsync(cancellation.Token).ConfigureAwait(false);
					var identity = LocalOnlineIdentity();
					var games = new List<GameServer>();
					foreach (var room in rooms)
					{
						try
						{
							games.Add(new GameServer(room, identity));
						}
						catch (Exception ex)
						{
							Log.Write("debug", $"Ignored invalid Online room metadata: {ex.Message}");
						}
					}

					Game.RunAfterTick(() => CompleteOnlineQuery(generation, cancellation, games, null));
				}
				catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
				catch (OnlineRoomDirectoryException ex)
				{
					Game.RunAfterTick(() => CompleteOnlineQuery(generation, cancellation, null, ex.Error));
				}
			});
		}

		void LookupRoomCode(string value)
		{
			if (Mode != MultiplayerServerMode.Online || activeQuery)
				return;

			if (!OnlineRoomDirectoryClient.TryNormalizeRoomCode(value, out var roomCode))
			{
				ShowOnlineError(OnlineErrorInvalidCode);
				return;
			}

			if (onlineDirectory == null)
			{
				ShowOnlineError(OnlineErrorUnavailable);
				return;
			}

			activeQuery = true;
			statusMessage = null;
			searchStatus = SearchStatus.Fetching;
			var generation = callbackGeneration.Capture();
			var cancellation = ReplaceOnlineCancellation();
			Task.Run(async () =>
			{
				try
				{
					var room = await onlineDirectory.ResolveCodeAsync(roomCode, cancellation.Token).ConfigureAwait(false);
					var game = new GameServer(room, LocalOnlineIdentity());
					Game.RunAfterTick(() => CompleteOnlineQuery(generation, cancellation, new List<GameServer> { game }, null));
				}
				catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
				catch (OnlineRoomDirectoryException ex)
				{
					Game.RunAfterTick(() => CompleteOnlineQuery(generation, cancellation, null, ex.Error));
				}
				catch (Exception ex)
				{
					Log.Write("debug", $"Online room-code lookup failed: {ex.Message}");
					Game.RunAfterTick(() => CompleteOnlineQuery(
						generation, cancellation, null, OnlineRoomDirectoryError.InvalidResponse));
				}
			});
		}

		CancellationTokenSource ReplaceOnlineCancellation()
		{
			CancelOnlineQuery();
			onlineQueryCancellation = new CancellationTokenSource();
			return onlineQueryCancellation;
		}

		void CancelOnlineQuery()
		{
			onlineQueryCancellation?.Cancel();
			onlineQueryCancellation?.Dispose();
			onlineQueryCancellation = null;
		}

		void CompleteOnlineQuery(
			int generation, CancellationTokenSource cancellation,
			List<GameServer> games, OnlineRoomDirectoryError? error)
		{
			if (!callbackGeneration.IsCurrent(generation) ||
				Mode != MultiplayerServerMode.Online || cancellation != onlineQueryCancellation)
				return;

			activeQuery = false;
			nextOnlineRefreshAt = Game.RunTime + 10000;
			if (error.HasValue)
			{
				ShowOnlineError(ErrorMessageKey(error.Value));
				return;
			}

			onlineGames = games ?? new List<GameServer>();
			statusMessage = onlineGames.Count == 0 ? FluentProvider.GetMessage(OnlineStatusNoRooms) : null;
			RefreshServerListInner(onlineGames.ToList());
		}

		static string ErrorMessageKey(OnlineRoomDirectoryError error) => error switch
		{
			OnlineRoomDirectoryError.RoomDisappeared => OnlineErrorDisappeared,
			OnlineRoomDirectoryError.RateLimited => OnlineErrorRateLimited,
			OnlineRoomDirectoryError.InvalidResponse => OnlineErrorInvalidResponse,
			_ => OnlineErrorUnavailable,
		};

		void ShowOnlineError(string messageKey)
		{
			statusMessage = FluentProvider.GetMessage(messageKey);
			searchStatus = SearchStatus.Failed;
			RefreshServerListInner(null);
		}

		void RefreshNearbyServerList(IEnumerable<BeaconLocation> locations)
		{
			var nearbyGames = new List<GameServer>();
			var stringPool = new HashSet<string>(); // Reuse common strings in YAML
			foreach (var bl in locations)
			{
				try
				{
					if (string.IsNullOrEmpty(bl.Data))
						continue;

					var game = new MiniYamlBuilder(MiniYaml.FromString(
						bl.Data, $"BeaconLocation_{bl.Address}_{bl.LastAdvertised:s}", stringPool: stringPool)[0].Value);
					var idNode = game.NodeWithKeyOrDefault("Id");

					// Skip beacons created by this instance and replace Id by expected int value
					if (idNode != null && idNode.Value.Value != Platform.SessionGUID.ToString())
					{
						var sessionId = idNode.Value.Value;
						idNode.Value.Value = "-1";

						// Rewrite the server address with the correct IP
						var addressNode = game.NodeWithKeyOrDefault("Address");
						if (addressNode != null)
						{
							var advertisedPort = addressNode.Value.Value.Split(':').Last();
							addressNode.Value.Value = bl.Address.Address + ":" + advertisedPort;
						}

						game.Nodes.Add(new MiniYamlNodeBuilder("NearbySessionId", sessionId));
						game.Nodes.Add(new MiniYamlNodeBuilder("Location", "Local Network"));
						nearbyGames.Add(new GameServer(game.Build()));
					}
				}
				catch (Exception ex)
				{
					Log.Write("client", $"Invalid LAN game advertisement from {bl.Address}: {ex.Message}");
				}
			}

			lanGames = nearbyGames;
			PublishNearbyGames();
		}

		void RefreshPeerServerList(IEnumerable<NearbyGameInfo> games)
		{
			var nearbyGames = new List<GameServer>();
			var stringPool = new HashSet<string>();
			foreach (var peer in games)
			{
				try
				{
					if (string.IsNullOrEmpty(peer.Payload))
						continue;

					var game = new MiniYamlBuilder(MiniYaml.FromString(
						peer.Payload, $"NearbyGame_{peer.ServiceId}", stringPool: stringPool)[0].Value);
					var idNode = game.NodeWithKeyOrDefault("Id");
					if (idNode == null || idNode.Value.Value == Platform.SessionGUID.ToString())
						continue;

					var sessionId = idNode.Value.Value;
					idNode.Value.Value = "-1";
					var addressNode = game.NodeWithKeyOrDefault("Address");
					if (addressNode == null)
						continue;

					addressNode.Value.Value = NearbyGameNetworking.FormatAddress(peer.ServiceId);
					game.Nodes.Add(new MiniYamlNodeBuilder("NearbySessionId", sessionId));
					game.Nodes.Add(new MiniYamlNodeBuilder("Location", "Nearby Device"));
					nearbyGames.Add(new GameServer(game.Build()));
				}
				catch (Exception ex)
				{
					Log.Write("client", $"Invalid nearby game advertisement '{peer.ServiceId}': {ex.Message}");
				}
			}

			peerGames = nearbyGames;
			PublishNearbyGames();
		}

		void PublishNearbyGames()
		{
			var combined = ServerListNearbyMerger.Merge(
				lanGames, peerGames, game => game.NearbySessionId ?? game.Address);
			if (Mode == MultiplayerServerMode.Local)
				RefreshServerListInner(combined.ToList());
		}

		int GroupSortOrder(GameServer testEntry)
		{
			// Games that we can't join are sorted last
			if (!testEntry.IsCompatible)
				return testEntry.Mod == modData.Manifest.Id ? 1 : 0;

			// Games for the current mod+version are sorted first
			if (testEntry.Mod == modData.Manifest.Id)
				return testEntry.Version == modData.Manifest.Metadata.CompatibilityOrVersion ? 4 : 3;

			// Followed by games for different mods that are joinable
			return 2;
		}

		void SelectServer(GameServer server, bool showInformation = false)
		{
			currentServer = server;
			currentMap = server != null ? modData.MapCache[server.Map] : null;
			if (showInformation && !string.IsNullOrWhiteSpace(server?.OnlineRoom?.RoomDescription))
				ShowServerInformation();
			var iosPolicy = Platform.IsIOS
				? IosMenuLayoutPolicy.Create(true, IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution))
				: null;
			var hasClients = ReflowSelection(
				selectedServer, iosPolicy,
				server != null, server?.Clients.Length ?? 0,
				clientContainer != null, clientList != null);

			// Can only show factions if the server is running the same mod
			if (server != null && mapPreview != null)
			{
				var spawns = currentMap.SpawnPoints;
				var occupants = server.Clients
					.Where(c => (c.SpawnPoint - 1 >= 0) && (c.SpawnPoint - 1 < spawns.Length))
					.ToDictionary(c => c.SpawnPoint, c => new SpawnOccupant(c, server.Mod != modData.Manifest.Id));

				mapPreview.SpawnOccupants = () => occupants;
				mapPreview.DisabledSpawnPoints = () => server.DisabledSpawnPoints;
			}

			if (!hasClients)
			{
				if (!Platform.IsIOS && joinButton != null)
					joinButton.Bounds.Y = joinButtonY;

				return;
			}

			if (!Platform.IsIOS && joinButton != null && clientContainer != null)
				joinButton.Bounds.Y = clientContainer.Bounds.Bottom;

			if (clientList == null)
				return;

			clientList.RemoveChildren();

			var players = server.Clients
				.Where(c => !c.IsSpectator)
				.GroupBy(p => p.Team)
				.OrderBy(g => g.Key)
				.ToList();

			var teams = new Dictionary<string, IEnumerable<GameClient>>();
			var noTeams = players.Count == 1;
			foreach (var p in players)
			{
				var label = noTeams ? FluentProvider.GetMessage(Players) : p.Key > 0
					? FluentProvider.GetMessage(TeamNumber, "team", p.Key)
					: FluentProvider.GetMessage(NoTeam);
				teams.Add(label, p);
			}

			if (server.Clients.Any(c => c.IsSpectator))
				teams.Add(FluentProvider.GetMessage(Spectators), server.Clients.Where(c => c.IsSpectator));

			var factionInfo = modData.DefaultRules.Actors[SystemActors.World].TraitInfos<FactionInfo>();
			foreach (var kv in teams)
			{
				var group = kv.Key;
				if (group.Length > 0)
				{
					var header = ScrollItemWidget.Setup(clientHeader, () => false, () => { });
					if (iosPolicy != null)
					{
						header.Bounds.Width = clientList.Bounds.Width;
						IosMultiplayerDetailsLayout.ApplyClientRow(header, iosPolicy, true);
					}

					header.Get<LabelWidget>("LABEL").GetText = () => group;
					clientList.AddChild(header);
				}

				foreach (var option in kv.Value)
				{
					var o = option;
					var playerName = new ResponsiveTextCache();

					var item = ScrollItemWidget.Setup(clientTemplate, () => false, () => { });
					if (iosPolicy != null)
					{
						item.Bounds.Width = clientList.Bounds.Width;
						IosMultiplayerDetailsLayout.ApplyClientRow(item, iosPolicy, false);
					}

					if (!o.IsSpectator && server.Mod == modData.Manifest.Id)
					{
						var label = item.Get<LabelWidget>("LABEL");
						label.GetText = () => playerName.Update(
							o.IsBot ? LobbyUtils.ResolveBotDisplayName(currentMap, o.Name) : o.Name,
							label.Bounds.Width, Game.Renderer.Fonts[label.Font]);
						label.GetColor = () => o.Color;

						var flag = item.Get<ImageWidget>("FLAG");
						flag.IsVisible = () => true;
						FactionFlagPresentation.Configure(flag);
						flag.GetImageName = () => (factionInfo != null && factionInfo.Any(f => f.InternalName == o.Faction)) ? o.Faction : "Random";
					}
					else
					{
						var label = item.Get<LabelWidget>("NOFLAG_LABEL");

						// Force spectator color to prevent spoofing by the server
						var color = o.IsSpectator ? Color.White : o.Color;
						label.GetText = () => playerName.Update(
							o.IsBot ? LobbyUtils.ResolveBotDisplayName(currentMap, o.Name) : o.Name,
							label.Bounds.Width, Game.Renderer.Fonts[label.Font]);
						label.GetColor = () => color;
					}

					clientList.AddChild(item);
				}
			}

			if (iosPolicy != null)
			{
				ReflowSelection(
					selectedServer, iosPolicy, true, server.Clients.Length,
					clientContainer != null, clientList != null);
				clientList.Layout.AdjustChildren();
			}
		}

		void RefreshServerListInner(List<GameServer> games)
		{
			var generation = callbackGeneration.Capture();
			if (!callbackGeneration.IsCurrent(generation))
				return;

			latencyProbe.Refresh(Mode == MultiplayerServerMode.Online && games != null
				? games.Where(game => game.State == (int)ServerState.WaitingPlayers).Select(game => game.Address)
				: Array.Empty<string>());

			GameServer nextServerRow = null;
			List<Widget> rows = null;

			if (games != null)
				rows = LoadGameRows(games, out nextServerRow);

			Game.RunAfterTick(() =>
			{
				if (!callbackGeneration.IsCurrent(generation))
					return;

				serverList.RemoveChildren();
				SelectServer(null);

				if (games == null)
				{
					searchStatus = SearchStatus.Failed;
					return;
				}

				if (rows.Count == 0)
				{
					searchStatus = SearchStatus.NoGames;
					return;
				}

				searchStatus = SearchStatus.Hidden;

				// Search for any unknown maps
				if (Game.Settings.Game.AllowDownloading)
					modData.MapCache.QueryRemoteMapDetails(services.MapRepository, games.Where(g => !Filtered(g) && g.MapTransferVersion != 1).Select(g => g.Map));

				foreach (var row in rows)
					serverList.AddChild(row);

				SelectServer(nextServerRow);

				playerCount = games.Sum(g => g.Players);
			});
		}

		List<Widget> LoadGameRows(List<GameServer> games, out GameServer nextServerRow)
		{
			nextServerRow = null;
			var rows = new List<Widget>();
			var mods = games.GroupBy(g => g.ModLabel)
				.OrderByDescending(g => GroupSortOrder(g.First()))
				.ThenByDescending(g => g.Count());

			foreach (var modGames in mods)
			{
				if (modGames.All(Filtered))
					continue;

				if (Mode == MultiplayerServerMode.Local)
				{
					var header = ScrollItemWidget.Setup(headerTemplate, () => false, () => { });
					var headerTitle = modGames.First().ModLabel;
					header.Get<LabelWidget>("LABEL").GetText = () => headerTitle;
					rows.Add(header);
				}

				static int ListOrder(GameServer g)
				{
					// Servers waiting for players are always first
					if (g.State == (int)ServerState.WaitingPlayers && g.Players > 0)
						return 0;

					// Then servers with spectators
					if (g.State == (int)ServerState.WaitingPlayers && g.Spectators > 0)
						return 1;

					// Then active games
					if (g.State >= (int)ServerState.GameStarted)
						return 2;

					// Empty servers are shown at the end because a flood of empty servers
					// at the top of the game list make the community look dead
					return 3;
				}

				foreach (var modGamesByState in modGames.GroupBy(ListOrder).OrderBy(g => g.Key))
				{
					// Sort 'Playing' games by Started, others by number of players
					foreach (var game in modGamesByState.Key == 2 ? modGamesByState.OrderByDescending(g => g.Started) : modGamesByState.OrderByDescending(g => g.Players))
					{
						if (Filtered(game))
							continue;

						var canJoin = game.IsJoinable;
						var item = ScrollItemWidget.Setup(serverTemplate, () => currentServer == game, () => SelectServer(game, true), () => onJoin(game));
						var title = item.GetOrNull<LabelWithTooltipWidget>("TITLE");
						if (title != null)
						{
							var titleText = ResponsiveTextCache.WithTooltip(title);
							title.GetText = () => title.ScrollOverflow ? game.Name : titleText.Update(game.Name, title.Bounds.Width,
								Game.Renderer.Fonts[title.Font]);
							title.GetTooltipText = () => game.Name;
							// List polling recreates rows every ten seconds. Preserve the
							// animation clock so long titles can finish their full cycle.
							title.GetMarqueeSeconds = () => Game.RunTime / 1000.0;
							title.GetColor = () => canJoin ? title.TextColor : incompatibleGameColor;
						}

						var password = item.GetOrNull<ImageWidget>("PASSWORD_PROTECTED");
						if (password != null)
						{
							password.IsVisible = () => game.Protected;
							password.GetImageName = () => canJoin ? "protected" : "protected-disabled";
						}

						var auth = item.GetOrNull<ImageWidget>("REQUIRES_AUTHENTICATION");
						if (auth != null)
						{
							auth.IsVisible = () => game.Authentication;
							auth.GetImageName = () => canJoin ? "authentication" : "authentication-disabled";

							if (!Platform.IsIOS && game.Protected && password != null)
								auth.Bounds.X -= password.Bounds.Width + 5;
						}

						var players = item.GetOrNull<LabelWithTooltipWidget>("PLAYERS");
						if (players != null)
						{
							var label =
								$"{game.Players + game.Bots} / {game.MaxPlayers + game.Bots}"
								+ (game.Spectators > 0 ? $" + {game.Spectators}" : "");

							var color = canJoin ? players.TextColor : incompatibleGameColor;
							players.GetText = () => label;
							players.GetColor = () => color;

							if (game.Clients.Length > 0)
							{
								var preview = modData.MapCache[game.Map];
								var tooltip = new CachedTransform<MapStatus, string>(s =>
								{
									var displayClients = game.Clients.Select(c => c.IsBot
										? LobbyUtils.ResolveBotDisplayName(preview, c.Name)
										: c.Name);

									if (game.Clients.Length > 10)
										displayClients = displayClients
											.Take(9)
											.Append(FluentProvider.GetMessage(OtherPlayers, "players", game.Clients.Length - 9));

									return displayClients.JoinWith("\n");
								});

								players.GetTooltipText = () => tooltip.Update(preview.Status);
							}
							else
								players.GetTooltipText = null;
						}

						var state = item.GetOrNull<LabelWidget>("STATUS");
						if (state != null)
						{
							var label = game.IsOnlineRoom && !game.IsCompatible
								? FluentProvider.GetMessage("label-server-incompatible-status")
								: game.State >= (int)ServerState.GameStarted ? playing
								: game.IsOnlineRoom && ReleaseEditionPolicy.RestrictedModes
									? FluentProvider.GetMessage(canJoin ? "label-guest-room-joinable" : "label-guest-room-closed")
									: waiting;
							state.GetText = () => label;

							var color = GetStateColor(game, state, !canJoin);
							state.GetColor = () => color;
						}

						var latency = item.GetOrNull<LabelWithTooltipWidget>("LATENCY");
						if (latency != null)
						{
							latency.GetText = () => LatencyText.Format(latencyProbe.Read(game.Address));
							latency.GetTooltipText = () => FluentProvider.GetMessage("label-latency-tcp-tooltip");
						}

						var location = item.GetOrNull<LabelWidget>("LOCATION");
						if (location != null)
						{
							var locationText = new ResponsiveTextCache();
							if (Game.Settings.Game.MenuTheme == MenuThemeMode.TacticalRounded)
							{
								var preview = string.IsNullOrEmpty(game.Map) ? null : modData.MapCache[game.Map];
								Func<string> mapName = () => preview == null || preview.Class == MapClassification.Unknown
									? mapClassificationUnknown : preview.Title;
								location.GetText = () => locationText.Update(mapName(), location.Bounds.Width,
									Game.Renderer.Fonts[location.Font]);
								if (location is LabelWithTooltipWidget mapTooltip)
									mapTooltip.GetTooltipText = mapName;
								location.GetColor = () => canJoin ? location.TextColor : incompatibleGameColor;
							}
							else
							{
								var versionMatches = game.IsCompatible && string.Equals(game.Mod, modData.Manifest.Id, StringComparison.Ordinal) &&
									string.Equals(game.Version, modData.Manifest.Metadata.CompatibilityOrVersion, StringComparison.Ordinal);
								var versionLabel = versionMatches
									? FluentProvider.GetMessage("label-server-client-version-current")
									: string.IsNullOrEmpty(game.Version)
										? FluentProvider.GetMessage("label-server-client-version-unknown")
										: FluentProvider.GetMessage("label-server-client-version-different");
								if (location is LabelWithTooltipWidget versionTooltip)
									versionTooltip.GetTooltipText = () => game.Version;
								// Let the console fit two lines before truncating the version.
								location.GetText = () => SovietOnlineLayout.Enabled ? versionLabel :
									locationText.Update(versionLabel, location.Bounds.Width, Game.Renderer.Fonts[location.Font]);
								location.GetColor = () => canJoin ? location.TextColor : incompatibleGameColor;
							}
						}

						if ((currentServer != null && game.Address == currentServer.Address) ||
							(nextServerRow == null && game.IsOnlineRoom && game.IsJoinable))
							nextServerRow = game;

						rows.Add(item);
					}
				}
			}

			return rows;
		}

		string GetStateLabel(GameServer game)
		{
			if (game == null)
				return string.Empty;

			if (game.IsOnlineRoom && !game.IsCompatible)
				return FluentProvider.GetMessage(OnlineRoomCompatibility.MessageKey(game.OnlineCompatibilityReason));

			if (game.State == (int)ServerState.GameStarted)
			{
				var totalMinutes = Math.Ceiling(game.PlayTime / 60.0);
				return minutes.Update(totalMinutes);
			}

			if (game.State == (int)ServerState.WaitingPlayers)
				return game.Protected ? passwordProtected : waitingForPlayers;

			if (game.State == (int)ServerState.ShuttingDown)
				return serverShuttingDown;

			return unknownServerState;
		}

		Color GetStateColor(GameServer game, LabelWidget label, bool darkened = false)
		{
			// Compatibility failures must never inherit the green waiting-room status.
			if (game.IsOnlineRoom && !game.IsCompatible)
				return Color.FromArgb(255, 176, 128);

			if (!game.Protected && game.State == (int)ServerState.WaitingPlayers)
				return darkened ? incompatibleWaitingGameColor : waitingGameColor;

			if (game.Protected && game.State == (int)ServerState.WaitingPlayers)
				return darkened ? incompatibleProtectedGameColor : protectedGameColor;

			if (game.State == (int)ServerState.GameStarted)
				return darkened ? incompatibleGameStartedColor : gameStartedColor;

			return label.TextColor;
		}

		bool Filtered(GameServer game)
		{
			if (game.IsOnlineRoom)
				return false;

			var filters = Game.Settings.Game.MPGameFilters;
			if (game.State == (int)ServerState.GameStarted && !filters.HasFlag(MPGameFilters.Started))
				return true;

			if (game.State == (int)ServerState.WaitingPlayers && !filters.HasFlag(MPGameFilters.Waiting) && game.Players + game.Spectators != 0)
				return true;

			if (game.Players + game.Spectators == 0 && !filters.HasFlag(MPGameFilters.Empty))
				return true;

			if (!game.IsCompatible && !filters.HasFlag(MPGameFilters.Incompatible))
				return true;

			if (game.Protected && !filters.HasFlag(MPGameFilters.Protected))
				return true;

			return false;
		}

		public override void Tick()
		{
			if (Mode == MultiplayerServerMode.Online && !activeQuery && Game.RunTime >= nextOnlineRefreshAt)
				RefreshOnlineRooms();
		}

		bool disposed;
		protected override void Dispose(bool disposing)
		{
			if (disposing && !disposed)
			{
				disposed = true;
				callbackGeneration.Dispose();
				latencyProbe.Dispose();
				CancelOnlineQuery();
				onlineDirectory?.Dispose();
				lanGameProbe?.Dispose();
				NearbyGameNetworking.GamesChanged -= NearbyGamesChanged;
				NearbyGameNetworking.StopBrowsing();
			}

			base.Dispose(disposing);
		}
	}
}
