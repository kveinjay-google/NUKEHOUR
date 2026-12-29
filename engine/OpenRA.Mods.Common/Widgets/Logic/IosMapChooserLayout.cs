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
using OpenRA.Primitives;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public sealed class IosMapChooserLayout
	{
		const int FooterButtonCount = 5;

		readonly int gap;
		readonly bool commandCenter;
		public Rectangle Search { get; }
		public Rectangle AllTab { get; }
		public Rectangle FavoritesTab { get; }
		public Rectangle FavoriteAction { get; }
		public Rectangle ResultCount { get; }
		public Rectangle PageNumber { get; }

		public bool UsesList { get; }
		public int MapsPerPage { get; } = 6;
		public Rectangle PreviewZoom { get; }
		public Rectangle CardFavorite { get; }
		public int MinimumTarget { get; }
		public int ScrollbarWidth { get; }
		public Rectangle Panel { get; }
		public Rectangle LocalPanel { get; }
		public Rectangle Title { get; }
		public Rectangle TabBar { get; }
		public Rectangle SystemTab { get; }
		public Rectangle RemoteTab => SystemTab;
		public Rectangle UserTab { get; }
		public Rectangle UserTabFor(bool systemMapsVisible) => systemMapsVisible ? UserTab : SystemTab;
		public Rectangle RemoteStatus { get; }
		public Rectangle PreviousMap { get; }
		public Rectangle NextMap { get; }
		public Rectangle MapPane { get; }
		public Rectangle SelectedMap { get; }
		public Rectangle SelectedPreview { get; }
		public Rectangle SelectedTitle { get; }
		public Rectangle PreviewPreviousMap { get; }
		public Rectangle PreviewNextMap { get; }
		public Rectangle SelectedDetails { get; }
		public Rectangle SelectedAuthor { get; }
		public int RowHeight { get; }
		public int GridColumns { get; }
		public int CardWidth { get; }
		public int CardHeight { get; }
		public Rectangle CardPreview { get; }
		public Rectangle CardPlayerCount { get; }
		public Rectangle CardTitle { get; }
		public int Gap => gap;
		public Rectangle FilterRow { get; }
		public Rectangle FilterLabel { get; }
		public Rectangle FilterInput { get; }
		public Rectangle FilterJoiner { get; }
		public Rectangle GameModeFilter { get; }
		public Rectangle OrderByLabel { get; }
		public Rectangle OrderBy { get; }
		public Rectangle Footer { get; }

		public static IosMapChooserLayout Create(IosScreenSnapshot snapshot, bool commandCenter = false, bool useMobileSurface = false)
			=> new(snapshot, commandCenter, useMobileSurface);

		public static IosMapChooserLayout SovietList(IosScreenSnapshot snapshot) => new(snapshot);

		// The list scrolls in exact row groups. Half a gutter above and below
		// each page makes one scroll-panel height equal to N complete rows.
		IosMapChooserLayout(IosScreenSnapshot snapshot)
		{
			UsesList = commandCenter = true;
			var compact = snapshot.IsCompactPhone;
			gap = 2 * snapshot.LogicalPoints(compact ? 2 : 4);
			var safe = snapshot.SafeBounds;
			Panel = IosTouchDialogLayout.Inset(safe, snapshot.LogicalPoints(2));
			LocalPanel = new Rectangle(0, 0, Panel.Width, Panel.Height);
			var inner = IosTouchDialogLayout.Inset(LocalPanel, gap);
			MinimumTarget = Math.Max(snapshot.LogicalPoints(48), inner.Height / 15);
			ScrollbarWidth = Math.Min(MinimumTarget, snapshot.LogicalPoints(24));
			var titleHeight = Math.Max(snapshot.LogicalPoints(compact ? 28 : 36), inner.Height / 18);
			Title = new Rectangle(inner.X, inner.Y, inner.Width, titleHeight);
			TabBar = new Rectangle(inner.X, Title.Bottom + gap, inner.Width, MinimumTarget);
			var widths = WeightedWidths(TabBar.Width - 4 * gap, 32, 11, 20, 22, 15);
			var x = inner.X;
			Search = Next(ref x, TabBar.Y, widths[0], MinimumTarget);
			x += gap;
			AllTab = Next(ref x, TabBar.Y, widths[1], MinimumTarget);
			x += gap;
			SystemTab = Next(ref x, TabBar.Y, widths[2], MinimumTarget);
			x += gap;
			UserTab = Next(ref x, TabBar.Y, widths[3], MinimumTarget);
			x += gap;
			FavoritesTab = Next(ref x, TabBar.Y, widths[4], MinimumTarget);
			RemoteStatus = Rectangle.FromLTRB(SystemTab.Right + gap, TabBar.Top, TabBar.Right, TabBar.Bottom);

			Footer = new Rectangle(inner.X, inner.Bottom - MinimumTarget, inner.Width, MinimumTarget);
			var available = Footer.Top - TabBar.Bottom - 2 * gap;
			MapsPerPage = Math.Clamp(available / (MinimumTarget + gap), 1, compact ? 5 : 6);
			RowHeight = Math.Max(1, available / MapsPerPage);
			var bodyHeight = RowHeight * MapsPerPage;
			var bodyTop = TabBar.Bottom + gap + (available - bodyHeight) / 2;
			MapPane = new Rectangle(inner.X, bodyTop, (inner.Width - gap) * 48 / 100, bodyHeight);
			SelectedMap = Rectangle.FromLTRB(MapPane.Right + gap, bodyTop, inner.Right, MapPane.Bottom);
			var caption = Math.Min(MinimumTarget, Math.Max(1, (bodyHeight - gap) / 3));
			// Keep the entire preview clear, even on maps wider than the panel.
			var titleInset = MinimumTarget + gap;
			PreviewZoom = new Rectangle(0, 0, caption, caption);
			SelectedTitle = new Rectangle(titleInset, 0, SelectedMap.Width - 2 * titleInset, caption);
			FavoriteAction = new Rectangle(SelectedMap.Right - MinimumTarget, bodyTop, MinimumTarget, caption);
			SelectedPreview = new Rectangle(2 * gap, caption, SelectedMap.Width - 4 * gap, Math.Max(1, bodyHeight - 2 * caption));
			var controlsY = bodyHeight - caption;
			PreviewPreviousMap = new Rectangle(gap, controlsY, caption, caption);
			PreviewNextMap = new Rectangle(SelectedMap.Width - gap - caption, controlsY, caption, caption);
			SelectedDetails = Rectangle.FromLTRB(PreviewPreviousMap.Right, controlsY, PreviewNextMap.Left, bodyHeight);
			GridColumns = 1;
			CardWidth = MapPane.Width - ScrollbarWidth - 2 * gap;
			CardHeight = RowHeight - gap;
			var inset = Math.Max(gap, CardHeight / 10);
			var star = Math.Min(MinimumTarget, CardHeight);
			CardPreview = new Rectangle(inset, inset, Math.Min(CardWidth / 4, CardHeight * 3 / 2), CardHeight - 2 * inset);
			CardFavorite = new Rectangle(CardWidth - star - gap, (CardHeight - star) / 2, star, star);
			var countWidth = Math.Min(CardWidth / 5, Math.Max(MinimumTarget, CardWidth / 8));
			CardPlayerCount = new Rectangle(CardFavorite.X - countWidth, 0, countWidth, CardHeight);
			CardTitle = Rectangle.FromLTRB(CardPreview.Right + gap, 0, CardPlayerCount.Left - gap, CardHeight);

			PreviousMap = new Rectangle(Footer.X, Footer.Y, MinimumTarget, Footer.Height);
			PageNumber = new Rectangle(PreviousMap.Right + gap, Footer.Y, Math.Max(MinimumTarget, Footer.Width / 10), Footer.Height);
			NextMap = new Rectangle(PageNumber.Right + gap, Footer.Y, MinimumTarget, Footer.Height);
			ResultCount = Rectangle.FromLTRB(NextMap.Right + 2 * gap, Footer.Top, MapPane.Right, Footer.Bottom);
			FilterRow = FilterInput = ResultCount;
		}

		public static Rectangle MapArtworkContentBounds(IosScreenSnapshot snapshot)
		{
			if (snapshot.IsCompactPhone)
				return IosTouchDialogLayout.Inset(snapshot.SafeBounds, snapshot.LogicalPoints(2));

			// Keep the full approved shell opening available, including its title plate.
			var safe = snapshot.SafeBounds;
			var width = snapshot.EffectiveSize.Width;
			var height = snapshot.EffectiveSize.Height;
			var left = Math.Max(safe.Left, (int)Math.Ceiling(width * .02));
			var top = Math.Max(safe.Top, (int)Math.Ceiling(height * .015));
			var right = Math.Min(safe.Right, (int)Math.Floor(width * .98));
			var bottom = Math.Min(safe.Bottom, (int)Math.Floor(height * .96));
			return Rectangle.FromLTRB(left, top, Math.Max(left, right), Math.Max(top, bottom));
		}

		IosMapChooserLayout(IosScreenSnapshot snapshot, bool commandCenter, bool useMobileSurface)
		{
			this.commandCenter = commandCenter;
			MinimumTarget = snapshot.LogicalPoints(48);
			ScrollbarWidth = MinimumTarget;
			gap = snapshot.LogicalPoints(snapshot.IsCompactPhone ? 6 : 12);
			var safeMargin = snapshot.LogicalPoints(snapshot.IsCompactPhone ? 8 : 18);
			Panel = commandCenter ? (useMobileSurface
				? IosTouchDialogLayout.Inset(snapshot.SafeBounds, snapshot.LogicalPoints(snapshot.IsCompactPhone ? 2 : 8))
				: MapArtworkContentBounds(snapshot)) :
				IosTouchDialogLayout.Inset(snapshot.SafeBounds, safeMargin);
			LocalPanel = new Rectangle(0, 0, Panel.Width, Panel.Height);

			var contentInset = snapshot.LogicalPoints(snapshot.IsCompactPhone ? 8 : 20);
			var inner = commandCenter ? LocalPanel : IosTouchDialogLayout.Inset(LocalPanel, contentInset);
			var titleHeight = snapshot.LogicalPoints(snapshot.IsCompactPhone ? 28 : 44);
			Title = new Rectangle(inner.X, inner.Y, inner.Width, Math.Min(titleHeight, inner.Height));
			TabBar = new Rectangle(inner.X, Title.Bottom + gap, inner.Width, MinimumTarget);
			Footer = new Rectangle(inner.X, inner.Bottom - MinimumTarget, inner.Width, MinimumTarget);
			FilterRow = new Rectangle(inner.X, Footer.Top - gap - MinimumTarget, inner.Width, MinimumTarget);
			MapPane = Rectangle.FromLTRB(
				inner.Left,
				TabBar.Bottom + gap,
				inner.Right,
				Math.Max(TabBar.Bottom + gap, FilterRow.Top - gap));
			RowHeight = MinimumTarget + 2 * gap;
			if (commandCenter)
			{
				var listWidth = 2 * Math.Max(0, MapPane.Width - gap) / 3;
				SelectedMap = new Rectangle(MapPane.X + listWidth + gap, MapPane.Y,
					Math.Max(0, MapPane.Width - listWidth - gap), MapPane.Height);
				MapPane = new Rectangle(MapPane.X, MapPane.Y, listWidth, MapPane.Height);
				var labelHeight = snapshot.LogicalPoints(24);
				var previewHeight = Math.Max(0, Math.Min(SelectedMap.Width,
					SelectedMap.Height - 2 * labelHeight - gap));
				SelectedPreview = new Rectangle(gap, gap,
					Math.Max(1, SelectedMap.Width - 2 * gap), Math.Max(1, previewHeight - 2 * gap));
				SelectedDetails = new Rectangle(0, SelectedPreview.Bottom + gap, SelectedMap.Width, labelHeight);
				SelectedTitle = new Rectangle(0, SelectedDetails.Bottom, SelectedMap.Width, 0);
				SelectedAuthor = new Rectangle(0, SelectedDetails.Bottom, SelectedMap.Width, labelHeight);
			}

			GridColumns = 3;
			CardWidth = Math.Max(MinimumTarget,
				(MapPane.Width - (commandCenter ? ScrollbarWidth : 0) - (GridColumns + 1) * gap) / GridColumns);
			var cardLabelHeight = snapshot.LogicalPoints(24);
			CardHeight = Math.Max(MinimumTarget, CardWidth * 3 / 4 + 2 * cardLabelHeight + gap);
			// Keep both rows' captions visible when the viewport can accommodate
			// two readable previews; compact phones retain their larger scroll cards.
			var twoRowHeight = (MapPane.Height - 3 * gap) / 2;
			if (commandCenter && twoRowHeight >= MinimumTarget + 2 * cardLabelHeight + gap)
				CardHeight = Math.Min(CardHeight, twoRowHeight);
			var cardInset = Math.Max(1, gap / 2);
			CardPreview = new Rectangle(cardInset, cardInset, Math.Max(0, CardWidth - 2 * cardInset),
				Math.Max(0, CardHeight - 2 * cardLabelHeight - 3 * cardInset));
			CardTitle = new Rectangle(cardInset, CardPreview.Bottom + cardInset,
				Math.Max(0, CardWidth - 2 * cardInset), cardLabelHeight);
			CardPlayerCount = new Rectangle(cardInset, CardTitle.Bottom,
				Math.Max(0, CardWidth - 2 * cardInset), cardLabelHeight);

			var tabWidth = Math.Max(MinimumTarget, (TabBar.Width - gap) / 4);
			SystemTab = new Rectangle(TabBar.X, TabBar.Y, tabWidth, TabBar.Height);
			UserTab = new Rectangle(SystemTab.Right + gap, TabBar.Y, tabWidth, TabBar.Height);
			var arrowX = inner.Right - MinimumTarget;
			var arrowY = MapPane.Y + Math.Max(0, (MapPane.Height - 2 * MinimumTarget - gap) / 2);
			PreviousMap = new Rectangle(arrowX, arrowY, MinimumTarget, MinimumTarget);
			NextMap = new Rectangle(arrowX, PreviousMap.Bottom + gap, MinimumTarget, MinimumTarget);
			RemoteStatus = Rectangle.FromLTRB(UserTab.Right + gap, TabBar.Top, TabBar.Right, TabBar.Bottom);

			var filterAvailable = Math.Max(6, FilterRow.Width - 5 * gap);
			var widths = WeightedWidths(filterAvailable, 8, 28, 3, 25, 11, 25);
			var x = FilterRow.X;
			FilterLabel = Next(ref x, FilterRow.Y, widths[0], FilterRow.Height);
			x += gap;
			FilterInput = Next(ref x, FilterRow.Y, widths[1], FilterRow.Height);
			x += gap;
			FilterJoiner = Next(ref x, FilterRow.Y, widths[2], FilterRow.Height);
			x += gap;
			GameModeFilter = Next(ref x, FilterRow.Y, widths[3], FilterRow.Height);
			x += gap;
			OrderByLabel = Next(ref x, FilterRow.Y, widths[4], FilterRow.Height);
			x += gap;
			OrderBy = Rectangle.FromLTRB(x, FilterRow.Y, FilterRow.Right, FilterRow.Bottom);
			if (commandCenter)
			{
				// Match the approved map browser: one toolbar, six cards, a large preview and one footer.
				ScrollbarWidth = snapshot.LogicalPoints(28);
				// Proportions follow the approved 1672 x 941 composition. The body
				// expands on tablets while toolbar and captions retain readable sizes.
				gap = Math.Max(6, inner.Width * 12 / 1600);
				MinimumTarget = Math.Max(snapshot.LogicalPoints(48), inner.Height * 55 / 920);
				Title = new Rectangle(inner.X, inner.Y, inner.Width, Math.Max(28, inner.Height * 74 / 920));
				Footer = new Rectangle(inner.X + gap, inner.Bottom - MinimumTarget - gap,
					inner.Width - 2 * gap, MinimumTarget);
				var toolbarY = Title.Bottom + gap;
				var searchWidth = inner.Width * 32 / 100;
				Search = new Rectangle(inner.X, toolbarY, searchWidth, MinimumTarget);
				var tabWidthNew = (inner.Width - searchWidth - 4 * gap) / 4;
				AllTab = new Rectangle(Search.Right + gap, toolbarY, tabWidthNew, MinimumTarget);
				SystemTab = new Rectangle(AllTab.Right + gap, toolbarY, tabWidthNew, MinimumTarget);
				UserTab = new Rectangle(SystemTab.Right + gap, toolbarY, tabWidthNew, MinimumTarget);
				FavoritesTab = new Rectangle(UserTab.Right + gap, toolbarY, tabWidthNew, MinimumTarget);
				TabBar = new Rectangle(inner.X, toolbarY, inner.Width, MinimumTarget);
				var bodyTop = TabBar.Bottom + 2 * gap;
				var bodyHeight = Math.Max(MinimumTarget, Footer.Top - 3 * gap - bodyTop);
				var listWidthNew = (inner.Width - gap) * 63 / 100;
				MapPane = new Rectangle(inner.X, bodyTop, listWidthNew, bodyHeight);
				SelectedMap = new Rectangle(MapPane.Right + gap, bodyTop,
					inner.Width - listWidthNew - gap, bodyHeight);
				var textHeight = Math.Max(22, inner.Width * 40 / 1600);
				SelectedTitle = new Rectangle(2 * gap, gap, SelectedMap.Width - 4 * gap, textHeight);
				SelectedPreview = new Rectangle(2 * gap, SelectedTitle.Bottom + gap,
					SelectedMap.Width - 4 * gap, Math.Max(1, SelectedMap.Height - textHeight - MinimumTarget - 4 * gap));
				SelectedDetails = new Rectangle(2 * gap, SelectedPreview.Bottom + gap,
					SelectedMap.Width - MinimumTarget - 3 * gap, MinimumTarget);
				SelectedAuthor = new Rectangle(gap, SelectedMap.Height - gap, 0, 0);
				FavoriteAction = new Rectangle(SelectedMap.Right - gap - MinimumTarget,
					SelectedMap.Y + SelectedDetails.Y, MinimumTarget, MinimumTarget);
				CardWidth = Math.Max(1, (MapPane.Width - ScrollbarWidth - 4 * gap) / 3);
				CardHeight = Math.Max(1, (MapPane.Height - 3 * gap) / 2);
				var inset = Math.Max(4, gap / 2);
				var captionHeight = Math.Min(Math.Max(16, inner.Width * 22 / 1600), CardHeight / 3);
				CardHeight = Math.Max(CardHeight, 2 * captionHeight + 3 * inset + MinimumTarget);
				CardPreview = new Rectangle(inset, inset, CardWidth - 2 * inset,
					Math.Max(1, CardHeight - 2 * captionHeight - 3 * inset));
				CardTitle = new Rectangle(inset, CardPreview.Bottom + inset,
					Math.Max(1, CardWidth - 2 * inset), 2 * captionHeight);
				CardPlayerCount = new Rectangle(inset, Math.Max(inset, CardPreview.Bottom - captionHeight),
					CardPreview.Width, captionHeight);
				var overlayY = MapPane.Bottom - 2 * MinimumTarget - 2 * gap;
				FilterRow = new Rectangle(inner.X + gap, overlayY, inner.Width - 2 * gap, MinimumTarget);
				var controlWidth = (FilterRow.Width - 2 * gap) / 3;
				FilterLabel = FilterJoiner = OrderByLabel = new Rectangle(FilterRow.X, overlayY, 0, 0);
				FilterInput = new Rectangle(FilterRow.X, overlayY, controlWidth, MinimumTarget);
				GameModeFilter = new Rectangle(FilterInput.Right + gap, overlayY, controlWidth, MinimumTarget);
				OrderBy = new Rectangle(GameModeFilter.Right + gap, overlayY, controlWidth, MinimumTarget);
				var pageButtonWidth = Math.Max(MinimumTarget, MapPane.Width * 19 / 100);
				PreviousMap = new Rectangle(Footer.X, Footer.Y, pageButtonWidth, MinimumTarget);
				PageNumber = new Rectangle(PreviousMap.Right + gap, Footer.Y, MinimumTarget, MinimumTarget);
				NextMap = new Rectangle(PageNumber.Right + gap, Footer.Y, pageButtonWidth, MinimumTarget);
				ResultCount = new Rectangle(NextMap.Right + 2 * gap, Footer.Y, MapPane.Width / 3, Footer.Height);
				RemoteStatus = new Rectangle(MapPane.X, Footer.Y, MapPane.Width, Footer.Height);
			}

			var previewArrowSize = Math.Min(MinimumTarget, Math.Max(1, SelectedTitle.Height));
			// 28 logical points approximate one centimetre on handheld displays.
			var previewArrowInset = Math.Min(snapshot.LogicalPoints(28), Math.Max(0, (SelectedMap.Width - 2 * previewArrowSize) / 2));
			var previewArrowY = Math.Max(0, (SelectedMap.Height - previewArrowSize) / 2);
			PreviewPreviousMap = new Rectangle(previewArrowInset, previewArrowY, previewArrowSize, previewArrowSize);
			PreviewNextMap = new Rectangle(SelectedMap.Width - previewArrowInset - previewArrowSize,
				previewArrowY, previewArrowSize, previewArrowSize);

		}

		public Rectangle FooterButtonBounds(int index)
		{
			if (index < 0 || index >= FooterButtonCount)
				throw new ArgumentOutOfRangeException(nameof(index));

			if (commandCenter)
			{
				var backWidth = (SelectedMap.Width - 3 * gap) * 41 / 100;
				if (index == 3) return new Rectangle(SelectedMap.X + backWidth + 2 * gap, Footer.Y,
					SelectedMap.Width - backWidth - 3 * gap, Footer.Height);
				if (index == 4) return new Rectangle(SelectedMap.X + gap, Footer.Y, backWidth, Footer.Height);
				return new Rectangle(Footer.X + index * (MinimumTarget + gap), Footer.Y, MinimumTarget, Footer.Height);
			}
			var availableWidth = Math.Max(FooterButtonCount, Footer.Width - (FooterButtonCount - 1) * gap);
			var baseWidth = availableWidth / FooterButtonCount;
			var remainder = availableWidth % FooterButtonCount;
			var x = Footer.X + index * (baseWidth + gap) + Math.Min(index, remainder);
			return new Rectangle(x, Footer.Y, baseWidth + (index < remainder ? 1 : 0), Footer.Height);
		}

		static Rectangle Next(ref int x, int y, int width, int height)
		{
			var result = new Rectangle(x, y, width, height);
			x += width;
			return result;
		}

		static int[] WeightedWidths(int total, params int[] weights)
		{
			var result = new int[weights.Length];
			var assigned = 0;
			var totalWeight = 0;
			foreach (var weight in weights)
				totalWeight += weight;

			for (var i = 0; i < weights.Length; i++)
			{
				result[i] = i == weights.Length - 1 ? total - assigned : total * weights[i] / totalWeight;
				assigned += result[i];
			}

			return result;
		}
	}
}
