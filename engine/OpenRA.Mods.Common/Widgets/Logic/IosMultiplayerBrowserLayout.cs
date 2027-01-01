#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is
 * made available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version.
 */
#endregion

using System;
using System.Linq;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public sealed class IosMultiplayerBrowserLayout
	{
		public WidgetBounds Window { get; }
		public WidgetBounds Header { get; }
		public WidgetBounds LocalMode { get; }
		public WidgetBounds OnlineMode { get; }
		public WidgetBounds Table { get; }
		public WidgetBounds TableContent { get; }
		public WidgetBounds TableHeader { get; }
		public WidgetBounds ServerList { get; }
		public WidgetBounds Details { get; }
		public WidgetBounds DetailsContent { get; }
		public WidgetBounds Footer { get; }
		public WidgetBounds Filters { get; }
		public WidgetBounds Reload { get; }
		public WidgetBounds PlayerCount { get; }
		public WidgetBounds RoomCodeInput { get; }
		public WidgetBounds RoomCodeButton { get; }
		public WidgetBounds DirectConnect { get; }
		public WidgetBounds CreateButton { get; }
		public WidgetBounds Back { get; }
		public WidgetBounds[] ServerColumns { get; }
		public WidgetBounds ServerTitle { get; }
		public WidgetBounds PasswordIcon { get; }
		public WidgetBounds AuthenticationIcon { get; }

		internal (WidgetBounds Title, WidgetBounds Local, WidgetBounds Online) SovietHeader(IosMenuLayoutPolicy policy)
		{
			var w = Math.Min(Header.Width / 4, Math.Max(3 * policy.MinimumTarget, Header.Width / 6));
			var online = new WidgetBounds(Header.Right - w, Header.Y, w, Header.Height);
			var local = new WidgetBounds(online.X - w - policy.Gap, Header.Y, w, Header.Height);
			return (new WidgetBounds(Header.X, Header.Y, local.X - policy.Gap, Header.Height), local, online);
		}

		IosMultiplayerBrowserLayout(int width, int height, IosMenuLayoutPolicy policy, bool fullScreen = false)
		{
			width = Math.Max(1, width);
			height = Math.Max(1, height);
			Window = new WidgetBounds(0, 0, width, height);
			var headerHeight = Math.Min(height, policy.HeaderHeight);
			var modeWidth = Math.Max(0, (width - policy.Gap) / 2);
			LocalMode = new WidgetBounds(0, 0, modeWidth, headerHeight);
			OnlineMode = new WidgetBounds(LocalMode.Right + policy.Gap, 0,
				Math.Max(0, width - LocalMode.Right - policy.Gap), headerHeight);
			Header = new WidgetBounds(0, 0, width, headerHeight);
			var footerY = Math.Max(Header.Bottom + policy.Gap, height - policy.FooterHeight);
			Footer = new WidgetBounds(0, footerY, width, Math.Max(0, height - footerY));

			var bodyY = Math.Min(Footer.Y, Header.Bottom + policy.Gap);
			var bodyHeight = Math.Max(0, Footer.Y - policy.Gap - bodyY);
			var detailsWidth = fullScreen ? width * 3 / 10 :
				Math.Min(width / 3, Math.Max(2 * policy.MinimumTarget, width / 4));
			var tableWidth = Math.Max(0, width - detailsWidth - policy.Gap);
			Table = new WidgetBounds(0, bodyY, tableWidth, bodyHeight);
			Details = new WidgetBounds(Table.Right + policy.Gap, bodyY, detailsWidth, bodyHeight);
			var frameInset = Math.Min(policy.Gap, Math.Max(0, (Math.Min(Table.Width, Table.Height) - 1) / 4));
			TableContent = Inset(Table, frameInset);
			DetailsContent = Inset(Details, frameInset);
			var tableHeaderHeight = Math.Min(policy.MinimumReadableTextHeight, TableContent.Height);
			TableHeader = new WidgetBounds(TableContent.X, TableContent.Y, TableContent.Width, tableHeaderHeight);
			var listY = Math.Min(TableContent.Bottom, TableHeader.Bottom + policy.Gap);
			ServerList = new WidgetBounds(TableContent.X, listY, TableContent.Width,
				Math.Max(0, TableContent.Bottom - listY));
			ServerColumns = ServerColumnBounds(ServerList.Width, policy.MinimumTarget);
			var titleParts = ServerTitleAndIconBounds(ServerColumns[0], policy);
			ServerTitle = titleParts[0];
			AuthenticationIcon = titleParts[1];
			PasswordIcon = titleParts[2];

			var footerCells = WeightedCells(Footer.Width, Footer.Height, policy.Gap, 2, 1, 2, 2, 2, 2);
			Filters = footerCells[0];
			Reload = footerCells[1];
			PlayerCount = footerCells[2];
			RoomCodeInput = Filters;
			var roomCodeButtonX = Math.Min(PlayerCount.Right, Reload.Right + policy.Gap);
			RoomCodeButton = new WidgetBounds(
				roomCodeButtonX, Reload.Y, PlayerCount.Right - roomCodeButtonX, Reload.Height);
			DirectConnect = footerCells[3];
			CreateButton = footerCells[4];
			Back = footerCells[5];
		}

		public static IosMultiplayerBrowserLayout Create(IosMenuLayoutPolicy policy)
		{
			return new IosMultiplayerBrowserLayout(
				policy.ContentBounds.Width, policy.ContentBounds.Height, policy);
		}

		public static IosMultiplayerBrowserLayout Create(
			int width, int height, IosMenuLayoutPolicy policy, bool fullScreen = false)
		{
			return new IosMultiplayerBrowserLayout(width, height, policy, fullScreen);
		}

		public static void ApplyVisibleFooter(Widget panel, WidgetBounds footer, IosMenuLayoutPolicy policy)
		{
			var definitions = new[]
			{
				("FILTERS_DROPDOWNBUTTON", 2), ("ROOM_CODE_INPUT", 3), ("ROOM_CODE_BUTTON", 3),
				("RELOAD_BUTTON", 1), ("PLAYER_COUNT", 2), ("DIRECTCONNECT_BUTTON", 2),
				("CREATE_BUTTON", 2), ("BACK_BUTTON", 2)
			};
			var visible = definitions.Select(d => (Widget: panel.GetOrNull(d.Item1), Weight: d.Item2))
				.Where(d => d.Widget != null && d.Widget.IsVisible()).ToArray();
			var cells = WeightedCells(footer.Width, footer.Height, policy.Gap, visible.Select(d => d.Weight).ToArray());
			for (var i = 0; i < visible.Length; i++)
				visible[i].Widget.Bounds = new WidgetBounds(footer.X + cells[i].X, footer.Y,
					cells[i].Width, cells[i].Height);
		}

		static WidgetBounds Inset(WidgetBounds bounds, int amount)
		{
			return new WidgetBounds(bounds.X + amount, bounds.Y + amount,
				Math.Max(1, bounds.Width - 2 * amount), Math.Max(1, bounds.Height - 2 * amount));
		}

		static WidgetBounds[] WeightedCells(int width, int height, int gap, params int[] weights)
		{
			var cells = new WidgetBounds[weights.Length];
			var available = Math.Max(0, width - Math.Max(0, weights.Length - 1) * gap);
			var totalWeight = Math.Max(1, weights.Sum());
			var x = 0;
			var cumulative = 0;
			for (var i = 0; i < weights.Length; i++)
			{
				cumulative += weights[i];
				var right = i == weights.Length - 1 ? width :
					(int)((long)available * cumulative / totalWeight) + i * gap;
				cells[i] = new WidgetBounds(x, 0, Math.Max(0, right - x), height);
				x = right + gap;
			}

			return cells;
		}

		public static WidgetBounds[] ServerTitleAndIconBounds(
			WidgetBounds titleColumn, IosMenuLayoutPolicy policy)
		{
			var maximumIconSize = Math.Max(1,
				(titleColumn.Width - 2 * policy.Gap - 1) / 2);
			var iconSize = Math.Min(18,
				Math.Min(titleColumn.Height, maximumIconSize));
			var iconY = titleColumn.Y + Math.Max(0, (titleColumn.Height - iconSize) / 2);
			var password = new WidgetBounds(
				Math.Max(titleColumn.X, titleColumn.Right - iconSize), iconY, iconSize, iconSize);
			var authentication = new WidgetBounds(
				Math.Max(titleColumn.X, password.X - policy.Gap - iconSize), iconY, iconSize, iconSize);
			var titleWidth = Math.Max(1, authentication.X - policy.Gap - titleColumn.X);
			var title = new WidgetBounds(
				titleColumn.X, titleColumn.Y, titleWidth, titleColumn.Height);
			return new[] { title, authentication, password };
		}

		public static WidgetBounds ServerListWithNotice(
			WidgetBounds serverList, int noticeHeight, bool visible)
		{
			if (!visible)
				return serverList;

			var reserved = Math.Min(serverList.Height, Math.Max(0, noticeHeight));
			return new WidgetBounds(
				serverList.X, serverList.Y + reserved, serverList.Width, serverList.Height - reserved);
		}

		public static void ApplyServerRow(
			Widget row, WidgetBounds[] columns, int height, IosMenuLayoutPolicy policy, bool tactical = false)
		{
			if (row == null || columns == null || columns.Length < 4)
				return;

			var group = row.Children.FirstOrDefault(candidate => candidate.Id == "LABEL");
			if (group != null)
			{
				group.Bounds = new WidgetBounds(
					columns[0].X, 0, columns[^1].Right - columns[0].X, height);
				if (group is LabelWidget groupLabel)
				{
					groupLabel.Font = IosMenuLayoutPolicy.TouchFont(groupLabel.Font, false, true);
					groupLabel.WordWrap = false;
					groupLabel.VAlign = TextVAlign.Middle;
					IosResponsiveText.Configure(groupLabel, false);
				}
			}

			foreach (var (id, index) in new[]
			{
				("NAME", 0), ("TITLE", 0), ("PLAYERS", 1), ("LOCATION", 2), ("STATUS", tactical ? 4 : 3), ("LATENCY", tactical ? 3 : 4)
			})
			{
				var child = row.Children.FirstOrDefault(candidate => candidate.Id == id);
				if (child == null || index >= columns.Length)
					continue;

				// Keep adjacent map, latency and status text visually separate.
				var columnPadding = Math.Min(SovietOnlineLayout.Enabled ? 4 : policy.Gap, columns[index].Width / 4);
				child.Bounds = new WidgetBounds(columns[index].X + columnPadding, 0,
					Math.Max(1, columns[index].Width - 2 * columnPadding), height);
				if (child is LabelWidget label)
				{
					label.Font = IosMenuLayoutPolicy.TouchFont(label.Font, false, false);
					label.WordWrap = false;
					label.VAlign = TextVAlign.Middle;
					IosResponsiveText.Configure(label, false);
				}
			}

			var titleParts = ServerTitleAndIconBounds(
				new WidgetBounds(columns[0].X, 0, columns[0].Width, height), policy);
			// Hidden lock/authentication icons must not consume the server name.
			var titleBounds = titleParts[0];
			var visibleIcons = new[] { "REQUIRES_AUTHENTICATION", "PASSWORD_PROTECTED" }
				.Select(id => row.Children.FirstOrDefault(child => child.Id == id))
				.Count(icon => icon != null && icon.IsVisible());
			if (visibleIcons == 0)
				titleBounds.Width = columns[0].Width;
			if (SovietOnlineLayout.Enabled)
			{
				if (visibleIcons == 1)
				{
					// A single lock or account icon occupies the trailing slot.
					titleParts[1] = titleParts[2];
					titleBounds.Width = Math.Max(1, titleParts[2].Left - policy.Gap - titleBounds.X);
				}

				var inset = Math.Min(10, titleBounds.Width / 4);
				titleBounds.X += inset;
				titleBounds.Width -= inset;
			}

			SetDirectBounds(row, "TITLE", titleBounds);
			SetDirectBounds(row, "REQUIRES_AUTHENTICATION", titleParts[1]);
			SetDirectBounds(row, "PASSWORD_PROTECTED", titleParts[2]);

		}

		public static WidgetBounds[] ServerColumnBounds(int width, int minimumTarget, bool soviet = false)
		{
			// Wide tables can spend more space on room names. On compact screens
			// reserve room for compatibility, status and the latency unit.
			var weights = !soviet ? new[] { 46, 13, 15, 14, 12 } :
				width < 660 ? new[] { 27, 14, 24, 20, 15 } :
				width < 820 ? new[] { 37, 12, 21, 17, 13 } :
				new[] { 40, 12, 20, 15, 13 };
			var minimum = Math.Min(minimumTarget, width / weights.Length);
			var available = Math.Max(0, width);
			var columns = new WidgetBounds[weights.Length];
			var x = 0;
			var cumulativeWeight = 0;
			for (var i = 0; i < weights.Length; i++)
			{
				cumulativeWeight += weights[i];
				var right = i == weights.Length - 1 ? width :
					Math.Clamp(available * cumulativeWeight / 100,
						x + minimum, width - minimum * (weights.Length - i - 1));
				columns[i] = new WidgetBounds(x, 0, Math.Max(0, right - x), minimumTarget);
				x = right;
			}

			return columns;
		}

		static void SetDirectBounds(Widget row, string id, WidgetBounds bounds)
		{
			var child = row.Children.FirstOrDefault(candidate => candidate.Id == id);
			if (child != null)
				child.Bounds = bounds;
		}
	}
}
