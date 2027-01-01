using System;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	// Geometry is expressed in UI logical pixels, with native-point touch targets.
	public sealed class CampaignBrowserLayout
	{
		public static string NumberedTitle(int number, string title)
			=> number > 0 ? number.ToString("D2", System.Globalization.CultureInfo.InvariantCulture) + " " + title : title;
		// Read live bounds and measure with the current font: resize must never
		// permanently discard the full localized title.
		public static Func<string> CreateTitleGetter(Func<string> text, Func<int> width, Func<string, int> measure)
			=> () => Ingame.IosSupportPowerTooltipPolicy.FitSingleLine(text(), Math.Max(1, width()),
				value => new OpenRA.Primitives.Size(measure(value), 1));

		public static (WidgetBounds Title, WidgetBounds Status) MissionRowTextBounds(
			int rowWidth, int rowHeight, int gap, int statusWidth, int measuredTitleWidth)
		{
			var safeGap = Math.Max(0, gap);
			var safeStatusWidth = Math.Max(1, statusWidth);
			var maximumTitleWidth = Math.Max(1, rowWidth - 3 * safeGap - safeStatusWidth);
			var titleWidth = Math.Min(maximumTitleWidth, Math.Max(1, measuredTitleWidth));
			var title = new WidgetBounds(safeGap, 0, titleWidth, rowHeight);
			var status = new WidgetBounds(title.Right + safeGap, 0, safeStatusWidth, rowHeight);
			return (title, status);
		}

		public WidgetBounds Factions { get; }
		public WidgetBounds Content { get; }
		public WidgetBounds List { get; }
		public WidgetBounds Summary { get; }
		public WidgetBounds Info { get; }
		public WidgetBounds Map { get; }
		public WidgetBounds Intel { get; }
		public WidgetBounds Start { get; }
		public WidgetBounds Back { get; }
		public int Gap { get; }
		public int RowHeight { get; }
		public int ListHeight { get; }
		public int Target { get; }
		public int Heading { get; }

		readonly bool soviet;

		public CampaignBrowserLayout(IosScreenSnapshot snapshot, bool expanded = false, bool soviet = false, bool touch = false, bool hasOtherMissions = true)
		{
			this.soviet = soviet;
			var console = soviet ? new SovietOnlineFrame(snapshot, touch) : default;
			if (soviet)
			{
				Content = console.Content;
				Gap = console.Gap;
				Target = console.Target;
				Heading = console.Heading.Height;
			}
			else
			{
				var frame = MultiplayerScreenLayout.ContentBounds(snapshot);
				var railClearance = snapshot.LogicalPoints(12);
				Content = new WidgetBounds(frame.X + railClearance, frame.Y + railClearance,
					Math.Max(1, frame.Width - 2 * railClearance), Math.Max(1, frame.Height - 2 * railClearance));
				Gap = snapshot.LogicalPoints(snapshot.IsCompactPhone ? 8 : 16);
				Target = snapshot.LogicalPoints(48);
				Heading = snapshot.LogicalPoints(snapshot.IsCompactPhone ? 32 : 44);
			}

			var top = Content.Y + Heading + Gap;
			var footer = Content.Bottom - Target;
			var bodyHeight = footer - Gap - top;
			RowHeight = Target;
			ListHeight = bodyHeight - 2 * Gap;
			if (soviet)
			{
				// Show complete rows below the group header at the initial scroll position.
				var spacing = Math.Max(2, Gap / 3);
				var available = bodyHeight - 2 * Gap - Heading - 2 * spacing;
				var count = Math.Max(1, available / (Target + spacing));
				RowHeight = Math.Max(Target, available / count - spacing);
				ListHeight = Math.Min(ListHeight, Heading + 2 * spacing + count * (RowHeight + spacing));
			}

			// The Soviet back button lives in the heading. Reserve a footer only for loose missions.
			Factions = new WidgetBounds(Content.X, top, Content.Width,
				soviet && !hasOtherMissions ? Content.Bottom - top : bodyHeight);
			var columnWidth = (Content.Width - 2 * Gap) / 3;
			var columnsX = Content.X + (Content.Width - (3 * columnWidth + 2 * Gap)) / 2;
			List = new WidgetBounds(columnsX, top, columnWidth, bodyHeight);
			Summary = new WidgetBounds(List.Right + Gap, top, columnWidth, bodyHeight);
			Info = new WidgetBounds(Summary.Right + Gap, top, columnWidth, bodyHeight);
			if (expanded)
				Info = new WidgetBounds(Content.X, top, Content.Width, bodyHeight);
			Map = new WidgetBounds(Gap, Gap, Summary.Width - 2 * Gap, Math.Max(1, bodyHeight - 2 * Gap));
			Intel = new WidgetBounds(Gap, Gap, Info.Width - 2 * Gap, bodyHeight - 2 * Gap);
			var buttonWidth = Math.Min(snapshot.LogicalPoints(240), (Content.Width - Gap) / 2);
			Back = soviet
				? new WidgetBounds(Content.X + console.Back.X, Content.Y, console.Back.Width, console.Back.Height)
				: new WidgetBounds(Content.Right - buttonWidth, footer, buttonWidth, Target);
			Start = new WidgetBounds(soviet ? Content.Right - buttonWidth : Back.X - Gap - buttonWidth, footer, buttonWidth, Target);
		}

		public void Apply(Widget root, IosScreenSnapshot snapshot, bool touch)
		{
			root.Bounds = new WidgetBounds(0, 0, snapshot.EffectiveSize.Width, snapshot.EffectiveSize.Height);
			Set(root, "CAMPAIGN_SHELL", root.Bounds);
			Set(root, "MISSIONBROWSER_TITLE", new WidgetBounds(Content.X, Content.Y,
				soviet ? Content.Width - Back.Width - Gap : Content.Width, Heading));
			Set(root, "CAMPAIGN_FACTIONS", Factions);
			for (var i = 0; i < 3; i++)
			{
				var cell = (Factions.Width - 2 * Gap) / 3;
				Set(root, new[] { "FACTION_ALLIES", "FACTION_SOVIETS", "FACTION_YURI" }[i], new WidgetBounds(i * (cell + Gap), 0, cell, Factions.Height));
				var artInset = Math.Max(4, snapshot.LogicalPoints(5));
				Set(root, "FACTION_ART_" + i, new WidgetBounds(artInset, artInset,
					cell - 2 * artInset, Factions.Height - 2 * artInset));
			}
			Set(root, "CAMPAIGN_EMPTY", Factions);
			var emptyArtSize = Math.Max(1, Math.Min(Factions.Height * 3 / 5, Factions.Width / 3));
			Set(root, "CAMPAIGN_EMPTY_ART", new WidgetBounds((Factions.Width - emptyArtSize) / 2, Gap, emptyArtSize, emptyArtSize));
			var emptyTextWidth = Math.Min(Factions.Width - 2 * Gap, snapshot.LogicalPoints(600));
			Set(root, "CAMPAIGN_EMPTY_TEXT", new WidgetBounds((Factions.Width - emptyTextWidth) / 2, emptyArtSize + 2 * Gap,
				emptyTextWidth, Math.Max(1, Factions.Height - emptyArtSize - 3 * Gap)));
			Set(root, "CAMPAIGN_OTHER", new WidgetBounds(Content.X, Start.Y, Start.Width, Start.Height));
			Set(root, "CAMPAIGN_LIST_FRAME", List);
			Set(root, "MISSION_LIST", new WidgetBounds(Gap, Gap, List.Width - 2 * Gap, ListHeight));
			Set(root, "CAMPAIGN_SUMMARY", Summary);
			Set(root, "MISSION_INFO", Info);
			Set(root, "MISSION_BG", Map);
			var mapHeading = snapshot.IsCompactPhone ? 0 : Math.Min(Heading, Map.Height / 3);
			root.Get("CAMPAIGN_MAP_HEADING").IsVisible = () => !snapshot.IsCompactPhone;
			Set(root, "CAMPAIGN_MAP_HEADING", new WidgetBounds(Gap, 0, Map.Width - 2 * Gap, mapHeading));
			Set(root, "MISSION_PREVIEW", new WidgetBounds(Gap, mapHeading + Gap, Math.Max(1, Map.Width - 2 * Gap), Math.Max(1, Map.Height - mapHeading - 2 * Gap)));
			root.Get("CAMPAIGN_SELECTED_TITLE").IsVisible = () => false;
			root.Get("CAMPAIGN_SELECTED_STATUS").IsVisible = () => false;
			var selectedTitleHeight = Math.Min(Heading, Map.Height / 3);
			var summaryTextWidth = Summary.Width - 2 * Gap;
			var summaryTextY = Gap;
			root.Get("CAMPAIGN_SELECTED_THEME").IsVisible = () => false;
			Set(root, "CAMPAIGN_SELECTED_TITLE", new WidgetBounds(Gap, summaryTextY, summaryTextWidth, selectedTitleHeight));
			Set(root, "CAMPAIGN_SELECTED_STATUS", new WidgetBounds(Gap, summaryTextY + selectedTitleHeight, summaryTextWidth, selectedTitleHeight));
			Set(root, "CAMPAIGN_SELECTED_THEME", new WidgetBounds(Gap, 2 * selectedTitleHeight, summaryTextWidth, Map.Height - 2 * selectedTitleHeight));
			Set(root, "MISSION_DETAIL", Intel);
			Set(root, "CAMPAIGN_INTEL_HEADING", new WidgetBounds(Gap, 0, Intel.Width - 2 * Gap, Heading));
			Set(root, "MISSION_DESCRIPTION_PANEL", new WidgetBounds(0, Heading, Intel.Width, Math.Max(1, Intel.Height - Heading)));
			Set(root, "STARTGAME_BUTTON", Start);
			Set(root, "BACK_BUTTON", Back);
			Set(root, "MISSION_BIN", new WidgetBounds(Content.X, Info.Y, Content.Width, Info.Height));
			Set(root, "MISSION_VIDEO", new WidgetBounds(Gap, Gap, Content.Width - 2 * Gap, Info.Height - 2 * Gap));
			foreach (var id in new[] { "START_BRIEFING_VIDEO_BUTTON", "STOP_BRIEFING_VIDEO_BUTTON", "START_INFO_VIDEO_BUTTON", "STOP_INFO_VIDEO_BUTTON" })
				Set(root, id, new WidgetBounds(Content.X + (id.Contains("INFO") ? List.Width / 2 : 0), Start.Y,
					Math.Max(1, List.Width / 2 - Gap), Target));

			LobbyLogic.ApplySovietLobbyStyle(root, touch);
			foreach (var id in new[] { "CAMPAIGN_SUMMARY", "CAMPAIGN_LIST_FRAME", "MISSION_INFO" })
				root.Get<BackgroundWidget>(id).Background = "cc-mp-field";
			root.Get<BackgroundWidget>("MISSION_BG").Background = "";
			root.Get<BackgroundWidget>("MISSION_DETAIL").Background = "";
			foreach (var id in new[] { "MISSIONBROWSER_TITLE", "CAMPAIGN_SELECTED_TITLE" })
				root.Get<OpenRA.Mods.Common.Widgets.LabelWidget>(id).Font = touch ? "IosBold" : "SettingsTitle";
			if (soviet)
			{
				SovietOnlineLayout.Skin(root);
				root.Get("CAMPAIGN_SHELL").IsVisible = () => false;
				SovietOnlineLayout.Title(root, root.Get<LabelWidget>("MISSIONBROWSER_TITLE"), "C A M P A I G N");
				var heading = root.Get<ButtonWidget>("CAMPAIGN_INTEL_HEADING");
				heading.Font = HeadingFont(heading, heading.Bounds.Width - 20);
				IosResponsiveText.Configure(heading);
				var mapLabel = root.Get<LabelWidget>("CAMPAIGN_MAP_HEADING");
				mapLabel.Font = HeadingFont(mapLabel, mapLabel.Bounds.Width);
				IosResponsiveText.Configure(mapLabel, false);
			}

			var list = root.Get<ScrollPanelWidget>("MISSION_LIST");
			list.ScrollBar = ScrollBar.Hidden;
			list.ScrollbarWidth = 0;
			list.ItemSpacing = Math.Max(2, Gap / 3);
			if (soviet)
				list.TopBottomSpacing = list.ItemSpacing;
			list.EnableContentDragging = true;
			foreach (var item in list.Children)
			{
				var group = item.Id == "HEADER";
				item.Bounds.X = 0;
				item.Bounds.Width = list.Bounds.Width;
				item.Bounds.Height = group ? Heading : RowHeight;
				if (group)
				{
					Set(item, "LABEL", new WidgetBounds(Gap, 0, item.Bounds.Width - 2 * Gap, Heading));
					var label = item.Get<LabelWidget>("LABEL");
					label.Align = TextAlign.Left;
					if (soviet)
					{
						label.Font = HeadingFont(label, label.Bounds.Width);
						IosResponsiveText.Configure(label, false);
					}
				}
				else
					ApplyMissionRow(item);
			}
			list.Layout.AdjustChildren();
			var intel = root.Get<ScrollPanelWidget>("MISSION_DESCRIPTION_PANEL");
			intel.ScrollBar = ScrollBar.Hidden;
			intel.ScrollbarWidth = 0;
			intel.EnableContentDragging = true;
			intel.TopBottomSpacing = snapshot.LogicalPoints(snapshot.IsCompactPhone ? 16 : 24);
		}

		static string HeadingFont(Widget widget, int width)
		{
			var text = IosResponsiveText.SourceText(widget);
			if (Game.Renderer.Fonts["BigBold"].Measure(text).X <= width)
				return "BigBold";
			return Game.Renderer.Fonts["SettingsBold"].Measure(text).X <= width ? "SettingsBold" : "Bold";
		}

		public void ApplyMissionRow(Widget item)
		{
			var title = item.Get<LabelWithTooltipWidget>("TITLE");
			var status = item.Get<LabelWidget>("STATUS");
			if (soviet)
			{
				title.Font = "SettingsRegular";
				status.Font = "SettingsBold";
			}

			var fullTitle = title.GetTooltipText();
			if (string.IsNullOrEmpty(fullTitle))
				fullTitle = title.GetText();
			var bounds = MissionRowTextBounds(item.Bounds.Width, RowHeight, Gap,
				Math.Max(28, Game.Renderer.Fonts[status.Font].Measure(status.GetText()).X),
				Game.Renderer.Fonts[title.Font].Measure(fullTitle).X);
			var iconSize = Math.Min(RowHeight / 2, Target / 2);
			Set(item, "MISSION_LOCK", new WidgetBounds(item.Bounds.Width - Gap - iconSize,
				(RowHeight - iconSize) / 2, iconSize, iconSize));
			title.Bounds = bounds.Title;
			status.Bounds = bounds.Status;
			title.VAlign = status.VAlign = TextVAlign.Middle;
			title.WordWrap = status.WordWrap = false;
			status.Align = TextAlign.Left;
		}

		static void Set(Widget root, string id, WidgetBounds bounds)
		{
			var widget = root.GetOrNull(id);
			if (widget != null)
				widget.Bounds = bounds;
		}
	}
}
