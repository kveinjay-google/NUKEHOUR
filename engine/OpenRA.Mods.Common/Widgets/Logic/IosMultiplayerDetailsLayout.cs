#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is
 * made available under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version.
 */
#endregion

using System;
using System.Linq;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public sealed class IosMultiplayerDetailsLayout
	{
		public WidgetBounds Window { get; }
		public WidgetBounds MapBackground { get; }
		public WidgetBounds MapPreview { get; }
		public WidgetBounds TextColumn { get; }
		public WidgetBounds[] DetailRows { get; }
		public WidgetBounds ClientList { get; }
		public WidgetBounds Join { get; }

		IosMultiplayerDetailsLayout(
			int width, int height, IosMenuLayoutPolicy policy, bool hasClients, bool hasJoin)
		{
			width = Math.Max(1, width);
			height = Math.Max(1, height);
			Window = new WidgetBounds(0, 0, width, height);
			var rowHeight = Math.Min(policy.MinimumReadableTextHeight, height);
			var joinHeight = hasJoin ? Math.Min(policy.MinimumTarget, height) : 0;
			Join = new WidgetBounds(0, Math.Max(0, height - joinHeight), width, joinHeight);
			DetailRows = new WidgetBounds[5];

			if (policy.IsPhone)
			{
				var minimumTextWidth = 2 * policy.MinimumTarget;
				var availableMapWidth = Math.Max(1, width - policy.Gap - minimumTextWidth);
				var mapSize = Math.Min(Join.Y, Math.Max(policy.MinimumTarget, availableMapWidth));
				mapSize = Math.Min(mapSize, Math.Max(1, width - policy.Gap - 1));
				MapBackground = new WidgetBounds(0, 0, mapSize, mapSize);
				MapPreview = Inset(MapBackground);
				var textX = Math.Min(width, MapBackground.Right + policy.Gap);
				var textWidth = Math.Max(1, width - textX);
				TextColumn = new WidgetBounds(textX, 0, textWidth,
					Math.Min(height, 5 * rowHeight));
				for (var i = 0; i < DetailRows.Length; i++)
					DetailRows[i] = hasClients && i == DetailRows.Length - 1
						? new WidgetBounds(textX, i * rowHeight, textWidth, 0)
						: new WidgetBounds(textX, i * rowHeight, textWidth, rowHeight);
			}
			else
			{
				var reservedBelowMap = policy.Gap + 5 * rowHeight + policy.Gap + rowHeight;
				var mapSize = Math.Min(width,
					Math.Max(policy.MinimumTarget, Join.Y - reservedBelowMap));
				mapSize = Math.Min(mapSize, Math.Max(1, Join.Y - policy.Gap - rowHeight));
				MapBackground = new WidgetBounds((width - mapSize) / 2, 0, mapSize, mapSize);
				MapPreview = Inset(MapBackground);
				var textY = Math.Min(Join.Y, MapBackground.Bottom + policy.Gap);
				TextColumn = new WidgetBounds(0, textY, width,
					Math.Min(5 * rowHeight, Math.Max(1, Join.Y - textY)));
				for (var i = 0; i < DetailRows.Length; i++)
					DetailRows[i] = hasClients && i == DetailRows.Length - 1
						? new WidgetBounds(0, textY + i * rowHeight, width, 0)
						: new WidgetBounds(0, textY + i * rowHeight, width, rowHeight);
			}

			var visibleRowCount = hasClients ? 4 : 5;
			var rowsBottom = DetailRows[visibleRowCount - 1].Bottom;
			var listY = Math.Min(Join.Y,
				Math.Max(MapBackground.Bottom, rowsBottom) + policy.Gap);
			ClientList = new WidgetBounds(0, listY, width, Math.Max(1, Join.Y - listY));
		}

		public static IosMultiplayerDetailsLayout Create(
			int width, int height, IosMenuLayoutPolicy policy, bool hasClients)
		{
			return new IosMultiplayerDetailsLayout(width, height, policy, hasClients, true);
		}

		public static IosMultiplayerDetailsLayout Create(
			int width, int height, IosMenuLayoutPolicy policy, bool hasClients, bool hasJoin)
		{
			return new IosMultiplayerDetailsLayout(width, height, policy, hasClients, hasJoin);
		}

		public static void Apply(Widget selected, IosMenuLayoutPolicy policy, bool hasClients)
		{
			if (selected == null || !policy.Enabled ||
				selected.Bounds.Width <= 0 || selected.Bounds.Height <= 0)
				return;

			if (Direct(selected, "SELECTED_ONLINE_MODE")?.IsVisible() == true)
			{
				ApplyOnlineDetails(selected, policy);
				return;
			}

			var join = Direct(selected, "JOIN_BUTTON");
			var clientContainer = Direct(selected, "CLIENT_LIST_CONTAINER");
			var clientListWidget = clientContainer?.Children.FirstOrDefault();
			var effectiveHasClients = hasClients && clientContainer != null && clientListWidget != null;
			var layout = Create(
				selected.Bounds.Width, selected.Bounds.Height, policy, effectiveHasClients, join != null);
			var background = Direct(selected, "MAP_BG");
			if (background != null)
			{
				background.Bounds = layout.MapBackground;
				var preview = Direct(background, "SELECTED_MAP_PREVIEW");
				if (preview != null)
					preview.Bounds = new WidgetBounds(
						layout.MapPreview.X - layout.MapBackground.X,
						layout.MapPreview.Y - layout.MapBackground.Y,
						layout.MapPreview.Width, layout.MapPreview.Height);
			}

			var ids = new[]
			{
				"SELECTED_MAP", "SELECTED_IP", "SELECTED_STATUS", "SELECTED_MOD_VERSION", "SELECTED_PLAYERS"
			};
			for (var i = 0; i < ids.Length; i++)
			{
				var label = Direct(selected, ids[i]);
				if (label == null)
					continue;

				label.Bounds = layout.DetailRows[i];
				if (label is LabelWidget text)
				{
					text.WordWrap = false;
					text.VAlign = TextVAlign.Middle;
					IosResponsiveText.Configure(text, false);
				}
			}

			// Online rooms hide IP/version details. Reclaim those rows on phones so
			// compatibility explanations remain readable without shrinking the font.
			var statusLabel = Direct(selected, "SELECTED_STATUS") as LabelWidget;
			var ipLabel = Direct(selected, "SELECTED_IP");
			var versionLabel = Direct(selected, "SELECTED_MOD_VERSION");
			if (policy.IsPhone && statusLabel != null &&
				ipLabel?.IsVisible?.Invoke() == false && versionLabel?.IsVisible?.Invoke() == false)
			{
				var first = layout.DetailRows[1];
				statusLabel.Bounds = new WidgetBounds(first.X, first.Y, first.Width,
					layout.DetailRows[3].Bottom - first.Y);
				IosResponsiveText.Configure(statusLabel, true);
			}

			var mapPreview = Direct(background, "SELECTED_MAP_PREVIEW") as MapPreviewWidget;
			if (mapPreview != null)
			{
				background.IsVisible = () => mapPreview.Preview == null || mapPreview.Preview() != null;
				if (mapPreview.Preview != null && mapPreview.Preview() == null)
				{
					var title = Direct(selected, "SELECTED_MAP");
					if (title != null)
					{
						var titleHeight = Math.Min(policy.MinimumTarget, layout.Window.Height);
						title.Bounds = new WidgetBounds(0, (layout.Window.Height - titleHeight) / 2,
							layout.Window.Width, titleHeight);
					}
				}
			}

			if (clientContainer != null)
			{
				clientContainer.Bounds = layout.ClientList;
				if (clientListWidget != null)
					clientListWidget.Bounds = new WidgetBounds(0, 0,
						clientContainer.Bounds.Width, clientContainer.Bounds.Height);

				if (clientListWidget is ScrollPanelWidget clientList)
				{
					var contentWidth = Math.Max(1,
						clientList.Bounds.Width - clientList.ScrollbarWidth);
					foreach (var row in clientList.Children)
					{
						row.Bounds = new WidgetBounds(0, row.Bounds.Y, contentWidth, row.Bounds.Height);
						ApplyClientRow(row, policy, row.Id == "HEADER");
					}

					clientList.Layout?.AdjustChildren();
				}
			}

			if (join != null)
				join.Bounds = layout.Join;

		}

		public static WidgetBounds[] OnlineDetailBounds(int width, int height, IosMenuLayoutPolicy policy)
		{
			var gap = Math.Min(policy.Gap, Math.Max(0, height / 40));
			var row = Math.Min(policy.MinimumTarget, Math.Max(1, height / 12));
			var joinHeight = Math.Min(policy.MinimumTarget, Math.Max(1, height / 6));
			var mapHeight = Math.Max(1, height - 4 * row - joinHeight - 5 * gap);
			var bounds = new WidgetBounds[6];
			bounds[0] = new WidgetBounds(0, 0, width, row);
			bounds[1] = new WidgetBounds(0, row + gap, width, mapHeight);
			for (var i = 2; i < 5; i++)
				bounds[i] = new WidgetBounds(0, bounds[i - 1].Bottom + gap, width, row);
			bounds[5] = new WidgetBounds(0, height - joinHeight, width, joinHeight);
			return bounds;
		}

		static void ApplyOnlineDetails(Widget selected, IosMenuLayoutPolicy policy)
		{
			var bounds = OnlineDetailBounds(selected.Bounds.Width, selected.Bounds.Height, policy);
			var ids = new[] { "SELECTED_MAP", "MAP_BG", "SELECTED_ONLINE_MODE",
				"SELECTED_PLAYERS", "SELECTED_CONNECTION", "JOIN_BUTTON" };
			for (var i = 0; i < ids.Length; i++)
			{
				var widget = Direct(selected, ids[i]);
				if (widget == null)
					continue;

				widget.Bounds = bounds[i];
				if (widget is LabelWidget label)
				{
					label.Font = i == 0 ? "SettingsTitle" : "IosRegular";
					if (bounds[i].Height < 32)
						label.Font = i == 0 ? "SettingsBold" : "SettingsRegular";
					label.VAlign = TextVAlign.Middle;
					label.WordWrap = false;
					IosResponsiveText.Configure(label, false);
				}
			}

			var background = Direct(selected, "MAP_BG");
			if (background != null)
			{
				background.IsVisible = () => true;
				if (background is BackgroundWidget surface)
					surface.Background = null;
				var preview = Direct(background, "SELECTED_MAP_PREVIEW");
				if (preview != null)
					preview.Bounds = new WidgetBounds(policy.Gap, policy.Gap,
						Math.Max(1, bounds[1].Width - 2 * policy.Gap), Math.Max(1, bounds[1].Height - 2 * policy.Gap));
			}

			// Online room details use the compact summary instead of the LAN client list.
			var status = Direct(selected, "SELECTED_STATUS");
			if (status != null)
				status.Bounds = new WidgetBounds(0, 0, 0, 0);
			var clients = Direct(selected, "CLIENT_LIST_CONTAINER");
			if (clients != null)
				clients.Bounds = new WidgetBounds(0, 0, 0, 0);
		}

		public static void ApplyClientRow(Widget row, IosMenuLayoutPolicy policy, bool isHeader)
		{
			if (row == null || !policy.Enabled)
				return;

			var height = isHeader ? policy.MinimumReadableTextHeight : policy.MinimumTarget;
			row.Bounds = new WidgetBounds(0, row.Bounds.Y, Math.Max(1, row.Bounds.Width), height);
			var local = new WidgetBounds(0, 0, row.Bounds.Width, height);
			var label = Direct(row, "LABEL");
			if (isHeader)
				ApplyLabel(label, local, true);
			else
			{
				var flag = Direct(row, "FLAG");
				var flagWidth = Math.Min(height, Math.Max(1, row.Bounds.Width / 5));
				if (flag != null)
					flag.Bounds = new WidgetBounds(0, 0, flagWidth, height);

				var nameX = Math.Min(row.Bounds.Width, flagWidth + policy.Gap);
				ApplyLabel(label, new WidgetBounds(
					nameX, 0, Math.Max(1, row.Bounds.Width - nameX), height), false);
				ApplyLabel(Direct(row, "NOFLAG_LABEL"), local, false);
			}
		}

		static void ApplyLabel(Widget widget, WidgetBounds bounds, bool bold)
		{
			if (widget == null)
				return;

			widget.Bounds = bounds;
			if (widget is LabelWidget label)
			{
				label.Font = IosMenuLayoutPolicy.TouchFont(label.Font, false, bold);
				label.WordWrap = false;
				label.VAlign = TextVAlign.Middle;
				IosResponsiveText.Configure(label, false);
			}
		}

		static Widget Direct(Widget parent, string id)
		{
			return parent?.Children.FirstOrDefault(child => child.Id == id);
		}

		static WidgetBounds Inset(WidgetBounds bounds)
		{
			return new WidgetBounds(bounds.X + 1, bounds.Y + 1,
				Math.Max(1, bounds.Width - 2), Math.Max(1, bounds.Height - 2));
		}
	}
}
