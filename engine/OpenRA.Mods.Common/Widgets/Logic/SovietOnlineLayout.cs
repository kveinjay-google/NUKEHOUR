// Copyright (c) NUKE HOUR contributors. Licensed under GPL-3.0-or-later.
using System;
using System.Linq;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	// Safe bounds and controls are in logical pixels. The chassis continues under
	// the notch, while live controls and their labels remain in the safe area.
	public readonly struct SovietOnlineFrame
	{
		public readonly WidgetBounds Content;
		public readonly WidgetBounds Heading;
		public readonly WidgetBounds Back;
		public readonly WidgetBounds Body;
		public readonly WidgetBounds Footer;
		public readonly int Gap;
		public readonly int Target;

		public SovietOnlineFrame(IosScreenSnapshot screen, bool touch)
		{
			var policy = IosMenuLayoutPolicy.Create(touch, screen);
			var safe = policy.SafeBounds;
			var margin = screen.LogicalPoints(policy.IsPhone ? 2 : 6);
			var rail = screen.LogicalPoints(policy.IsPhone ? 10 : 16);
			var x = Math.Max(safe.Left + margin, rail);
			var y = Math.Max(safe.Top + margin, rail);
			var right = Math.Min(safe.Right - margin, screen.EffectiveSize.Width - rail);
			var bottom = Math.Min(safe.Bottom - margin, screen.EffectiveSize.Height - rail);
			Content = new WidgetBounds(x, y, Math.Max(1, right - x), Math.Max(1, bottom - y));
			Gap = policy.Gap;
			Target = policy.MinimumTarget;
			var backWidth = Math.Min(screen.LogicalPoints(190), Content.Width / 5);
			Heading = new WidgetBounds(0, 0, Content.Width - Gap - backWidth, policy.HeaderHeight);
			Back = new WidgetBounds(Heading.Right + Gap, 0, backWidth, policy.HeaderHeight);
			Body = new WidgetBounds(0, Heading.Bottom + Gap, Content.Width, Math.Max(1, Content.Height - Heading.Bottom - Gap));
			Footer = new WidgetBounds(0, Body.Bottom - policy.FooterHeight, Content.Width, policy.FooterHeight);
		}

		public (WidgetBounds First, int Step, WidgetBounds Status) AccountRows(int count)
		{
			// Login and recovery show two rows. Registration needs a third.
			// Contract the gaps before sacrificing the input touch targets.
			count = Math.Clamp(count, 1, 3);
			var height = Footer.Y - Gap - Body.Y;
			var gap = Math.Clamp((height - count * Target - 26) / (count + 2), 1, Gap);
			var width = Math.Max(1, Math.Min(Body.Width - 4 * Gap, 1000));
			var left = (Body.Width - width) / 2;
			var statusHeight = Math.Clamp(height - count * Target - (count + 2) * gap, 26, Math.Max(54, Target));
			var status = new WidgetBounds(left, Footer.Y - Gap - statusHeight - gap, width, statusHeight);
			var available = status.Y - Body.Y - 2 * gap;
			var row = Math.Clamp((available - (count - 1) * gap) / count, 1, Target * 4 / 3);
			var y = Body.Y + gap + Math.Max(0, (available + gap - count * (row + gap)) / 2);
			return (new WidgetBounds(left, y, width, row), row + gap, status);
		}

		public WidgetBounds Cell(WidgetBounds area, int column, int columns, int row = 0, int rows = 1)
		{
			var w = area.Width + Gap;
			var h = area.Height + Gap;
			var x = area.X + column * w / columns;
			var y = area.Y + row * h / rows;
			return new WidgetBounds(x, y, area.X + (column + 1) * w / columns - Gap - x,
				area.Y + (row + 1) * h / rows - Gap - y);
		}
	}

	static class SovietOnlineLayout
	{
		public const string Panel = "soviet-console-panel";
		public const string Header = "soviet-console-header";
		public const string Control = "soviet-console-control";
		public const string Primary = "soviet-console-primary";
		public const string Card = "soviet-console-card";

		public static bool Enabled => LobbyPosterArt.SovietRooms;

		// An unfolded touch device can use the tablet idiom without opting into
		// safe-area clipping for the scene. Its controls still need the insets.
		public static IosScreenSnapshot Screen(Size size) =>
			IosScreenMetrics.SnapshotFor(size, forTouchControls: Platform.IsTouchFirst && Enabled);

		public static void Plate(Widget parent, string id, WidgetBounds bounds, string background = Panel)
		{
			var plate = parent.GetOrNull<BackgroundWidget>(id);
			if (plate == null)
			{
				plate = new BackgroundWidget { Id = id, Parent = parent, IgnoreMouseOver = true, IsVisible = () => Enabled };
				parent.Children.Insert(parent.Children.FirstOrDefault()?.Id == "CONSOLE_BASE" ? 1 : 0, plate);
			}
			plate.Background = background;
			plate.Bounds = bounds;
		}

		public static void Chassis(Widget root)
		{
			Plate(root, "CONSOLE_BASE", new WidgetBounds(0, 0, root.Bounds.Width, root.Bounds.Height), LobbyPosterArt.SovietConsole ? "nh-front-inner" : Panel);
		}

		public static void Title(Widget parent, LabelWidget title, string context = null)
		{
			var area = title.Bounds;
			Plate(parent, "CONSOLE_TITLE_PLATE", area, Header);
			if (!LobbyPosterArt.SovietConsole)
			{
				title.Font = area.Height < 46 ? "BigBold" : "MapBrowserTitle";
				title.Align = TextAlign.Center;
				title.VAlign = TextVAlign.Middle;
				title.CenterVerticallyOnGlyphs = true;
				title.TextColor = Color.White;
				IosResponsiveText.Configure(title, false);
				return;
			}

			var inset = Math.Clamp(area.Height / 4, 4, 18);
			var logo = parent.GetOrNull<ImageWidget>("CONSOLE_BRAND");
			var accent = parent.GetOrNull<LabelWidget>("CONSOLE_ACCENT");
			if (logo == null)
			{
				logo = new ImageWidget { Id = "CONSOLE_BRAND", IgnoreMouseOver = true };
				parent.AddChild(logo);
			}
			if (accent == null && context != null)
			{
				accent = new LabelWidget(Game.ModData) { Id = "CONSOLE_ACCENT", IgnoreMouseOver = true,
					GetText = () => context, Shadow = false };
				parent.AddChild(accent);
			}

			var span = Math.Min(area.Height * 3, area.Width / 4);
			var width = Game.Renderer.Fonts["SettingsBold"].Measure(title.GetText() ?? "").X;
			logo.Visible = span >= 90 && area.Width >= width + span + 4 * inset;
			if (logo.Visible)
				SovietMenuRail.PlaceBrand(logo, new WidgetBounds(area.X + inset, area.Y, span, area.Height));
			var left = inset + (logo.Visible ? span + 2 * inset : 0);
			title.VAlign = TextVAlign.Middle;
			title.Shadow = false;
			SovietMenuRail.PlaceTitle(title, accent, new WidgetBounds(area.X + left, area.Y,
				Math.Max(1, area.Width - left - inset), area.Height), inset);
			IosResponsiveText.Configure(title, false);
		}

		public static void Skin(Widget root)
		{
			switch (root)
			{
				case ScrollPanelWidget scroll:
					scroll.Background = scroll.Id is "SERVER_LIST" or "MISSION_LIST" or "MISSION_DESCRIPTION_PANEL"
						or "CONNECTION_DETAILS" or "LEADERBOARD_LIST" or "INFORMATION_SCROLL" ? "" : Panel;
					scroll.ScrollBarBackground = Panel;
					scroll.Button = Control;
					break;
				case ScrollItemWidget item:
					if (item.Background != Card)
						item.SetBackground(Card);
					break;
				case CheckboxWidget check:
					check.Background = Control;
					break;
				case ButtonWidget button:
					button.Background = button.Id switch
					{
						"LOCAL_MODE_BUTTON" or "ONLINE_MODE_BUTTON" => LobbyPosterArt.SovietConsole ? "nh-tab" : Control,
						"JOIN_BUTTON" or "CREATE_BUTTON" or "STARTGAME_BUTTON" or "ACCEPT_BUTTON" or "QUEUE_BUTTON" or
						"RECOVERY_CONTINUE" or "RETRY_BUTTON" or "SWITCH_BUTTON" => Primary,
						"FACTION_ALLIES" or "FACTION_SOVIETS" or "FACTION_YURI" => Card,
						_ => Control,
					};
					button.StretchBackground = button.PreserveBackgroundAspectRatio = false;
					button.VisualHeight = 0;
					break;
				case TextFieldWidget field:
					field.Background = Control;
					field.RankedPhoneMetalStyle = false;
					field.LeftMargin = field.RightMargin = 12;
					break;
				case BackgroundWidget plate:
					plate.Background = plate.Id switch
					{
						"CONSOLE_BASE" or "MISSIONBROWSER_PANEL" => LobbyPosterArt.SovietConsole ? "nh-front-inner" : Panel,
						"MAP_BG" or "MISSION_BG" or "MISSION_DETAIL" or "RANKED_CONTENT" => "",
						"HEADER" or "CONSOLE_TITLE_PLATE" or "CONNECTION_HEADER" => Header,
						"ROOM_FIELD" => Control,
						_ => Panel,
					};
					break;
			}

			foreach (var child in root.Children)
				Skin(child);
		}

		static void Hide(Widget root, params string[] ids)
		{
			foreach (var id in ids)
				if (root.GetOrNull(id) is Widget child)
					child.IsVisible = () => false;
		}

		static void Button(Widget panel, string id, WidgetBounds bounds, string background = Control)
		{
			var button = panel.Get<ButtonWidget>(id);
			button.Bounds = bounds;
			button.Background = background;
			var text = IosResponsiveText.SourceText(button);
			button.Font = Game.Renderer.Fonts["BigBold"].Measure(text).X <= bounds.Width - 28 && bounds.Height >= 48
				? "BigBold" : Game.Renderer.Fonts["SettingsBold"].Measure(text).X <= bounds.Width - 20 ? "SettingsBold" : "Bold";
			IosResponsiveText.Configure(button);
		}

		public static void Ranked(Widget root, Widget content, IosScreenSnapshot screen)
		{
			var frame = new SovietOnlineFrame(screen, Platform.IsIOS);
			root.Bounds = new WidgetBounds(0, 0, screen.EffectiveSize.Width, screen.EffectiveSize.Height);
			Chassis(root);
			content.Bounds = frame.Content;
			Hide(content, "FULL_ART", "SCENE", "RESULT_FRAME", "DOSSIER", "REGISTRATION_FRAME", "RECOVERY_FRAME",
				"OPERATION_SURFACE", "ACCOUNT_TITLE_FRAME", "ACCOUNT_FORM_FRAME");
			Skin(content);
			var title = content.GetOrNull<LabelWidget>("TITLE");
			if (title == null)
			{
				title = new LabelWidget(Game.ModData) { Id = "TITLE", Text = "lobby-poster-multiplayer", IsVisible = () => Enabled };
				content.AddChild(title);
			}
			title.Bounds = frame.Heading;
			if (content.GetOrNull("LOCAL_BUTTON") != null)
				title.GetText = () => FluentProvider.GetMessage("button-front-multiplayer");
			Title(content, title, content.GetOrNull("LOCAL_BUTTON") != null ? "M U L T I P L A Y E R" : null);
			Button(content, "BACK_BUTTON", frame.Back);
			if (content.GetOrNull("LOCAL_BUTTON") != null)
				Hub(content, frame);
			else if (content.GetOrNull("USERNAME") != null)
				Match(content, frame);
			else if (content.GetOrNull("LEADERBOARD_LIST") != null)
				Leaderboard(content, frame, screen);
			else if (content.GetOrNull("RESULT_EMBLEM") != null)
				Result(content, frame);
		}

		static void Hub(Widget panel, SovietOnlineFrame frame)
		{
			var slots = new[] { "LOCAL_BUTTON", "ONLINE_BUTTON", "RANKED_BUTTON", "LEADERBOARD_BUTTON" };
			for (var i = 0; i < slots.Length; i++)
			{
				var button = panel.Get<ButtonWidget>(slots[i]);
				var cell = frame.Cell(frame.Body, i % 2, 2, i / 2, 2);
				button.Bounds = cell;
				button.Background = Card;
				Hide(button, "CARD_FRAME", "CARD_PLATE", "CARD_ICON");
				var inset = Math.Min(frame.Gap, 9);
				var labelHeight = Math.Clamp(cell.Height / 4, Math.Min(36, cell.Height / 3), 62);
				var label = button.Get<LabelWidget>("CARD_TITLE");
				label.Bounds = new WidgetBounds(inset, cell.Height - labelHeight - inset / 2, cell.Width - 2 * inset, labelHeight);
				label.Align = TextAlign.Center;
				label.VAlign = TextVAlign.Middle;
				label.CenterVerticallyOnGlyphs = true;
				label.Font = labelHeight >= 44 ? "MapBrowserTitle" : labelHeight >= 34 ? "BigBold" : "SettingsBold";
				IosResponsiveText.Configure(label, false);
				button.Get("CARD_SCENE").Bounds = new WidgetBounds(inset, inset, cell.Width - 2 * inset,
					Math.Max(1, label.Bounds.Y - inset));
			}
		}

		static void Match(Widget panel, SovietOnlineFrame frame)
		{
			var gap = frame.Gap;
			var body = frame.Body;
			body.Height = frame.Footer.Y - gap - body.Y;
			Plate(panel, "CONSOLE_MATCH_BODY", body);
			var width = Math.Max(1, Math.Min(body.Width - 4 * gap, 1000));
			var left = (body.Width - width) / 2;
			var status = panel.Get<LabelWidget>("STATUS");
			status.WordWrap = status.AlignIndividualLines = true;
			status.Font = "SettingsRegular";
			var statusHeight = Math.Min(body.Height / 3, Math.Max(54, frame.Target));
			status.Bounds = new WidgetBounds(left, body.Bottom - statusHeight - gap, width, statusHeight);

			// Visibility is bound to the live controller, including recovery steps.
			// Only geometry changes; the keyboard, password and queue handlers stay intact.
			if (panel.Get("RECOVERY_CODES").IsVisible())
			{
				status.Bounds.Y = body.Y + gap;
				var codes = panel.Get<ScrollPanelWidget>("RECOVERY_CODES");
				codes.Bounds = new WidgetBounds(left, status.Bounds.Bottom + gap, width, Math.Max(1, body.Height - statusHeight - 3 * gap));
				var text = codes.Get<LabelWidget>("CODE_TEXT");
				text.Bounds = new WidgetBounds(gap, gap, Math.Max(1, width - 2 * gap - codes.ScrollbarWidth), 1);
				text.IncreaseHeightToFitCurrentText();
				codes.ContentHeight = text.Bounds.Bottom + gap;
				codes.ScrollToTop();
				Button(panel, "RECOVERY_CONTINUE", frame.Footer, Primary);
				return;
			}

			if (panel.Get("LOGIN_BUTTON").IsVisible())
			{
				var fields = new[] { "USERNAME", "PASSWORD", "CONFIRM_PASSWORD", "RECOVERY_CODE" }
					.Where(id => panel.Get(id).IsVisible()).ToArray();
				var form = frame.AccountRows(fields.Length);
				status.Bounds = form.Status;
				if (form.Status.Height < 40)
					status.Font = "Bold";
				var labelWidth = Math.Min(width / 3, 230);
				var row = form.First.Height;
				var y = form.First.Y;
				foreach (var field in fields)
				{
					var label = panel.Get<LabelWidget>(field + "_LABEL");
					label.Font = Game.Renderer.Fonts["SettingsBold"].Measure(label.GetText()).X <= labelWidth - gap ? "SettingsBold" : "Bold";
					label.Bounds = new WidgetBounds(left, y, labelWidth - gap, row);
					var input = panel.Get<TextFieldWidget>(field);
					input.Font = row >= 48 ? "IosRegular" : "SettingsRegular";
					input.Bounds = new WidgetBounds(left + labelWidth, y, width - labelWidth, row);
					y += form.Step;
				}

				var login = panel.Get("RECOVER_BUTTON").IsVisible();
				var actions = (login ? new[] { "LOGOUT_BUTTON", "RECOVER_BUTTON", "REGISTER_BUTTON", "LOGIN_BUTTON" }
					: new[] { "LOGOUT_BUTTON", "LOGIN_BUTTON", "REGISTER_BUTTON" }).Where(id => panel.Get(id).IsVisible()).ToArray();
				for (var i = 0; i < actions.Length; i++)
					Button(panel, actions[i], frame.Cell(frame.Footer, i, actions.Length), i == actions.Length - 1 ? Primary : Control);
				return;
			}

			var innerHeight = status.Bounds.Y - body.Y;
			var line = Math.Min(frame.Target, innerHeight / 4);
			var icon = Math.Max(1, Math.Min(128, innerHeight - 2 * line - gap));
			var badge = new WidgetBounds((body.Width - icon) / 2, body.Y + (innerHeight - icon - 2 * line) / 2, icon, icon);
			panel.Get("MATCH_BADGE").Bounds = panel.Get("MATCH_SIGNAL").Bounds = badge;
			var heading = panel.Get<LabelWidget>("MATCH_HEADING");
			heading.Bounds = new WidgetBounds(left, badge.Bottom, width, line);
			heading.Font = "SettingsTitle";
			panel.Get("ACCOUNT").Bounds = new WidgetBounds(left, heading.Bounds.Bottom, width, line);
			var visibleActions = new[] { "LOGOUT_BUTTON", "QUEUE_BUTTON", "CANCEL_BUTTON", "DECLINE_BUTTON", "ACCEPT_BUTTON" }
				.Where(id => panel.Get(id).IsVisible()).ToArray();
			for (var i = 0; i < visibleActions.Length; i++)
				Button(panel, visibleActions[i], frame.Cell(frame.Footer, i, visibleActions.Length),
					visibleActions[i] is "QUEUE_BUTTON" or "ACCEPT_BUTTON" ? Primary : Control);
		}

		// Fit complete rows at rest. Inter-item spacing is absent after the last row.
		internal static int FitRows(ScrollPanelWidget list, int target, int limit)
		{
			// Keep the following row outside the bottom padding of the viewport.
			list.ItemSpacing = Math.Max(list.ItemSpacing, list.TopBottomSpacing);
			var space = list.Bounds.Height - 2 * list.TopBottomSpacing + list.ItemSpacing;
			var count = Math.Clamp(space / (target + list.ItemSpacing), 1, limit);
			var step = Math.Max(target + list.ItemSpacing, space / count);
			list.Bounds.Height -= Math.Max(0, space - count * step);
			return step - list.ItemSpacing;
		}

		static void Leaderboard(Widget panel, SovietOnlineFrame frame, IosScreenSnapshot screen)
		{
			var h = Math.Max(32, frame.Target * 4 / 5);
			var area = frame.Body;
			var gap = frame.Gap;
			var list = panel.Get<ScrollPanelWidget>("LEADERBOARD_LIST");
			var status = panel.Get<LabelWidget>("STATUS");
			status.Font = "SettingsBold";
			status.Bounds = new WidgetBounds(0, area.Y, area.Width, h);
			IosResponsiveText.Configure(status, false);
			var header = panel.Get("HEADER");
			header.Bounds = new WidgetBounds(0, status.Bounds.Bottom + gap / 2, area.Width - list.ScrollbarWidth, h);
			RankedPanelLayout.Reflow(header, screen.EffectiveSize);
			list.Bounds = new WidgetBounds(0, header.Bounds.Bottom + gap / 2, area.Width, area.Bottom - header.Bounds.Bottom - gap / 2);
			list.ItemSpacing = gap / 3;
			RankedPanelLayout.LayoutLeaderboardRows(list, screen.EffectiveSize, FitRows(list, frame.Target, 9));
			foreach (var row in list.Children)
				foreach (var label in row.Children.OfType<LabelWidget>())
					IosResponsiveText.Configure(label, false);

			var box = list.Bounds;
			var icon = Math.Min(128, box.Height / 2);
			panel.Get("ARCHIVE_EMBLEM").Bounds = new WidgetBounds((box.Width - icon) / 2, box.Y + (box.Height - icon) / 2, icon, icon);
			var retry = panel.Get<ButtonWidget>("RETRY_BUTTON");
			panel.Get("ARCHIVE_EMBLEM").IsVisible = () => list.Children.Count == 0 && !retry.IsVisible();
			Button(panel, "RETRY_BUTTON", new WidgetBounds(box.Width / 3, box.Y + (box.Height - frame.Target) / 2,
				box.Width / 3, frame.Target), Primary);
		}

		static void Result(Widget panel, SovietOnlineFrame frame)
		{
			var box = frame.Body;
			Plate(panel, "CONSOLE_RESULT_BODY", box);
			var unit = box.Height / 8;
			var icon = Math.Min(150, 2 * unit);
			panel.Get("RESULT_EMBLEM").Bounds = new WidgetBounds((box.Width - icon) / 2, box.Y + (3 * unit - icon) / 2, icon, icon);
			var y = box.Y + 3 * unit;
			foreach (var id in new[] { "OPPONENT", "RESULT", "RATING", "STATUS" })
			{
				var label = panel.Get<LabelWidget>(id);
				label.Bounds = new WidgetBounds(frame.Gap, y, box.Width - 2 * frame.Gap, id == "STATUS" ? 2 * unit : unit);
				label.Font = id == "RESULT" ? "SettingsTitle" : "SettingsBold";
				label.WordWrap = label.AlignIndividualLines = id == "STATUS";
				y += unit;
			}
			panel.Get<ButtonWidget>("BACK_BUTTON").Background = Primary;
		}
	}
}
