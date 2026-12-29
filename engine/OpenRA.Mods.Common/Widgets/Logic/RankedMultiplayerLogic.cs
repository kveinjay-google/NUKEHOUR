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
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Support;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public static class RankedPanelLayout
	{
		public const int PhoneBorderPoints = 2;

		public static string WrapGuideText(string text, int width, Func<string, int> measure)
		{
			var lines = SettingsLogic.WrapSettingsText(text, Math.Max(1, width), measure).Split('\n').ToList();
			for (var i = 1; i < lines.Count; i++)
				if (lines[i].Length > 0 && "。，、；：！？）】》".Contains(lines[i][0]) && lines[i - 1].Length > 1)
				{
					var starts = StringInfo.ParseCombiningCharacters(lines[i - 1]);
					var last = starts[starts.Length - 1];
					var moved = lines[i - 1][last..] + lines[i];
					var rewrapped = SettingsLogic.WrapSettingsText(moved, Math.Max(1, width), measure).Split('\n');
					lines[i - 1] = lines[i - 1][..last];
					lines[i] = rewrapped[0];
					if (rewrapped.Length > 1)
						lines.InsertRange(i + 1, rewrapped.Skip(1));
				}

			return string.Join("\n", lines);
		}


		public static bool CanLeaveMatch(RankedClientState state, bool busy) =>
			!busy && state is not (RankedClientState.Accepted or RankedClientState.Assigned);

		public static bool CanLogout(RankedClientState state) =>
			state is RankedClientState.Ready or RankedClientState.Error;

		public static WidgetBounds ContentBounds(IosScreenSnapshot snapshot, int maximumWidth, int maximumHeight)
		{
			var policy = IosMenuLayoutPolicy.Create(true, snapshot);
			if (!policy.IsPhone)
				return new WidgetBounds(snapshot.SafeBounds.X, snapshot.SafeBounds.Y,
					snapshot.SafeBounds.Width, snapshot.SafeBounds.Height);

			var border = snapshot.LogicalPoints(PhoneBorderPoints);
			var safe = snapshot.SafeBounds;
			return new WidgetBounds(
				safe.Left + border,
				safe.Top + border,
				Math.Max(1, safe.Width - 2 * border),
				Math.Max(1, safe.Height - 2 * border));
		}

		public static WidgetBounds DesktopArtworkBounds(Size viewport, Size artwork)
		{
			var fit = ButtonWidget.AspectFitBounds(new Rectangle(0, 0, viewport.Width, viewport.Height), artwork);
			return new WidgetBounds(fit.X, fit.Y, fit.Width, fit.Height);
		}

		internal static bool ScreenChanged(ref IosScreenSnapshot previous)
		{
			var next = SovietOnlineLayout.Screen(Game.Renderer.Resolution);
			if (next.EffectiveSize == previous.EffectiveSize && next.NativePointSize == previous.NativePointSize &&
				next.SafeBounds == previous.SafeBounds)
				return false;
			previous = next;
			return true;
		}

		public static void Apply(Widget root, int maximumWidth = 820, int maximumHeight = 620)
		{
			var content = root.GetOrNull("RANKED_CONTENT");
			if (content == null)
				return;
			var size = Game.Renderer.Resolution;
			var snapshot = SovietOnlineLayout.Screen(size);
			if (SovietOnlineLayout.Enabled)
			{
				SovietOnlineLayout.Ranked(root, content, snapshot);
				return;
			}

			content.Bounds = Platform.IsIOS ? ContentBounds(snapshot, maximumWidth, maximumHeight)
				: new WidgetBounds(0, 0, size.Width, size.Height);
			var phone = IosMenuLayoutPolicy.Create(Platform.IsIOS, snapshot).IsPhone;
			Reflow(content, size);
			ApplyResponsive(content, Platform.IsIOS, snapshot, Game.Settings.Game.MenuTheme == MenuThemeMode.TacticalRounded);
			if (Platform.IsIOS)
			{
				IosTouchMenuLogic.ApplyIosFonts(content);
				if (phone && content.GetOrNull("BACK_BUTTON") is ButtonWidget phoneBack)
				{
					// The wide desktop plate must fill the phone hit target rather
					// than collapsing to a thin strip behind enlarged text.
					phoneBack.PreserveBackgroundAspectRatio = false;
					phoneBack.VisualHeight = 0;
					phoneBack.Font = "SettingsBold";
				}
			}
			foreach (var id in new[] { "TITLE", "MATCH_HEADING" })
				if (content.GetOrNull<LabelWidget>(id) is LabelWidget heading)
				{
					heading.Font = "SettingsBold";
					heading.VAlign = TextVAlign.Middle;
				}

		}

		public static void ApplyResponsive(Widget content, bool isIos, IosScreenSnapshot snapshot, bool tactical = false)
		{
			var policy = IosMenuLayoutPolicy.Create(isIos, snapshot);
			var phone = policy.IsPhone;
			var tablet = isIos && !phone;
			var w = content.Bounds.Width;
			var h = content.Bounds.Height;
			var target = policy.MinimumTarget;
			var fullArt = content.GetOrNull("FULL_ART");
			var wholePage = fullArt != null;
			if (fullArt != null)
				fullArt.IsVisible = () => true;
			if (content is BackgroundWidget surface)
				surface.Background = phone ? "cc-ranked-armor-phone-shell" : wholePage ? "" : "cc-ranked-armor-shell";
			Widget Find(string id) => content.GetOrNull(id);
			foreach (var id in new[] { "ACCOUNT_TITLE_FRAME", "ACCOUNT_FORM_FRAME" })
				if (Find(id) is Widget frame)
					frame.IsVisible = () => tactical && !phone && content.GetOrNull("LOGIN_BUTTON")?.IsVisible() == true;
			void Place(string id, int x, int y, int width, int height)
			{
				var child = Find(id);
				if (child == null)
					return;
				child.Bounds = new WidgetBounds(x, y, width, height);
				Reflow(child, snapshot.EffectiveSize);
			}

			if (Find("RESULT_EMBLEM") != null)
			{
				var margin = Math.Max(4, h / 24);
				var buttonHeight = Math.Max(target, h / 10);
				var footer = h - margin - buttonHeight;
				var bodyTop = h * 30 / 100;
				var unit = Math.Max(1, (footer - bodyTop) / 7);
				var width = Math.Min(w * 9 / 10, 680);
				var left = (w - width) / 2;
				var emblem = unit;
				Place("RESULT_FRAME", 0, 0, w, h);
				Place("TITLE", left, 0, width, Math.Max(target, h / 10));
				Place("RESULT_EMBLEM", (w - emblem) / 2, bodyTop, emblem, emblem);
				Place("OPPONENT", left, bodyTop + unit, width, unit);
				Place("RESULT", left, bodyTop + 2 * unit, width, unit);
				Place("RATING", left, bodyTop + 3 * unit, width, unit);
				Place("STATUS", left, bodyTop + 4 * unit, width, unit * 2);
				var buttonWidth = Math.Min(width, 240);
				Place("BACK_BUTTON", (w - buttonWidth) / 2, footer, buttonWidth, buttonHeight);
				return;
			}

			if (Find("USERNAME") != null)
			{
				var left = w * (phone ? 44 : tablet ? 44 : 46) / 100;
				var width = w * 95 / 100 - left;
				var controlHeight = Math.Max(target, h * 9 / 100);
				Place("SCENE", w * 3 / 100, h * 16 / 100, w * 33 / 100, h * 48 / 100);
				var scene = Find("SCENE");
				if (scene != null)
					scene.IsVisible = () => !wholePage;
				Place("DOSSIER", w * 5 / 100, h * 68 / 100, w * 35 / 100, h * 13 / 100);
				var dossier = Find("DOSSIER");
				if (dossier != null)
					dossier.IsVisible = () => !phone && !wholePage;
				var operation = Find("OPERATION_SURFACE");
				if (operation != null)
					operation.IsVisible = () => !wholePage;
				Place("OPERATION_SURFACE", left - w / 100, h * 17 / 100, width + w * 2 / 100, h * 64 / 100);
				Place("TITLE", w * 5 / 100, h * 5 / 100, w * 90 / 100, h * 10 / 100);
				Place("MATCH_HEADING", left, h * 17 / 100, width, h * 12 / 100);
				Place("MATCH_SIGNAL", left + (width - h * 16 / 100) / 2, h * 30 / 100, h * 16 / 100, h * 16 / 100);
				var labelWidth = width * 25 / 100;
				var fieldX = left + labelWidth + w / 100;
				foreach (var row in new[] { ("USERNAME_LABEL", "USERNAME", 20), ("PASSWORD_LABEL", "PASSWORD", 36) })
				{
					Place(row.Item1, left, h * row.Item3 / 100, labelWidth, controlHeight);
					Place(row.Item2, fieldX, h * row.Item3 / 100, left + width - fieldX, controlHeight);
				}

				Place("ACCOUNT", phone && wholePage ? left : w * 5 / 100, h * (phone && wholePage ? 35 : 70) / 100, phone && wholePage ? width : w * 31 / 100, controlHeight);
				Place("STATUS", left, h * 51 / 100, width, h * 12 / 100);
				var gap = Math.Max(8, w / 100);
				var half = (width - gap) / 2;
				foreach (var pair in new[] { ("LOGIN_BUTTON", "REGISTER_BUTTON"), ("ACCEPT_BUTTON", "DECLINE_BUTTON") })
				{
					Place(pair.Item1, left, h * 65 / 100, half, controlHeight);
					Place(pair.Item2, left + half + gap, h * 65 / 100, width - half - gap, controlHeight);
				}

				Place("QUEUE_BUTTON", left, h * 65 / 100, width, controlHeight);
				Place("CANCEL_BUTTON", left, h * 65 / 100, width, controlHeight);
				Place("LOGOUT_BUTTON", w * 5 / 100, Math.Min(h * 85 / 100, h - controlHeight), w * 25 / 100, controlHeight);
				Place("BACK_BUTTON", w * 70 / 100, Math.Min(h * 85 / 100, h - controlHeight), w * 25 / 100, controlHeight);
			}
			else if (Find("LEADERBOARD_LIST") != null)
			{
				Place("TITLE", w * 5 / 100, h * 4 / 100, w * 90 / 100, h * 10 / 100);
				Place("SCENE", w * 5 / 100, h * 16 / 100, w * 90 / 100, h * 14 / 100);
				var scene = Find("SCENE");
				if (scene != null)
					scene.IsVisible = () => !wholePage;
				var statusY = 31;
				var headerY = 39;
				var listY = 47;
				Place("STATUS", w * 6 / 100, h * statusY / 100, w * 88 / 100, h * 7 / 100);
				Place("HEADER", w * 6 / 100, h * headerY / 100, w * 88 / 100, h * 7 / 100);
				Place("LEADERBOARD_LIST", w * 6 / 100, h * listY / 100, w * 88 / 100, h * (83 - listY) / 100);
				if (Find("LEADERBOARD_LIST") is ScrollPanelWidget list)
					LayoutLeaderboardRows(list, snapshot.EffectiveSize, Math.Max(48, target));
				var footerHeight = Math.Max(target, h * 9 / 100);
				Place("BACK_BUTTON", w * 70 / 100, Math.Min(h * 85 / 100, h - footerHeight), w * 25 / 100, footerHeight);
			}
			else if (Find("RESULT") != null)
			{
				Place("TITLE", w * 5 / 100, h * 5 / 100, w * 90 / 100, h * 10 / 100);
				Place("OPPONENT", w * 6 / 100, h * 22 / 100, w * 88 / 100, h * 9 / 100);
				Place("RESULT", w * 6 / 100, h * 35 / 100, w * 88 / 100, h * 14 / 100);
				Place("RATING", w * 6 / 100, h * 52 / 100, w * 88 / 100, h * 10 / 100);
				Place("STATUS", w * 6 / 100, h * 65 / 100, w * 88 / 100, h * 15 / 100);
				Place("BACK_BUTTON", w * 30 / 100, Math.Min(h * 85 / 100, h - target), w * 40 / 100, target);
			}
			else if (Find("LOCAL_BUTTON") != null)
			{
				var gap = policy.Gap;
				var margin = Math.Max(gap, w * 3 / 100);
				var headerHeight = Math.Max(target, h * 8 / 100);
				var footerHeight = Math.Max(target, h * 8 / 100);
				var cardWidth = (w - 2 * margin - gap) / 2;
				var cardTop = gap + headerHeight + gap;
				var footerTop = h - gap - footerHeight;
				var cardHeight = (footerTop - gap - cardTop - gap) / 2;
				Place("TITLE", margin, gap, w - 2 * margin, headerHeight);
				Place("LOCAL_BUTTON", margin, cardTop, cardWidth, cardHeight);
				Place("RANKED_BUTTON", margin + cardWidth + gap, cardTop, cardWidth, cardHeight);
				Place("ONLINE_BUTTON", margin, cardTop + cardHeight + gap, cardWidth, cardHeight);
				Place("LEADERBOARD_BUTTON", margin + cardWidth + gap, cardTop + cardHeight + gap, cardWidth, cardHeight);
				Place("BACK_BUTTON", w - margin - w / 5, footerTop, w / 5, footerHeight);
			}

			if (wholePage && phone)
			{
				var headerPage = Find("LOCAL_BUTTON") != null || Find("USERNAME") != null;
				var headerHeight = Math.Max(target + 12, snapshot.EffectiveSize.Height * 13 / 100);
				Place("TITLE", w * 22 / 100, 0, w * 56 / 100, headerPage ? headerHeight : Math.Max(24, h * 7 / 100));
				Place("BACK_BUTTON", headerPage ? w * 83 / 100 : w * 70 / 100, headerPage ? 4 : h - target - 4,
					headerPage ? w * 17 / 100 : w * 25 / 100, target);
				if (headerPage && Find("BACK_BUTTON") is ButtonWidget back)
					back.GetText = () => "← " + FluentProvider.GetMessage("button-back");
				if (Find("LOCAL_BUTTON") != null)
				{
					var gap = Math.Max(4, w / 100);
					var cw = (w - gap) / 2;
					var ch = (h - headerHeight - gap - 2) / 2;
					foreach (var slot in new[] { ("LOCAL_BUTTON", 0, headerHeight), ("RANKED_BUTTON", cw + gap, headerHeight),
						("ONLINE_BUTTON", 0, headerHeight + ch + gap), ("LEADERBOARD_BUTTON", cw + gap, headerHeight + ch + gap) })
					{
						Place(slot.Item1, slot.Item2, slot.Item3, cw, ch);
						var button = Find(slot.Item1);
						foreach (var id in new[] { "CARD_SCENE", "CARD_FRAME", "CARD_PLATE" })
							if (button.GetOrNull(id) is Widget decoration) decoration.IsVisible = () => false;
						var right = slot.Item1 is "RANKED_BUTTON" or "LEADERBOARD_BUTTON";
						var lower = slot.Item1 is "ONLINE_BUTTON" or "LEADERBOARD_BUTTON";
						var plateY = lower ? 699 : 354;
						var iconBounds = PhoneHubArtworkBounds(new WidgetBounds(right ? 1070 : 142, plateY, 80, 80), snapshot, content.Bounds);
						var textBounds = PhoneHubArtworkBounds(new WidgetBounds(right ? 1190 : 262, plateY, 580, 80), snapshot, content.Bounds);
						if (button.GetOrNull("CARD_ICON") is Widget icon)
						{
							icon.IsVisible = () => true;
							icon.Bounds = new WidgetBounds(iconBounds.X - button.Bounds.X, iconBounds.Y - button.Bounds.Y, iconBounds.Width, iconBounds.Height);
						}
						if (button.GetOrNull("CARD_TITLE") is LabelWidget label)
						{
							label.Bounds = new WidgetBounds(textBounds.X - button.Bounds.X, textBounds.Y - button.Bounds.Y, textBounds.Width, textBounds.Height);
							label.VAlign = TextVAlign.Middle;
						}
					}
				}
				else if (Find("USERNAME") != null)
				{
					// The compact form must remain readable even when themed page
					// artwork is unavailable; do not reserve an empty left column.
					var left = w * 5 / 100;
					var width = w * 90 / 100;
					var labelWidth = width * 32 / 100;
					foreach (var id in new[] { "LOGIN_BUTTON", "REGISTER_BUTTON", "QUEUE_BUTTON", "CANCEL_BUTTON", "ACCEPT_BUTTON", "DECLINE_BUTTON", "LOGOUT_BUTTON" })
						if (Find(id) is ButtonWidget action)
						{
							action.PreserveBackgroundAspectRatio = false;
							action.VisualHeight = 0;
						}
					foreach (var row in new[] { ("USERNAME_LABEL", "USERNAME", 24), ("PASSWORD_LABEL", "PASSWORD", 42) })
					{
						Place(row.Item1, left, h * row.Item3 / 100, labelWidth, target);
						Place(row.Item2, left + labelWidth, h * row.Item3 / 100, width - labelWidth, target);
						if (Find(row.Item2) is TextFieldWidget field)
						{ field.RankedPhoneMetalStyle = true; field.LeftMargin = 12; field.RightMargin = 12; }
					}
					Place("STATUS", left, h * 60 / 100, width, h * 14 / 100);
					Place("ACCOUNT", left, h * 18 / 100, width, target);
					Place("MATCH_HEADING", left, h * 32 / 100, width, target);
					Place("MATCH_SIGNAL", left + width / 2 - target / 2, h * 32 / 100 + target + 4, target, target);
					var buttonWidth = (width - 12) / 2;
					foreach (var pair in new[] { ("LOGIN_BUTTON", "REGISTER_BUTTON"), ("ACCEPT_BUTTON", "DECLINE_BUTTON") })
					{
						Place(pair.Item1, left, h * 78 / 100, buttonWidth, target);
						Place(pair.Item2, left + buttonWidth + 12, h * 78 / 100, buttonWidth, target);
					}
					Place("QUEUE_BUTTON", left, h * 78 / 100, width, target);
					Place("CANCEL_BUTTON", left, h * 78 / 100, width, target);
					Place("LOGOUT_BUTTON", left, 4, width / 5, target);
				}
			}

			if (wholePage && !phone)
			{
				// These coordinates belong to complete device-authored pages, not
				// a generic arrangement of cropped panels. Paint and input use the
				// same uniformly fitted content rectangle.
				Place("TITLE", w * (tablet ? 5 : 36) / 100, h / 100, w * (tablet ? 90 : 50) / 100, h * 5 / 100);
				if (Find("BACK_BUTTON") is ButtonWidget back)
				{
					back.Background = "";
					back.VisualHeight = 0;
					back.TextColor = Color.White;
					// Complete hub artwork already supplies the return-arrow label.
					if (Find("LOCAL_BUTTON") != null)
						back.GetText = () => string.Empty;
				}

				Place("BACK_BUTTON", w * 87 / 100, Math.Min(h * 92 / 100, h - Math.Max(target, h * 6 / 100)), w * 10 / 100, Math.Max(target, h * 6 / 100));
				if (tablet)
				{
					var hub = Find("LOCAL_BUTTON") != null;
					if (hub)
					{
						if (Find("TITLE") is Widget title)
							title.IsVisible = () => false;
						if (Find("BACK_BUTTON") is ButtonWidget hubBack)
							hubBack.GetText = () => string.Empty;
					}
					Place("BACK_BUTTON", w * (hub ? 86 : 79) / 100, h * (hub ? 91 : 88) / 100,
						w * (hub ? 11 : 18) / 100, Math.Max(target, h * (hub ? 7 : 9) / 100));
				}
				if (Find("LOCAL_BUTTON") != null)
				{
					var top = tablet ? 6 : 7;
					var lower = tablet ? 47 : 48;
					var height = tablet ? 40 : 39;
					foreach (var slot in new[] { ("LOCAL_BUTTON", 2, top), ("RANKED_BUTTON", 51, top),
						("ONLINE_BUTTON", 2, lower), ("LEADERBOARD_BUTTON", 51, lower) })
					{
						Place(slot.Item1, w * slot.Item2 / 100, h * slot.Item3 / 100, w * 47 / 100, h * height / 100);
						var button = Find(slot.Item1);
						foreach (var id in new[] { "CARD_SCENE", "CARD_FRAME", "CARD_PLATE", "CARD_ICON" })
						{
							var decoration = button.GetOrNull(id);
							if (decoration != null)
								decoration.IsVisible = () => false;
						}

						var label = button.GetOrNull("CARD_TITLE");
						if (label != null)
							label.Bounds = new WidgetBounds(button.Bounds.Width * 27 / 100, button.Bounds.Height * (tablet ? 79 : 74) / 100,
								button.Bounds.Width * 63 / 100, button.Bounds.Height * 20 / 100);
					}
				}
				else if (Find("USERNAME") != null)
				{
					var left = w * 54 / 100;
					var width = w * 39 / 100;
					var controlHeight = Math.Max(target, h * 8 / 100);
					Place("MATCH_HEADING", left, h * 17 / 100, width, h * 12 / 100);
					Place("MATCH_SIGNAL", left + (width - h * 16 / 100) / 2, h * 30 / 100, h * 16 / 100, h * 16 / 100);
					foreach (var row in new[] { ("USERNAME_LABEL", "USERNAME", 23), ("PASSWORD_LABEL", "PASSWORD", 37) })
					{
						Place(row.Item1, left, h * row.Item3 / 100, width * 25 / 100, controlHeight);
						Place(row.Item2, left + width * 28 / 100, h * row.Item3 / 100, width * 72 / 100, controlHeight);
					}

					Place("ACCOUNT", w * 20 / 100, h * 68 / 100, w * 21 / 100, controlHeight);
					Place("STATUS", left, h * 51 / 100, width, h * 12 / 100);
					foreach (var pair in new[] { ("LOGIN_BUTTON", "REGISTER_BUTTON"), ("ACCEPT_BUTTON", "DECLINE_BUTTON") })
					{
						Place(pair.Item1, left, h * 68 / 100, width * 47 / 100, controlHeight);
						Place(pair.Item2, left + width * 53 / 100, h * 68 / 100, width * 47 / 100, controlHeight);
					}

					Place("QUEUE_BUTTON", left, h * 68 / 100, width, controlHeight);
					Place("CANCEL_BUTTON", left, h * 68 / 100, width, controlHeight);
					Place("LOGOUT_BUTTON", w * 6 / 100, Math.Min(h * 92 / 100, h - Math.Max(target, h * 6 / 100)), w * 23 / 100, Math.Max(target, h * 6 / 100));
					if (tactical)
					{
						// Reference page 37 groups account entry on the left; the
						// harbor remains visible to the right of the form.
						var formLeft = w * 7 / 100;
						var formWidth = w * 42 / 100;
						var labelHeight = Math.Max(24, h * 5 / 100);
						Place("BACK_BUTTON", formLeft, h * 5 / 100, w * 14 / 100, Math.Max(target, h * 7 / 100));
						if (Find("BACK_BUTTON") is ButtonWidget accountBack)
							accountBack.Background = "cc-ranked-desktop-secondary";
						Place("ACCOUNT_TITLE_FRAME", w * 2 / 100, h * 14 / 100, w * 96 / 100, h * 10 / 100);
						Place("ACCOUNT_FORM_FRAME", w * 2 / 100, h * 26 / 100, w * 48 / 100, h * 72 / 100);
						Place("TITLE", formLeft, h * 15 / 100, w * 86 / 100, h * 8 / 100);
						Place("USERNAME_LABEL", formLeft, h * 29 / 100, formWidth, labelHeight);
						Place("USERNAME", formLeft, h * 35 / 100, formWidth, controlHeight);
						Place("PASSWORD_LABEL", formLeft, h * 49 / 100, formWidth, labelHeight);
						Place("PASSWORD", formLeft, h * 55 / 100, formWidth, controlHeight);
						Place("STATUS", formLeft, h * 65 / 100, formWidth, h * 10 / 100);
						Place("LOGIN_BUTTON", formLeft, h * 77 / 100, formWidth, controlHeight);
						Place("REGISTER_BUTTON", formLeft, h * 88 / 100, formWidth, controlHeight);
						Place("ACCOUNT_GUIDE", w * 53 / 100, h * 26 / 100, w * 40 / 100, h * 72 / 100);
					}

				}
				else if (Find("LEADERBOARD_LIST") != null)
				{
					Place("STATUS", w * 6 / 100, h * 31 / 100, w * 88 / 100, h * 5 / 100);
					Place("HEADER", w * 6 / 100, h * 37 / 100, w * 88 / 100, h * 6 / 100);
					Place("LEADERBOARD_LIST", w * 6 / 100, h * 43 / 100, w * 88 / 100, h * 42 / 100);
					if (Find("LEADERBOARD_LIST") is ScrollPanelWidget list)
						LayoutLeaderboardRows(list, snapshot.EffectiveSize, Math.Max(48, target));
				}
			}

			if (tactical && Find("LEADERBOARD_LIST") != null)
			{
				var margin = Math.Max(8, w * 4 / 100);
				var headerHeight = Math.Max(target, h * 8 / 100);
				Place("TITLE", margin, h * 3 / 100, w - 2 * margin, headerHeight);
				Place("STATUS", margin, h * 14 / 100, w - 2 * margin, Math.Max(24, h * 6 / 100));
				Place("HEADER", margin, h * 22 / 100, w - 2 * margin, headerHeight);
				var listTop = h * 22 / 100 + headerHeight;
				var footerTop = h - headerHeight - margin;
				Place("LEADERBOARD_LIST", margin, listTop, w - 2 * margin, Math.Max(target, footerTop - Math.Max(8, h / 100) - listTop));
				Place("BACK_BUTTON", w - margin - w / 4, footerTop, w / 4, headerHeight);
				if (Find("BACK_BUTTON") is ButtonWidget tacticalBack)
				{
					tacticalBack.Background = "cc-mp-control";
					tacticalBack.StretchBackground = false;
					tacticalBack.PreserveBackgroundAspectRatio = false;
				}
			}

			if (Find("MATCH_BADGE") is Widget badge && Find("MATCH_SIGNAL") is Widget signal)
				badge.Bounds = signal.Bounds;

			if (Find("ARCHIVE_EMBLEM") != null && Find("LEADERBOARD_LIST") is Widget archive)
			{
				var area = archive.Bounds;
				var size = Math.Min(area.Width / 3, area.Height / 2);
				Place("ARCHIVE_EMBLEM", area.X + (area.Width - size) / 2, area.Y + (area.Height - size) / 2, size, size);
			}

			if (Find("RETRY_BUTTON") != null && Find("LEADERBOARD_LIST") is Widget leaderboardList)
			{
				var retryHeight = Math.Max(target, h / 12);
				var retryWidth = Math.Min(w / 2, 210);
				var area = leaderboardList.Bounds;
				Place("RETRY_BUTTON", area.X + (area.Width - retryWidth) / 2,
					area.Y + (area.Height - retryHeight) / 2, retryWidth, retryHeight);
			}

			if (Find("LEADERBOARD_LIST") != null && Find("BACK_BUTTON") is ButtonWidget leaderboardBack)
			{
				leaderboardBack.Background = tactical ? "cc-mp-control" : "cc-ranked-desktop-secondary";
				leaderboardBack.StretchBackground = true;
				leaderboardBack.PreserveBackgroundAspectRatio = false;
				leaderboardBack.GetText = () => "←";
			}

		}

		// The phone artwork is sliced at 120/28 source pixels. Its center is
		// aspect-filled independently of the safe-area content rectangle.
		public static WidgetBounds PhoneHubArtworkBounds(WidgetBounds source, IosScreenSnapshot snapshot, WidgetBounds content)
		{
			var width = snapshot.EffectiveSize.Width;
			var height = snapshot.EffectiveSize.Height;
			var scale = Math.Min(width / 1850d, height / 850d);
			var rail = Math.Max(1, (int)Math.Round(36 * scale));
			var top = Math.Max(1, (int)Math.Round(120 * scale));
			var bottom = Math.Min(height - top - 1, Math.Max(1, (int)Math.Round(28 * scale)));
			var targetWidth = width - 2 * rail;
			var targetHeight = height - top - bottom;
			var sourceWidth = 1778;
			var sourceHeight = 702;
			var cropWidth = sourceWidth;
			var cropHeight = sourceHeight;
			if (sourceWidth / (double)sourceHeight > targetWidth / (double)targetHeight)
				cropWidth = Math.Clamp((int)Math.Round(sourceHeight * targetWidth / (double)targetHeight), 1, sourceWidth);
			else
				cropHeight = Math.Clamp((int)Math.Round(sourceWidth * targetHeight / (double)targetWidth), 1, sourceHeight);
			var cropX = 36 + (sourceWidth - cropWidth) / 2;
			var cropY = 120 + (sourceHeight - cropHeight) / 2;
			int X(int x) => rail + (int)Math.Round((x - cropX) * targetWidth / (double)cropWidth) - content.X;
			int Y(int y) => top + (int)Math.Round((y - cropY) * targetHeight / (double)cropHeight) - content.Y;
			return new WidgetBounds(X(source.X), Y(source.Y), X(source.Right) - X(source.X), Y(source.Bottom) - Y(source.Y));
		}

		public static void LayoutLeaderboardRows(ScrollPanelWidget list, Size viewport, int rowHeight)
		{
			foreach (var row in list.Children)
				row.Height = new IntegerExpression(rowHeight.ToString(CultureInfo.InvariantCulture));
			Reflow(list, viewport);
			list.Layout.AdjustChildren();
		}

		public static void Reflow(Widget parent, Size viewport)
		{
			foreach (var child in parent.Children)
			{
				var variables = new Dictionary<string, int>
				{
					{ "WINDOW_WIDTH", viewport.Width }, { "WINDOW_HEIGHT", viewport.Height },
					{ "PARENT_WIDTH", parent.Bounds.Width }, { "PARENT_HEIGHT", parent.Bounds.Height },
				};
				var width = child.Width?.Evaluate(variables) ?? child.Bounds.Width;
				var height = child.Height?.Evaluate(variables) ?? child.Bounds.Height;
				variables["WIDTH"] = width;
				variables["HEIGHT"] = height;
				// ScrollPanel owns row Y positions and scroll offsets.
				var y = parent is ScrollPanelWidget ? child.Bounds.Y : child.Y?.Evaluate(variables) ?? 0;
				child.Bounds = new WidgetBounds(child.X?.Evaluate(variables) ?? 0, y, width, height);
				Reflow(child, viewport);
			}
		}
	}

	public sealed class MultiplayerHubLogic : ChromeLogic
	{
		readonly Widget root;
		IosScreenSnapshot lastScreen;
		MenuThemeMode? lastTheme;

		[ObjectCreator.UseCtor]
		public MultiplayerHubLogic(
			Widget widget, Action onExit, Action openOnline, Action openLocal,
			Action openRanked, Action openLeaderboard)
		{
			root = widget;
			void Open(Action action, bool restricted = true)
			{
				if (restricted && ReleaseEditionNotice.BlockRestrictedMode()) return;
				Ui.CloseWindow();
				action();
			}

			widget.Get<ButtonWidget>("RANKED_BUTTON").OnClick = () => Open(openRanked);
			widget.Get<ButtonWidget>("ONLINE_BUTTON").OnClick = () => Open(openOnline, false);
			widget.Get<ButtonWidget>("LOCAL_BUTTON").OnClick = () => Open(openLocal, false);
			widget.Get<ButtonWidget>("LEADERBOARD_BUTTON").OnClick = () => Open(openLeaderboard);
			widget.Get<ButtonWidget>("BACK_BUTTON").OnClick = () => { Ui.CloseWindow(); onExit(); };
			bool RankedUnavailable() =>
				!ReleaseEditionPolicy.RestrictedModes &&
				(!Game.Settings.Game.EnableRanked || string.IsNullOrWhiteSpace(Game.Settings.Game.RankedLobbyUrl));
			widget.Get<ButtonWidget>("RANKED_BUTTON").IsDisabled = RankedUnavailable;
			widget.Get<ButtonWidget>("LEADERBOARD_BUTTON").IsDisabled = RankedUnavailable;
			foreach (var id in new[] { "RANKED_BUTTON", "ONLINE_BUTTON", "LOCAL_BUTTON", "LEADERBOARD_BUTTON" })
			{
				var button = widget.Get<ButtonWidget>(id);
				button.Get<LabelWidget>("CARD_TITLE").GetColor = () => button.IsDisabled()
					? Color.FromArgb(255, 150, 145, 137)
					: button.IsVisuallyPressed || Ui.MouseOverWidget == button
						? Color.White : Color.FromArgb(255, 232, 232, 232);
			}
		}

		public override void Tick()
		{
			if (RankedPanelLayout.ScreenChanged(ref lastScreen) || lastTheme != Game.Settings.Game.MenuTheme)
			{
				RankedPanelLayout.Apply(root, 760, 560);
				lastTheme = Game.Settings.Game.MenuTheme;
				if (SovietOnlineLayout.Enabled)
					return;
				var tactical = lastTheme == MenuThemeMode.TacticalRounded;
				root.Get("FULL_ART").IsVisible = () => !tactical;
				if (tactical)
				{
					var content = root.Get("RANKED_CONTENT");
					content.Bounds = Platform.IsIOS
						? RankedPanelLayout.ContentBounds(lastScreen, 760, 560)
						: new WidgetBounds(0, 0, lastScreen.EffectiveSize.Width, lastScreen.EffectiveSize.Height);
					var w = content.Bounds.Width;
					var h = content.Bounds.Height;
					var gap = Math.Max(8, w / 100);
					var cw = (w - 3 * gap) / 2;
					var ch = (h - 3 * gap) / 2;
					foreach (var slot in new[] { ("LOCAL_BUTTON", 0, 0), ("ONLINE_BUTTON", 1, 0), ("RANKED_BUTTON", 0, 1), ("LEADERBOARD_BUTTON", 1, 1) })
					{
						var button = content.Get<ButtonWidget>(slot.Item1);
						button.Bounds = new WidgetBounds(gap + slot.Item2 * (cw + gap), gap + slot.Item3 * (ch + gap), cw, ch);
						foreach (var id in new[] { "CARD_SCENE", "CARD_FRAME", "CARD_PLATE", "CARD_ICON" }) button.Get(id).IsVisible = () => true;
						button.Get("CARD_SCENE").Bounds = new WidgetBounds(4, 4, cw - 8, ch * 72 / 100);
						button.Get("CARD_FRAME").Bounds = new WidgetBounds(0, 0, cw, ch);
						button.Get("CARD_PLATE").Bounds = new WidgetBounds(4, ch * 72 / 100, cw - 8, ch * 28 / 100 - 4);
						var iconSize = Math.Max(30, ch * 19 / 100);
						button.Get("CARD_ICON").Bounds = new WidgetBounds(cw / 9, ch * 76 / 100, iconSize, iconSize);
						button.Get("CARD_TITLE").Bounds = new WidgetBounds(cw / 4, ch * 72 / 100, cw * 70 / 100, ch * 28 / 100);
					}
					var back = content.Get<ButtonWidget>("BACK_BUTTON");
					back.Background = "lobby-metal-control";
					back.Bounds = new WidgetBounds(gap + 6, gap + 6, Math.Min(140, w / 6), 44);
					back.PreserveBackgroundAspectRatio = false;
					back.VisualHeight = 0;
					back.GetText = () => FluentProvider.GetMessage("button-back");
				}

			}
		}
	}

	public sealed class RankedMatchLogic : ChromeLogic
	{
		readonly Widget root;
		readonly RankedLobbyClient client;
		readonly RankedClientController controller;
		readonly Action<RankedMatchAssignment> onAssigned;
		readonly TextFieldWidget username;
		readonly PasswordFieldWidget password;
		readonly PasswordFieldWidget confirmation;
		readonly PasswordFieldWidget recoveryCode;
		bool recovering;
		bool recoveryPasswordStep;
		bool registering;
		bool reviewingRecovery;
		string recoveryText;
		readonly LabelWidget status;
		volatile bool busy;
		volatile bool initializationStarted;
		string statusText;
		long nextPoll;
		IosScreenSnapshot lastScreen;
		bool lastLoginVisible;
		bool lastLogoutVisible;
		RankedClientState lastLayoutState;
		bool disposed;

		[ObjectCreator.UseCtor]
		public RankedMatchLogic(Widget widget, Action onExit, Action<RankedMatchAssignment> onAssigned)
		{
			root = widget;
			this.onAssigned = onAssigned;
			username = widget.Get<TextFieldWidget>("USERNAME");
			password = widget.Get<PasswordFieldWidget>("PASSWORD");
			confirmation = widget.Get<PasswordFieldWidget>("CONFIRM_PASSWORD");
			recoveryCode = widget.Get<PasswordFieldWidget>("RECOVERY_CODE");
			status = widget.Get<LabelWidget>("STATUS");
			status.GetText = () => statusText ?? (controller?.State == RankedClientState.Proposal ? ProposalText(controller.QueueStatus) : FluentProvider.GetMessage(recovering ? (recoveryPasswordStep ? "label-ranked-recover-password-hint" : "label-ranked-recover-hint") : reviewingRecovery ? "label-ranked-recovery-heading" :
				registering ? (busy ? "label-ranked-registering" : "label-ranked-registration-hint") : StatusMessage(controller?.State ?? RankedClientState.SignedOut)));

			var http = HttpClientFactory.Create();
			http.Timeout = TimeSpan.FromSeconds(10);
			client = new RankedLobbyClient(http,
				RankedLobbyClient.ParseBaseUri(Game.Settings.Game.RankedLobbyUrl));
			var sessions = new RankedSessionManager(client, RankedCredentialStoreFactory.Create());
			controller = new RankedClientController(
				client, sessions, RankedInstallationIdentity.FromLocalProfile,
				() => RankedCompatibility.FromActiveMod(Game.Settings.Game.RankedRegion));

			var login = widget.Get<ButtonWidget>("LOGIN_BUTTON");
			var register = widget.Get<ButtonWidget>("REGISTER_BUTTON");
			widget.Get("REGISTRATION_FRAME").IsVisible = () => registering || recovering ||
				(login.IsVisible() && IosMenuLayoutPolicy.Create(Platform.IsIOS, IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution)).IsPhone);
			var queue = widget.Get<ButtonWidget>("QUEUE_BUTTON");
			var cancel = widget.Get<ButtonWidget>("CANCEL_BUTTON");
			var accept = widget.Get<ButtonWidget>("ACCEPT_BUTTON");
			var decline = widget.Get<ButtonWidget>("DECLINE_BUTTON");
			var logout = widget.Get<ButtonWidget>("LOGOUT_BUTTON");

			login.IsVisible = register.IsVisible = () => !reviewingRecovery && controller.State is RankedClientState.SignedOut or RankedClientState.Error;
			if (widget.GetOrNull("ACCOUNT_GUIDE") is Widget guide)
				guide.IsVisible = () => !registering && !recovering && Game.Settings.Game.MenuTheme == MenuThemeMode.TacticalRounded &&
					!(Platform.IsIOS && IosMenuLayoutPolicy.Create(true, IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution)).IsPhone) &&
					login.IsVisible();
			foreach (var id in new[] { "GUIDE_INTRO", "GUIDE_RULES" })
				if (widget.GetOrNull<LabelWidget>(id) is LabelWidget label)
				{
					var original = label.GetText;
					var cache = new CachedTransform<(string Text, int Width, string Font), string>(value =>
						RankedPanelLayout.WrapGuideText(value.Text, value.Width, text => Game.Renderer.Fonts[value.Font].Measure(text).X));
					label.WordWrap = false;
					label.GetText = () => cache.Update((original(), label.Bounds.Width, label.Font));
				}
			confirmation.IsVisible = widget.Get("CONFIRM_PASSWORD_LABEL").IsVisible = () => (registering || (recovering && recoveryPasswordStep)) && login.IsVisible();
			widget.Get<LabelWidget>("TITLE").GetText = () => FluentProvider.GetMessage(recovering ? "label-ranked-recover-title" : reviewingRecovery ? "label-ranked-recovery-title" : registering ? "label-ranked-registration-title" : login.IsVisible() ? "label-ranked-account-title" : "label-ranked-match-title");
			login.GetText = () => FluentProvider.GetMessage(recovering ? "button-ranked-return-login" : registering ? "button-ranked-return-login" : "button-ranked-login");
			register.GetText = () => FluentProvider.GetMessage(recovering ? (recoveryPasswordStep ? "button-ranked-recover-submit" : "button-ranked-recover-next") : registering ? "button-ranked-register-submit" : "button-ranked-register");
			var recovery = widget.Get<ScrollPanelWidget>("RECOVERY_CODES");
			recovery.IsVisible = () => reviewingRecovery;
			widget.Get("RECOVERY_FRAME").IsVisible = () => reviewingRecovery;
			recovery.Get<LabelWidget>("CODE_TEXT").GetText = () => recoveryText ?? "";
			var continueButton = widget.Get<ButtonWidget>("RECOVERY_CONTINUE");
			continueButton.IsVisible = () => reviewingRecovery;
			continueButton.OnClick = () => { reviewingRecovery = false; recoveryText = null; statusText = null; ApplyAccountLayout(); };
			username.IsVisible = () => login.IsVisible() && (!recovering || !recoveryPasswordStep);
			password.IsVisible = () => login.IsVisible() && (!recovering || recoveryPasswordStep);
			recoveryCode.IsVisible = widget.Get("RECOVERY_CODE_LABEL").IsVisible = () => login.IsVisible() && recovering && !recoveryPasswordStep;
			var recoverButton = widget.Get<ButtonWidget>("RECOVER_BUTTON");
			recoverButton.IsVisible = () => login.IsVisible() && !registering && !recovering;
			recoverButton.IsDisabled = () => busy;
			recoverButton.OnClick = () => SetRecovery(true);
			widget.Get<LabelWidget>("USERNAME_LABEL").IsVisible = username.IsVisible;
			widget.Get<LabelWidget>("PASSWORD_LABEL").IsVisible = password.IsVisible;
			var heading = widget.Get<LabelWidget>("MATCH_HEADING");
			heading.IsVisible = () => !reviewingRecovery && !login.IsVisible() && controller.State is not (RankedClientState.Restoring or RankedClientState.BindingDevice);
			heading.GetText = () => FluentProvider.GetMessage(controller.State switch
			{
				RankedClientState.Queued => "label-ranked-heading-queued",
				RankedClientState.Proposal => "label-ranked-heading-found",
				RankedClientState.Accepted => "label-ranked-heading-accepted",
				RankedClientState.Assigned => "label-ranked-heading-connecting",
				RankedClientState.Cooldown => "label-ranked-heading-cooldown",
				_ => "label-ranked-heading-ready",
			});
			widget.Get("MATCH_BADGE").IsVisible = () => !reviewingRecovery && controller.State is RankedClientState.Ready or RankedClientState.Proposal;
			widget.Get("MATCH_SIGNAL").IsVisible = () => controller.State is RankedClientState.Queued or RankedClientState.Accepted or RankedClientState.Assigned;
			var account = widget.Get<LabelWidget>("ACCOUNT");
			account.IsVisible = () => !reviewingRecovery && !login.IsVisible() && controller.State != RankedClientState.Restoring &&
				!(Platform.IsIOS && IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution).IsCompactPhone && controller.State != RankedClientState.Ready);
			account.GetText = () => FluentProvider.GetMessage("label-ranked-account", "username", controller.Username ?? "");
			login.IsDisabled = () => busy || (!registering && !recovering && (username.Text.Trim().Length < 3 || password.Text.Length < 12));
			register.IsDisabled = () => busy;
			queue.IsVisible = () => !reviewingRecovery && controller.State == RankedClientState.Ready;
			queue.IsDisabled = () => busy;
			cancel.IsVisible = () => controller.State is RankedClientState.Queued or RankedClientState.Cooldown;
			cancel.IsDisabled = () => busy;
			accept.IsVisible = decline.IsVisible = () => controller.State == RankedClientState.Proposal;
			accept.IsDisabled = decline.IsDisabled = () => busy;
			logout.IsVisible = () => !reviewingRecovery && RankedPanelLayout.CanLogout(controller.State) &&
				(!(Platform.IsIOS && IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution).IsCompactPhone) ||
					controller.State == RankedClientState.Ready || !string.IsNullOrEmpty(controller.Username));
			logout.IsDisabled = () => busy || controller.State is RankedClientState.Assigned or RankedClientState.Accepted;

			login.OnClick = () => { if (recovering) SetRecovery(false); else if (registering) SetRegistration(false); else Authenticate(false); };
			register.OnClick = () => { if (recovering) { RecoverAccount(); return; } Log.Write("debug", registering ? "Ranked: confirm registration tapped" : "Ranked: open registration tapped"); if (registering) Authenticate(true); else SetRegistration(true); };
			queue.OnClick = () => Begin(() => controller.JoinQueueAsync(CancellationToken.None));
			cancel.OnClick = () => Begin(() => controller.CancelAsync(CancellationToken.None));
			accept.OnClick = () => Begin(async () =>
			{
				await controller.AcceptAsync(CancellationToken.None).ConfigureAwait(false);
				TryConnectAssignment();
			});
			decline.OnClick = () => Begin(() => controller.DeclineAsync(CancellationToken.None));
			logout.OnClick = () =>
			{
				if (RankedPanelLayout.CanLogout(controller.State))
					Begin(() => controller.LogoutAsync(CancellationToken.None));
			};
			var back = widget.Get<ButtonWidget>("BACK_BUTTON");
			back.IsDisabled = () => !RankedPanelLayout.CanLeaveMatch(controller.State, busy);
			back.OnClick = () =>
			{
				if (!RankedPanelLayout.CanLeaveMatch(controller.State, busy))
					return;
				if (recovering) { SetRecovery(false); return; }
				if (registering) { SetRegistration(false); return; }
				if (controller.State is RankedClientState.Queued or RankedClientState.Proposal or RankedClientState.Cooldown)
					Begin(async () =>
					{
						await controller.CancelAsync(CancellationToken.None).ConfigureAwait(false);
						Game.RunAfterTick(() =>
						{
							if (!disposed && controller.State == RankedClientState.Ready)
							{
								Ui.CloseWindow();
								onExit();
							}
						});
					});
				else
				{
					Ui.CloseWindow();
					onExit();
				}
			};

			username.OnEnterKey = _ => { if (recovering) recoveryCode.TakeKeyboardFocus(); else password.TakeKeyboardFocus(); return true; };
			password.OnEnterKey = _ => { if (registering || recovering) confirmation.TakeKeyboardFocus(); else if (!login.IsDisabled()) login.OnClick(); return true; };
			confirmation.OnEnterKey = _ => { if (!busy) { if (recovering) RecoverAccount(); else Authenticate(true); } return true; };
			confirmation.OnTabKey = _ => (recovering ? password : username).TakeKeyboardFocus();
			username.OnTabKey = _ => { if (recovering) recoveryCode.TakeKeyboardFocus(); else password.TakeKeyboardFocus(); return true; };
			recoveryCode.OnEnterKey = _ => { RecoverAccount(); return true; };
			recoveryCode.OnTabKey = _ => username.TakeKeyboardFocus();
			password.OnTabKey = _ => { if (registering || recovering) confirmation.TakeKeyboardFocus(); else username.TakeKeyboardFocus(); return true; };
		}

		static string ProposalText(RankedQueueStatus proposal)
		{
			if (proposal?.ProposalExpiresUtc is not DateTime expires)
				return FluentProvider.GetMessage(StatusMessage(RankedClientState.Proposal));

			var seconds = Math.Max(0, (int)Math.Ceiling((expires - DateTime.UtcNow).TotalSeconds));
			return string.IsNullOrEmpty(proposal.Opponent)
				? FluentProvider.GetMessage("label-ranked-proposal-countdown", "seconds", seconds)
				: FluentProvider.GetMessage("label-ranked-proposal-opponent-countdown", "opponent", proposal.Opponent, "seconds", seconds);
		}

		static string StatusMessage(RankedClientState state) => state switch
		{
			RankedClientState.SignedOut => "label-ranked-status-signed-out",
			RankedClientState.Restoring => "label-ranked-status-restoring",
			RankedClientState.BindingDevice => "label-ranked-status-binding",
			RankedClientState.Ready => "label-ranked-status-ready",
			RankedClientState.Queued => "label-ranked-status-queued",
			RankedClientState.Proposal => "label-ranked-status-found",
			RankedClientState.Accepted => "label-ranked-status-waiting-opponent",
			RankedClientState.Assigned => "label-ranked-status-connecting",
			RankedClientState.Cooldown => "label-ranked-status-cooldown",
			_ => "label-ranked-status-error",
		};

		void SetRecovery(bool value)
		{
			if (busy) return;
			username.YieldKeyboardFocus();
			password.YieldKeyboardFocus();
			confirmation.YieldKeyboardFocus();
			recoveryCode.YieldKeyboardFocus();
			password.Text = confirmation.Text = recoveryCode.Text = "";
			recovering = value;
			recoveryPasswordStep = false;
			statusText = null;
			ApplyAccountLayout();
		}

		void RecoverAccount()
		{
			if (busy) return;
			var error = RankedRegistrationForm.ValidateRecovery(username.Text, recoveryCode.Text,
				recoveryPasswordStep ? password.Text : "placeholder12",
				recoveryPasswordStep ? confirmation.Text : "placeholder12");
			if (error != null) { statusText = FluentProvider.GetMessage(error); return; }
			if (!recoveryPasswordStep)
			{
				recoveryPasswordStep = true;
				username.YieldKeyboardFocus();
				recoveryCode.YieldKeyboardFocus();
				statusText = null;
				ApplyAccountLayout();
				return;
			}
			var name = username.Text.Trim();
			var code = recoveryCode.Text.Trim();
			var newPassword = password.Text;
			password.YieldKeyboardFocus();
			confirmation.YieldKeyboardFocus();
			Begin(async () =>
			{
				await client.RecoverAsync(name, code, newPassword, CancellationToken.None).ConfigureAwait(false);
				Game.RunAfterTick(() =>
				{
					if (disposed) return;
					recovering = recoveryPasswordStep = false;
					password.Text = confirmation.Text = recoveryCode.Text = "";
					statusText = FluentProvider.GetMessage("label-ranked-recover-success");
					ApplyAccountLayout();
				});
			});
		}

		void SetRegistration(bool value)
		{
			if (busy) return;
			username.YieldKeyboardFocus();
			password.YieldKeyboardFocus();
			confirmation.YieldKeyboardFocus();
			password.Text = confirmation.Text = "";
			registering = value;
			statusText = null;
			ApplyAccountLayout();
		}

		void ApplyAccountLayout()
		{
			RankedPanelLayout.Apply(root);
			if (SovietOnlineLayout.Enabled)
			{
				lastLoginVisible = root.Get("LOGIN_BUTTON").IsVisible();
				lastLogoutVisible = root.Get("LOGOUT_BUTTON").IsVisible();
				lastLayoutState = controller.State;
				return;
			}

			var content = root.Get("RANKED_CONTENT");
			var snapshot = SovietOnlineLayout.Screen(Game.Renderer.Resolution);
			var loginVisible = content.Get("LOGIN_BUTTON").IsVisible();
			if (loginVisible || reviewingRecovery)
			{
				var back = content.Get<ButtonWidget>("BACK_BUTTON");
				var w = content.Bounds.Width;
				var h = content.Bounds.Height;
				var height = Math.Max(32, IosMenuLayoutPolicy.Create(Platform.IsIOS, snapshot).MinimumTarget);
				var margin = Math.Max(6, h / 30);
				var width = Math.Max(100, w / 7);
				back.Bounds = new WidgetBounds(w - margin - width, h - margin - height, width, height);
				back.Background = "cc-ranked-desktop-secondary";
				back.StretchBackground = true;
				back.PreserveBackgroundAspectRatio = false;
				back.GetText = () => FluentProvider.GetMessage("button-back");
			}

			if (Game.Settings.Game.MenuTheme == MenuThemeMode.TacticalRounded)
			{
				content.Get<ButtonWidget>("LOGIN_BUTTON").Background = registering || recovering ? "cc-ranked-desktop-secondary" : "cc-ranked-desktop-primary";
				content.Get<ButtonWidget>("REGISTER_BUTTON").Background = registering || recovering ? "cc-ranked-desktop-primary" : "cc-ranked-desktop-secondary";
			}
			if (IosMenuLayoutPolicy.Create(Platform.IsIOS, snapshot).IsPhone)
				content.Get("REGISTRATION_FRAME").Bounds = new WidgetBounds(content.Bounds.Width * 2 / 100,
					content.Bounds.Height * 16 / 100, content.Bounds.Width * 96 / 100, content.Bounds.Height * 78 / 100);
			if (registering || recovering)
			{
				content.Get("ACCOUNT_FORM_FRAME").IsVisible = () => false;
				var phone = IosMenuLayoutPolicy.Create(Platform.IsIOS, snapshot).IsPhone;
				var w = content.Bounds.Width;
				var h = content.Bounds.Height;
				content.Get("REGISTRATION_FRAME").Bounds = new WidgetBounds(w * 2 / 100, h * (phone ? 16 : 26) / 100, w * 96 / 100, h * (phone ? 78 : 72) / 100);
				if (!phone)
					RankedRegistrationForm.ApplyWideLayout(content, IosMenuLayoutPolicy.Create(Platform.IsIOS, snapshot).MinimumTarget);
				else
					RankedRegistrationForm.ApplyLayout(content, Platform.IsIOS, snapshot);
			}
			content.Get<ButtonWidget>("RECOVER_BUTTON").Background = content.Get<ButtonWidget>("REGISTER_BUTTON").Background;
			lastLoginVisible = loginVisible;
			if (lastLoginVisible && !registering && !recovering)
			{
				RankedRegistrationForm.ApplyRecoveryEntryLayout(content, IosMenuLayoutPolicy.Create(Platform.IsIOS, snapshot).IsPhone);
				foreach (var id in new[] { "LOGIN_BUTTON", "REGISTER_BUTTON", "RECOVER_BUTTON" })
					content.Get<ButtonWidget>(id).PreserveBackgroundAspectRatio = false;
			}
			if (!lastLoginVisible && !reviewingRecovery && Game.Settings.Game.MenuTheme == MenuThemeMode.TacticalRounded &&
				!IosMenuLayoutPolicy.Create(Platform.IsIOS, snapshot).IsPhone)
			{
				var w = content.Bounds.Width;
				var h = content.Bounds.Height;
				status.Bounds = new WidgetBounds(w * 54 / 100, h * 51 / 100, w * 39 / 100, h * 12 / 100);
			}

			if (recovering)
			{
				var first = content.Get("USERNAME").Bounds;
				var second = content.Get("PASSWORD").Bounds;
				content.Get("RECOVERY_CODE").Bounds = second;
				content.Get("RECOVERY_CODE_LABEL").Bounds = content.Get("PASSWORD_LABEL").Bounds;
				if (recoveryPasswordStep)
				{
					content.Get("CONFIRM_PASSWORD").Bounds = second;
					content.Get("CONFIRM_PASSWORD_LABEL").Bounds = content.Get("PASSWORD_LABEL").Bounds;
					content.Get("PASSWORD").Bounds = first;
					content.Get("PASSWORD_LABEL").Bounds = content.Get("USERNAME_LABEL").Bounds;
				}
			}
			if (reviewingRecovery)
			{
				RankedRegistrationForm.ApplyRecoveryLayout(content, IosMenuLayoutPolicy.Create(Platform.IsIOS, snapshot).MinimumTarget);
				var codes = content.Get<ScrollPanelWidget>("RECOVERY_CODES");
				var label = codes.Get<LabelWidget>("CODE_TEXT");
				label.Bounds = new WidgetBounds(12, 12, codes.Bounds.Width - 48,
					Game.Renderer.Fonts[label.Font].Measure(recoveryText ?? "").Y + 24);
				codes.ContentHeight = label.Bounds.Bottom + 12;
				codes.ScrollToTop();
			}

			foreach (var id in new[] { "REGISTRATION_FRAME", "RECOVERY_FRAME", "ACCOUNT_FORM_FRAME" })
			{
				var frame = content.Get(id);
				frame.Get("COMMAND_INTERIOR").Bounds = new WidgetBounds(8, 8,
					Math.Max(0, frame.Bounds.Width - 16), Math.Max(0, frame.Bounds.Height - 16));
			}
			RankedRegistrationForm.ApplyFieldTheme(content,
				IosMenuLayoutPolicy.Create(Platform.IsIOS, snapshot).IsPhone,
				Game.Settings.Game.MenuTheme == MenuThemeMode.TacticalRounded);
		}

		void Authenticate(bool create)
		{
			if (busy || (create && !registering)) return;
			if (create && RankedRegistrationForm.Validate(username.Text, password.Text, confirmation.Text) is string error)
			{ Log.Write("debug", $"Ranked: registration validation rejected: {error}"); statusText = FluentProvider.GetMessage(error); return; }
			username.YieldKeyboardFocus();
			password.YieldKeyboardFocus();
			confirmation.YieldKeyboardFocus();
			var enteredUsername = username.Text.Trim();
			var enteredPassword = password.Text;
			Begin(async () =>
			{
				if (create)
				{
					Log.Write("debug", "Ranked: registration operation started");
					var registered = await controller.RegisterAsync(
						enteredUsername, enteredPassword, CancellationToken.None).ConfigureAwait(false);
					Log.Write("debug", "Ranked: registration and device binding completed");
					Game.RunAfterTick(() =>
					{
						if (disposed) return;
						registering = false;
						reviewingRecovery = true;
						password.Text = confirmation.Text = "";
						recoveryText = string.Join("\n", registered.RecoveryCodes);
						statusText = null;
						ApplyAccountLayout();
					});
				}
				else
					await controller.LoginAsync(enteredUsername, enteredPassword, CancellationToken.None).ConfigureAwait(false);
			});
		}

		void Begin(Func<Task> operation)
		{
			if (busy || disposed)
				return;
			busy = true;
			statusText = null;
			_ = Task.Run(async () =>
			{
				try
				{
					await operation().ConfigureAwait(false);
				}
				catch (RankedLobbyException ex)
				{
					Log.Write("debug", $"Ranked: request failed: {ex.Error}, HTTP {(int?)ex.StatusCode}");
					statusText = FluentProvider.GetMessage(ex.Error == RankedLobbyError.RateLimited ? "label-ranked-error-rate-limit" :
						registering && !string.IsNullOrEmpty(controller.Username) ? "label-ranked-error-device-after-register" :
						registering && ex.StatusCode == System.Net.HttpStatusCode.Conflict ? "label-ranked-error-username-taken" :
						registering && (int?)ex.StatusCode == 422 ? "label-ranked-error-account-input" :
						recovering && ex.Error == RankedLobbyError.Unauthorized ? "label-ranked-error-recovery-rejected" :
						ex.Error == RankedLobbyError.Unauthorized ? "label-ranked-error-credentials" : "label-ranked-error-service");
				}
				catch (Exception ex)
				{
					Log.Write("debug", $"Ranked: operation failed: {ex.GetType().FullName}\n{ex.StackTrace}");
					statusText = FluentProvider.GetMessage("label-ranked-status-error");
				}
				finally
				{
					busy = false;
				}
			});
		}

		void TryInitialize()
		{
			if (initializationStarted || busy || disposed)
				return;
			var profile = Game.LocalPlayerProfile;
			if (profile.State == LocalPlayerProfile.LinkState.Uninitialized)
			{
				profile.GenerateKeypair();
				statusText = FluentProvider.GetMessage("label-ranked-status-keygen");
				return;
			}
			if (profile.State == LocalPlayerProfile.LinkState.GeneratingKeys)
				return;

			initializationStarted = true;
			Begin(() => controller.RestoreAsync(CancellationToken.None));
		}

		void TryConnectAssignment()
		{
			if (controller.State != RankedClientState.Assigned || disposed)
				return;
			RankedMatchAssignment assignment;
			try
			{
				assignment = controller.TakeAssignment();
			}
			catch (InvalidOperationException)
			{
				return;
			}

			Game.RunAfterTick(() =>
			{
				if (disposed)
					return;
				Ui.CloseWindow();
				onAssigned(assignment);
			});
		}

		public override void Tick()
		{
			if (RankedPanelLayout.ScreenChanged(ref lastScreen) || lastLoginVisible != root.Get("LOGIN_BUTTON").IsVisible() ||
				(SovietOnlineLayout.Enabled && (lastLayoutState != controller.State ||
					lastLogoutVisible != root.Get("LOGOUT_BUTTON").IsVisible())))
			{
				ApplyAccountLayout();
			}

			TryInitialize();
			if (!busy && Game.RunTime >= nextPoll && controller.State is
				(RankedClientState.Queued or RankedClientState.Proposal or RankedClientState.Accepted))
			{
				nextPoll = Game.RunTime + 1000;
				Begin(async () =>
				{
					await controller.PollAsync(CancellationToken.None).ConfigureAwait(false);
					TryConnectAssignment();
				});
			}
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing && !disposed)
			{
				disposed = true;
				password.Text = confirmation.Text = recoveryCode.Text = "";
				client.Dispose();
			}
			base.Dispose(disposing);
		}
	}

	public sealed class RankedLeaderboardLogic : ChromeLogic
	{
		readonly Widget root;
		readonly RankedLobbyClient client;
		readonly ScrollPanelWidget list;
		readonly ScrollItemWidget template;
		readonly LabelWidget status;
		IosScreenSnapshot lastScreen;
		bool disposed;
		bool canRetry;
		string statusText;

		[ObjectCreator.UseCtor]
		public RankedLeaderboardLogic(Widget widget, Action onExit)
		{
			root = widget;
			list = widget.Get<ScrollPanelWidget>("LEADERBOARD_LIST");
			template = list.Get<ScrollItemWidget>("PLAYER_TEMPLATE");
			list.RemoveChildren();
			widget.Get("ARCHIVE_EMBLEM").IsVisible = () => list.Children.Count == 0;
			status = widget.Get<LabelWidget>("STATUS");
			status.GetText = () => statusText ?? "";
			var retry = widget.Get<ButtonWidget>("RETRY_BUTTON");
			retry.IsVisible = () => canRetry;
			retry.OnClick = Load;
			widget.Get<ButtonWidget>("BACK_BUTTON").OnClick = () => { Ui.CloseWindow(); onExit(); };

			var http = HttpClientFactory.Create();
			http.Timeout = TimeSpan.FromSeconds(10);
			client = new RankedLobbyClient(http,
				RankedLobbyClient.ParseBaseUri(Game.Settings.Game.RankedLobbyUrl));
			Load();
		}

		void Load()
		{
			canRetry = false;
			statusText = FluentProvider.GetMessage("label-ranked-leaderboard-loading");
			_ = LoadAsync();
		}

		async Task LoadAsync()
		{
			try
			{
				var seasons = await client.GetSeasonsAsync(CancellationToken.None).ConfigureAwait(false);
				var season = seasons.Seasons.FirstOrDefault(item => item.Status == "active") ?? seasons.Seasons.FirstOrDefault();
				if (season == null)
				{
					SetLoadStatus("label-ranked-leaderboard-no-season", false);
					return;
				}
				var leaderboard = await client.GetLeaderboardAsync(season.Id, 100, CancellationToken.None).ConfigureAwait(false);
				Game.RunAfterTick(() => Populate(leaderboard));
			}
			catch (Exception)
			{
				SetLoadStatus("label-ranked-error-service", true);
			}
		}

		void SetLoadStatus(string message, bool retry)
		{
			Game.RunAfterTick(() =>
			{
				if (disposed)
					return;
				statusText = FluentProvider.GetMessage(message);
				canRetry = retry;
			});
		}

		void Populate(RankedLeaderboard leaderboard)
		{
			if (disposed)
				return;
			list.RemoveChildren();
			foreach (var player in leaderboard.Players)
			{
				var row = ScrollItemWidget.Setup(template, () => false, () => { });
				row.Get<LabelWidget>("RANK").GetText = () => player.Rank.ToString();
				row.Get<LabelWidget>("PLAYER").GetText = () => player.Username;
				row.Get<LabelWidget>("RATING").GetText = () => player.Rating.ToString();
				row.Get<LabelWidget>("RECORD").GetText = () => $"{player.Wins}-{player.Losses}";
				list.AddChild(row);
			}
			statusText = leaderboard.Players.Length == 0
				? FluentProvider.GetMessage("label-ranked-leaderboard-empty")
				: leaderboard.Season.Name;
			RankedPanelLayout.Apply(root);
		}

		public override void Tick()
		{
			if (RankedPanelLayout.ScreenChanged(ref lastScreen))
			{
				RankedPanelLayout.Apply(root);
			}
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing && !disposed)
			{
				disposed = true;
				client.Dispose();
			}
			base.Dispose(disposing);
		}
	}

	public sealed class RankedResultLogic : ChromeLogic
	{
		readonly Widget root;
		readonly RankedLobbyClient client;
		readonly RankedSessionManager sessions;
		readonly string matchId;
		readonly LabelWidget result;
		readonly LabelWidget rating;
		readonly LabelWidget status;
		IosScreenSnapshot lastScreen;
		long nextPoll;
		bool busy;
		bool restored;
		bool complete;
		bool disposed;
		string resultText;
		string ratingText;
		string statusText;

		[ObjectCreator.UseCtor]
		public RankedResultLogic(Widget widget, string matchId, string opponent, Action onExit)
		{
			root = widget;
			this.matchId = Guid.TryParse(matchId, out _) ? matchId :
				throw new ArgumentException("Ranked result match id is invalid.", nameof(matchId));
			widget.Get<LabelWidget>("OPPONENT").GetText = () =>
				FluentProvider.GetMessage("label-ranked-result-opponent", "opponent", opponent ?? "");
			result = widget.Get<LabelWidget>("RESULT");
			rating = widget.Get<LabelWidget>("RATING");
			status = widget.Get<LabelWidget>("STATUS");
			result.GetText = () => resultText ?? FluentProvider.GetMessage("label-ranked-result-pending");
			rating.GetText = () => ratingText ?? "";
			status.GetText = () => statusText ?? FluentProvider.GetMessage("label-ranked-result-settling");
			widget.Get<ButtonWidget>("BACK_BUTTON").OnClick = () => { Ui.CloseWindow(); onExit(); };

			var http = HttpClientFactory.Create();
			http.Timeout = TimeSpan.FromSeconds(10);
			client = new RankedLobbyClient(http,
				RankedLobbyClient.ParseBaseUri(Game.Settings.Game.RankedLobbyUrl));
			sessions = new RankedSessionManager(client, RankedCredentialStoreFactory.Create());
		}

		async Task RefreshAsync()
		{
			if (busy || complete || disposed)
				return;
			busy = true;
			try
			{
				if (!restored)
				{
					restored = await sessions.RestoreAsync(CancellationToken.None).ConfigureAwait(false);
					if (!restored)
					{
						statusText = FluentProvider.GetMessage("label-ranked-result-sign-in");
						complete = true;
						return;
					}
				}

				var match = await client.GetPublicMatchAsync(matchId, CancellationToken.None).ConfigureAwait(false);
				if (match.State == "VOID")
				{
					resultText = FluentProvider.GetMessage("label-ranked-result-void");
					statusText = FluentProvider.GetMessage("label-ranked-result-void-detail");
					complete = true;
					return;
				}
				if (match.State != "SETTLED")
					return;

				var access = await sessions.GetAccessTokenAsync(CancellationToken.None).ConfigureAwait(false);
				var events = await client.GetRatingEventsAsync(access, 50, CancellationToken.None).ConfigureAwait(false);
				var ratingEvent = events.Events.FirstOrDefault(item =>
					StringComparer.Ordinal.Equals(item.MatchId, matchId));
				if (ratingEvent == null)
					return;

				resultText = FluentProvider.GetMessage(ratingEvent.Outcome == "win"
					? "label-ranked-result-win" : "label-ranked-result-loss");
				var delta = ratingEvent.RatingDelta.ToString("+0;-0;0", CultureInfo.InvariantCulture);
				ratingText = FluentProvider.GetMessage(
					"label-ranked-result-rating", "before", ratingEvent.RatingBefore,
					"after", ratingEvent.RatingAfter, "delta", delta);
				statusText = FluentProvider.GetMessage("label-ranked-result-complete");
				complete = true;
			}
			catch (RankedLobbyException ex) when (ex.Error == RankedLobbyError.Conflict)
			{
				statusText = FluentProvider.GetMessage("label-ranked-result-settling");
			}
			catch (RankedLobbyException ex) when (ex.Error is RankedLobbyError.ServiceUnavailable or RankedLobbyError.RateLimited)
			{
				statusText = FluentProvider.GetMessage("label-ranked-result-retrying");
			}
			catch (Exception)
			{
				statusText = FluentProvider.GetMessage("label-ranked-error-service");
				complete = true;
			}
			finally
			{
				busy = false;
			}
		}

		public override void Tick()
		{
			if (RankedPanelLayout.ScreenChanged(ref lastScreen))
			{
				RankedPanelLayout.Apply(root, 760, 560);
			}

			if (!busy && !complete && Game.RunTime >= nextPoll)
			{
				nextPoll = Game.RunTime + 2000;
				_ = Task.Run(RefreshAsync);
			}
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing && !disposed)
			{
				disposed = true;
				client.Dispose();
			}
			base.Dispose(disposing);
		}
	}
}
