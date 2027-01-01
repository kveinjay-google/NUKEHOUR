using System;
using System.Linq;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public sealed class ReplayArchiveLayoutLogic : ChromeLogic
	{
		readonly Widget panel;
		readonly bool console;
		Size lastPoints;
		bool toolsOpen, manageOpen;
		Size lastSize;
		Rectangle lastSafe;
		int lastRows = -1;
		Widget lastPlayerRow;
		[ObjectCreator.UseCtor]
		public ReplayArchiveLayoutLogic(Widget widget)
		{
			panel = widget;
			console = LobbyPosterArt.SovietConsole;
			if (console)
			{
				panel.Get("ARCHIVE_HEADER").AddChild(new SovietMenuRail { Id = "REPLAY_RAIL" });
				panel.Get("SEARCH_PLATE").IsVisible = () => false;
				panel.Get<TextFieldWidget>("REPLAY_SEARCH").Background = "soviet-console-card";
				foreach (var id in new[] { "REPLAY_LIST_CONTAINER", "DETAILS_WELL" })
					panel.Get(id).Get("CONTENT_SCRIM").IsVisible = () => false;
				foreach (var id in new[] { "TOOLS_PANEL", "ALERT_PANEL" })
					panel.Get(id).Get("READABILITY_SCRIM").IsVisible = () => false;
				foreach (var dropdown in panel.Get("FILTERS").Children.OfType<DropDownButtonWidget>())
				{
					dropdown.ShowSeparator = false;
					dropdown.PreparePanel += StyleFilterPopup;
				}
			}

			panel.Get<ButtonWidget>("FILTER_TOGGLE").OnClick = () => OpenTools(false);
			panel.Get<ButtonWidget>("MANAGE_TOGGLE").OnClick = () => OpenTools(true);
			panel.Get<ButtonWidget>("TOOLS_CLOSE").OnClick = CloseTools;
			panel.Get<ReplayArchiveModalWidget>("TOOLS_OVERLAY").OnDismiss = CloseTools;
			Apply();
		}
		void OpenTools(bool management) { toolsOpen = true; manageOpen = management; Apply(); }
		void CloseTools() { toolsOpen = false; Apply(); }
		static void Set(Widget w, Rectangle b) => w.Bounds = new WidgetBounds(b.X, b.Y, b.Width, b.Height);
		void Bounds(string id, int x, int y, int w, int h) => Set(panel.Get(id), new Rectangle(x, y, Math.Max(1, w), Math.Max(1, h)));
		public override void Tick()
		{
			var size = Game.Renderer.Resolution;
			var snapshot = IosScreenMetrics.SnapshotFor(size, forTouchControls: console && Platform.IsTouchFirst);
			if (lastSize != size || lastSafe != snapshot.SafeBounds || lastPoints != snapshot.NativePointSize ||
				lastRows != panel.Get("REPLAY_LIST").Children.Count ||
				lastPlayerRow != panel.Get("PLAYER_LIST").Children.LastOrDefault()) Apply();
		}
		void Apply()
		{
			lastSize = Game.Renderer.Resolution;
			var snapshot = IosScreenMetrics.SnapshotFor(lastSize, forTouchControls: console && Platform.IsTouchFirst);
			lastSafe = snapshot.SafeBounds;
			lastPoints = snapshot.NativePointSize;
			var layout = console ? ReplayArchiveLayout.ForConsole(Platform.IsTouchFirst, snapshot)
				: ReplayArchiveLayout.ForScreen(Platform.IsIOS, snapshot);
			var phone = layout.IsPhone;
			if (Platform.IsIOS) IosTouchMenuLogic.ApplyIosFonts(panel);
			if (phone)
			{
				panel.Get<CheckboxWidget>("RECORD_REPLAYS").Font = "SettingsRegular";
				panel.Get<ButtonWidget>("FILTER_TOGGLE").Font = "SettingsBold";
				panel.Get<ButtonWidget>("MANAGE_TOGGLE").Font = "SettingsBold";
			}
			var row = layout.RowHeight;
			Set(panel, new Rectangle(0, 0, lastSize.Width, lastSize.Height));
			Set(panel.Get("ARCHIVE_HEADER"), layout.Header);
			Bounds("TITLE", layout.Back.Right + 12, layout.Header.Y, layout.Header.Width - layout.Back.Width - row * 2 - 36, row);
			panel.Get<LabelWidget>("TITLE").Align = TextAlign.Center;
			Bounds("ARCHIVE_SUBTITLE", layout.Header.X + 12, layout.Header.Y + row, layout.Header.Width - 24, 20);
			panel.Get("ARCHIVE_SUBTITLE").IsVisible = () => false;
			Bounds("REPLAY_SEARCH", layout.Header.X + 12, layout.Header.Y + row + 4, layout.List.Width - 24, 36);
			Bounds("SEARCH_PLATE", layout.Header.X + 12, layout.Header.Y + row + 4, layout.List.Width - 24, 36);
			Bounds("SEARCH_HINT", layout.Header.X + 24, layout.Header.Y + row + 4, layout.List.Width - 48, 36);
			Bounds("RECORD_REPLAYS", layout.Header.X + layout.List.Width + 12, layout.Header.Y + row + 4, layout.Header.Width - layout.List.Width - 24, 36);
			Set(panel.Get("WATCH_BUTTON"), layout.Watch);
			Set(panel.Get("CANCEL_BUTTON"), layout.Back);
			Bounds("FILTER_TOGGLE", layout.Header.Right - row * 2 - 8, layout.Header.Y + 4, row * 2 - 4, row - 8);
			Bounds("MANAGE_TOGGLE", layout.List.X, layout.Watch.Y, Math.Min(layout.List.Width, layout.Watch.Width), row);
			var footerWidth = layout.Header.Width;
			var footerCell = (footerWidth - 24) / 4;
			var footerIds = new[] { "ARCHIVE_DELETE", "ARCHIVE_RENAME", "MANAGE_TOGGLE", "WATCH_BUTTON" };
			for (var i = 0; i < footerIds.Length; i++)
			{
				Bounds(footerIds[i], layout.Header.X + i * (footerCell + 8), layout.Watch.Y,
					i == 3 ? footerWidth - 3 * (footerCell + 8) : footerCell, row);
				if (phone) panel.Get<ButtonWidget>(footerIds[i]).Font = "SettingsBold";
			}
			Set(panel.Get("REPLAY_LIST_CONTAINER"), layout.List);
			Bounds("REPLAYBROWSER_LABEL_TITLE", 12, 0, layout.List.Width - 24, 32);
			Bounds("REPLAY_LIST", 0, 32, layout.List.Width, layout.List.Height - 32);
			var list = panel.Get<ScrollPanelWidget>("REPLAY_LIST");
			lastRows = list.Children.Count;
			list.Background = null;
			foreach (var item in list.Children)
			{
				item.Bounds.Width = Math.Max(1, list.Bounds.Width - 28);
				item.Bounds.Height = Platform.IsIOS ? Math.Max(row * 2, 112) : Math.Max(row * 2, 88);
				if (Platform.IsIOS)
					foreach (var label in item.Children.OfType<LabelWidget>())
						label.Font = label.Id == "TITLE" ? "SettingsBold" : "SettingsRegular";
				var thumb = Math.Min(item.Bounds.Width / 4, item.Bounds.Height - 20);
				var image = item.GetOrNull("COVER");
				if (image != null) image.Bounds = new WidgetBounds(8, 10, thumb, item.Bounds.Height - 23);
				var tx = thumb + 20;
				var tw = Math.Max(1, item.Bounds.Width - tx - 10);
				var title = item.GetOrNull("TITLE");
				if (title != null) title.Bounds = new WidgetBounds(tx, 4, tw, item.Bounds.Height / 4);
				var mode = item.GetOrNull("MODE");
				if (mode != null) mode.Bounds = new WidgetBounds(tx, item.Bounds.Height / 4, tw, item.Bounds.Height / 4);
				var meta = item.GetOrNull("META");
				if (meta != null) meta.Bounds = new WidgetBounds(tx, item.Bounds.Height / 2, tw, item.Bounds.Height / 4);
				var result = item.GetOrNull("RESULT");
				if (result != null) result.Bounds = new WidgetBounds(tx, item.Bounds.Height * 3 / 4, tw, item.Bounds.Height / 4 - 4);
			}
			list.Layout.AdjustChildren();
			list.ScrollBar = list.ContentHeight <= list.Bounds.Height ? ScrollBar.Hidden : ScrollBar.Right;
			Set(panel.Get("DETAILS_WELL"), layout.Details);
			Set(panel.Get("EMPTY_DETAILS"), layout.Details);
			foreach (var id in new[] { "REPLAY_LIST_CONTAINER", "DETAILS_WELL" })
			{
				var surface = panel.Get(id);
				Set(surface.Get("CONTENT_SCRIM"), new Rectangle(2, 2, surface.Bounds.Width - 4, surface.Bounds.Height - 4));
			}
			var dw = layout.Details.Width;
			var coverHeight = Math.Max(40, Math.Min(dw - 24, layout.Details.Height * (phone ? 30 : 40) / 100));
			var dx = layout.Details.X + 12;
			var dy = layout.Details.Y + 12;
			Bounds("RECORD_TITLE", dx, dy, dw - 24, 32);
			Bounds("RECORD_META", dx, dy + 34, dw - 24, 24);
			Bounds("RECORD_COVER", dx, dy + (phone ? 36 : 66), dw - 24, coverHeight);
			panel.Get("RECORD_META").IsVisible = () => !phone;
			panel.Get("COVER_CAPTION").IsVisible = () => false;
			Bounds("COVER_CAPTION", dx, dy + 66 + coverHeight, dw - 24, 24);
			panel.Get("MAP_PREVIEW_ROOT").IsVisible = () => false;
			var infoY = dy + coverHeight + (phone ? 44 : 100);
			var pw = dw - 24;
			Bounds("REPLAY_INFO", dx, infoY, pw, layout.Details.Bottom - infoY - 8);
			Bounds("DURATION", 0, 0, pw, 24);
			panel.Get<LabelWidget>("DURATION").Align = TextAlign.Left;
			Bounds("PLAYER_LIST", 0, 28, pw, layout.Details.Bottom - infoY - 36);
			var players = panel.Get<ScrollPanelWidget>("PLAYER_LIST");
			lastPlayerRow = players.Children.LastOrDefault();
			players.Background = null;
			foreach (var item in players.Children)
			{
				item.Bounds.Width = Math.Max(1, pw - 28);
				foreach (var child in item.Children)
					if (child is LabelWidget) child.Bounds.Width = Math.Max(1, item.Bounds.Width - child.Bounds.X - 8);
			}
			players.Layout.AdjustChildren();
			players.ScrollBar = players.ContentHeight <= players.Bounds.Height ? ScrollBar.Hidden : ScrollBar.Right;
			Bounds("EMPTY_LIST", 12, 48, layout.List.Width - 24, 80);
			LayoutOverlays(row, phone);
			if (console)
				LayoutConsole(layout);
		}

		static void StyleList(ScrollPanelWidget list)
		{
			list.Button = "soviet-console-control";
			list.ScrollBarBackground = "soviet-console-panel";
			foreach (var item in list.Children.OfType<ScrollItemWidget>())
				if (!string.IsNullOrEmpty(item.Background) && item.Background != "soviet-console-card")
					item.SetBackground("soviet-console-card");
		}

		static void StyleFilterPopup(Widget popup)
		{
			if (popup is ScrollPanelWidget list)
			{
				list.Background = "soviet-console-panel";
				StyleList(list);
			}
		}

		void LayoutConsole(ReplayArchiveLayout layout)
		{
			var row = layout.RowHeight;
			var header = layout.Header;
			Bounds("REPLAY_RAIL", -header.X, -header.Y, lastSize.Width, header.Y + row);
			Bounds("FILTER_TOGGLE", header.Right - 2 * row, header.Top, 2 * row, row);
			var title = panel.Get<LabelWidget>("TITLE");
			var accent = panel.Get<LabelWidget>("ARCHIVE_SUBTITLE");
			accent.GetText = () => "R E P L A Y S";
			accent.IsVisible = () => accent.Visible;
			SovietMenuRail.PlaceTitle(title, accent, title.Bounds, 10);
			var search = panel.Get<TextFieldWidget>("REPLAY_SEARCH");
			Set(search, layout.Search);
			search.LeftMargin = search.RightMargin = 14;
			search.Font = "SettingsRegular";
			Bounds("SEARCH_HINT", layout.Search.X + 14, layout.Search.Y, layout.Search.Width - 28, row);
			var hint = panel.Get<LabelWidget>("SEARCH_HINT");
			hint.Font = search.Font;
			hint.TextColor = Color.FromArgb(255, 182, 174, 160);

			var recording = panel.Get<CheckboxWidget>("RECORD_REPLAYS");
			Set(recording, layout.Recording);
			recording.ConfigureConsoleSwitch(Math.Min(layout.Recording.Width / 3, 2 * row), row);
			recording.Font = Game.Renderer.Fonts["SettingsBold"].Measure(recording.GetText()).X + 8 <= recording.LabelWidth ? "SettingsBold" : "Bold";
			panel.Get<LabelWidget>("REPLAYBROWSER_LABEL_TITLE").Font = "SettingsBold";
			panel.Get<LabelWidget>("RECORD_TITLE").Font = layout.IsPhone ? "SettingsBold" : "BigBold";
			panel.Get<LabelWidget>("DURATION").Font = "Regular";

			foreach (var id in new[] { "REPLAY_LIST", "PLAYER_LIST", "FILTER_AND_MANAGE_CONTAINER" })
				StyleList(panel.Get<ScrollPanelWidget>(id));
			foreach (var id in new[] { "WATCH_BUTTON", "CANCEL_BUTTON", "FILTER_TOGGLE", "MANAGE_TOGGLE", "ARCHIVE_DELETE",
				"ARCHIVE_RENAME", "MNG_RENSEL_BUTTON", "MNG_DELSEL_BUTTON", "MNG_DELALL_BUTTON", "TOOLS_CLOSE", "ALERT_CLOSE" })
			{
				var button = panel.Get<ButtonWidget>(id);
				button.Background = id is "WATCH_BUTTON" or "TOOLS_CLOSE" or "ALERT_CLOSE" ? "soviet-console-primary" : "soviet-console-control";
				button.Font = Game.Renderer.Fonts["IosTouchLabel"].Measure(button.GetText()).X + 16 <= button.Bounds.Width ? "IosTouchLabel" : "Bold";
				button.TruncateLabel = true;
				button.Shadow = false;
				if (id is "ARCHIVE_DELETE" or "MNG_DELSEL_BUTTON" or "MNG_DELALL_BUTTON")
					button.GetColor = () => Color.FromArgb(255, 255, 168, 145);
				var icon = button.GetOrNull("ACTION_ICON");
				if (icon != null)
					icon.IsVisible = () => false;
			}

			foreach (var button in panel.Get("FILTERS").Children.OfType<ButtonWidget>())
			{
				button.Background = "soviet-console-control";
				button.TruncateLabel = true;
				button.Font = "SettingsBold";
			}

			// On small phones put the minimap beside the title and duration.
			// The roster then retains a complete touchable row below it.
			if (layout.IsPhone && layout.Details.Height < 216)
			{
				var details = layout.Details;
				var size = Math.Min(60, details.Width / 3);
				var left = details.X + size + 16;
				var width = details.Right - left - 8;
				Bounds("RECORD_COVER", details.X + 8, details.Y + 8, size, size);
				Bounds("RECORD_TITLE", left, details.Y + 8, width, 28);
				Bounds("REPLAY_INFO", details.X + 8, details.Y + 36, details.Width - 16, details.Height - 44);
				Bounds("DURATION", left - details.X - 8, 0, width, 24);
				var rosterY = Math.Max(28, size - 20);
				Bounds("PLAYER_LIST", 0, rosterY, details.Width - 16, details.Height - 44 - rosterY);
				var players = panel.Get<ScrollPanelWidget>("PLAYER_LIST");
				players.ScrollBar = players.ContentHeight <= players.Bounds.Height ? ScrollBar.Hidden : ScrollBar.Right;
			}
		}

		void LayoutOverlays(int row, bool phone)
		{
			Bounds("TOOLS_OVERLAY", 0, 0, lastSize.Width, lastSize.Height);
			panel.Get("TOOLS_OVERLAY").IsVisible = () => toolsOpen;
			var safe = Platform.IsIOS || console ? lastSafe : new Rectangle(0, 0, lastSize.Width, lastSize.Height);
			var width = Math.Min(safe.Width - 16, 720);
			var height = Math.Min(safe.Height - 16, manageOpen ? 350 : 90 + (Math.Max(40, Math.Min(row, 56)) + 30) * 4);
			Bounds("TOOLS_PANEL", safe.X + (safe.Width - width) / 2, safe.Y + (safe.Height - height) / 2, width, height);
			Set(panel.Get("TOOLS_PANEL").Get("READABILITY_SCRIM"), new Rectangle(2, 2, width - 4, height - 4));
			Bounds("TOOLS_TITLE", 24, 12, width - 150, 40);
			panel.Get<LabelWidget>("TOOLS_TITLE").GetText = () => FluentProvider.GetMessage(manageOpen ? "replay-archive-manage" : "replay-archive-filters");
			Bounds("TOOLS_CLOSE", width - 116, 12, 92, 40);
			Bounds("FILTER_AND_MANAGE_CONTAINER", 16, 66, width - 32, height - 82);
			panel.Get("FILTER_AND_MANAGE_CONTAINER").IsVisible = () => !manageOpen;
			var fw = width - 62;
			var control = phone ? 44 : Math.Max(40, Math.Min(row, 56));
			var labelHeight = phone ? 20 : 24;
			var cellHeight = control + labelHeight + 6;
			Bounds("FILTERS", 0, 0, fw, cellHeight * 4 + 8);
			panel.Get("FILTERS_TITLE").IsVisible = () => false;
			var names = new[] { "GAMETYPE", "DATE", "DURATION", "MAPNAME", "PLAYER", "OUTCOME", "FACTION" };
			for (var i = 0; i < names.Length; i++)
			{
				var x = i % 2 * (fw / 2 + 4);
				var y = i / 2 * cellHeight;
				Bounds("FLT_" + names[i] + "_DESC", x, y, fw / 2 - 12, labelHeight);
				panel.Get<LabelWidget>("FLT_" + names[i] + "_DESC").Align = TextAlign.Left;
				if (phone)
				{
					panel.Get<LabelWidget>("FLT_" + names[i] + "_DESC").Font = "SettingsRegular";
					panel.Get<DropDownButtonWidget>("FLT_" + names[i] + "_DROPDOWNBUTTON").Font = "SettingsBold";
				}
				Bounds("FLT_" + names[i] + "_DROPDOWNBUTTON", x, y + labelHeight, fw / 2 - 12, control);
			}
			Bounds("FLT_RESET_BUTTON", fw / 2 + 4, cellHeight * 3 + labelHeight, fw / 2 - 12, control);
			if (phone)
			{
				panel.Get<ButtonWidget>("FLT_RESET_BUTTON").Font = "SettingsBold";
				panel.Get<ButtonWidget>("TOOLS_CLOSE").Font = "SettingsBold";
			}
			var filterPanel = panel.Get<ScrollPanelWidget>("FILTER_AND_MANAGE_CONTAINER");
			filterPanel.Background = null;
			filterPanel.Layout.AdjustChildren();
			filterPanel.ScrollBar = filterPanel.ContentHeight <= filterPanel.Bounds.Height ? ScrollBar.Hidden : ScrollBar.Right;
			Bounds("MANAGEMENT", 24, 76, width - 48, height - 92);
			panel.Get("MANAGEMENT").IsVisible = () => manageOpen;
			Bounds("MANAGE_TITLE", 0, 0, width - 48, 32);
			panel.Get<LabelWidget>("MANAGE_TITLE").GetText = () => FluentProvider.GetMessage("replay-archive-manage-hint");
			var actions = new[] { "MNG_RENSEL_BUTTON", "MNG_DELSEL_BUTTON", "MNG_DELALL_BUTTON" };
			for (var i = 0; i < actions.Length; i++) Bounds(actions[i], 0, 42 + i * 54, width - 48, 44);
			Bounds("REPLAY_ALERT", 0, 0, lastSize.Width, lastSize.Height);
			var aw = Math.Min(650, safe.Width - 16);
			var ah = Math.Min(310, safe.Height - 16);
			Bounds("ALERT_PANEL", safe.X + (safe.Width - aw) / 2, safe.Y + (safe.Height - ah) / 2, aw, ah);
			Set(panel.Get("ALERT_PANEL").Get("READABILITY_SCRIM"), new Rectangle(2, 2, aw - 4, ah - 4));
			Bounds("ALERT_TITLE", 36, 48, aw - 72, 38);
			Bounds("ALERT_MESSAGE", 48, 94, aw - 96, ah - 210);
			Bounds("ALERT_CLOSE", aw / 2 - 110, ah - 110, 220, 44);
		}
	}
}
