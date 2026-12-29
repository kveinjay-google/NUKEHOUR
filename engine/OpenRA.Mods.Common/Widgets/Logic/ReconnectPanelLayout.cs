// Copyright 2026 Nuke Hour contributors. GPL-3.0-or-later.
using System;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	// Presentation only; the network connection remains responsible for recovery.
	public sealed class ReconnectPanelLayout
	{
		public WidgetBounds Panel { get; }
		public WidgetBounds Title { get; }
		public WidgetBounds Emblem { get; }
		public WidgetBounds Status { get; }
		public WidgetBounds Help { get; }

		public ReconnectPanelLayout(IosScreenSnapshot screen)
		{
			var compact = screen.IsCompactPhone;
			Panel = MultiplayerScreenLayout.ContentBounds(screen, 680, compact ? 280 : 396);
			var inset = screen.LogicalPoints(compact ? 16 : 24);
			var gap = screen.LogicalPoints(compact ? 8 : 12);
			var usable = Math.Max(1, Panel.Height - 2 * inset - 3 * gap);
			var titleHeight = usable * 2 / 10;
			var emblemSize = usable * 3 / 10;
			var statusHeight = usable * 2 / 10;
			var width = Math.Max(1, Panel.Width - 2 * inset);
			Title = new WidgetBounds(inset, inset, width, titleHeight);
			Emblem = new WidgetBounds((Panel.Width - emblemSize) / 2, Title.Bottom + gap, emblemSize, emblemSize);
			Status = new WidgetBounds(inset, Emblem.Bottom + gap, width, statusHeight);
			Help = new WidgetBounds(inset, Status.Bottom + gap, width, Math.Max(1, Panel.Height - inset - Status.Bottom - gap));
		}
	}
}
