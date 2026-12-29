using System;
using System.Linq;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	// Desktop-only geometry: keep descriptions left and preference controls on a common right edge.
	public static class DesktopAdvancedSettingsLayout
	{
		public static void Apply(ScrollPanelWidget scroll)
		{
			var width = Math.Max(1, scroll.Bounds.Width - 24 - scroll.ScrollbarWidth);
			var y = 8;
			var ordered = scroll.Children.Where(r => r.Id != "REPLAY_RECORDING_ROW").ToList();
			var replay = scroll.Children.FirstOrDefault(r => r.Id == "REPLAY_RECORDING_ROW");
			var skirmish = ordered.FindIndex(r => r.Id == "SKIRMISH_SECTION_HEADER");
			if (replay != null) ordered.Insert(skirmish < 0 ? ordered.Count : skirmish + 1, replay);
			foreach (var row in ordered)
			{
				if (row.Id == "SPACER") { row.Bounds.Height = 0; continue; }
				var header = row.Id?.EndsWith("SECTION_HEADER", StringComparison.Ordinal) == true;
				var hint = row.Children.OfType<LabelWidget>().FirstOrDefault(l => l.Id?.EndsWith("_HINT", StringComparison.Ordinal) == true);
				var height = header ? 26 : hint != null ? 64 : 44;
				row.Bounds = new WidgetBounds(12, y, width, height);
				foreach (var child in row.Children)
				{
					if (child is LabelWidget label)
					{
						label.Font = header ? "SettingsBold" : label == hint ? "Tiny" : "SettingsRegular";
						label.Align = TextAlign.Left;
						label.WordWrap = true;
						label.Bounds = new WidgetBounds(8, label == hint ? 32 : 0, row.Id == "RESOURCE_ROW" ? width - Math.Min(240, width / 3) - 24 : width - 64, 32);
					}
					else if (child is CheckboxWidget checkbox)
						checkbox.Bounds = new WidgetBounds(width - 40, 0, 32, 32);
					else if (child is ButtonWidget button)
					{
						var buttonWidth = Math.Min(240, width / 3);
						button.Font = "SettingsBold";
						button.Bounds = new WidgetBounds(width - buttonWidth, 0, buttonWidth, 36);
						var caption = row.GetOrNull<LabelWidget>("DESKTOP_CAPTION");
						if (caption != null) caption.Bounds.Width = Math.Max(1, width - buttonWidth - 24);
					}
					else
					{
						child.Bounds = new WidgetBounds(0, 0, width, 36);
						foreach (var check in child.Children.OfType<CheckboxWidget>())
							check.Bounds = new WidgetBounds(width - 40, 0, 32, 32);
						foreach (var caption in child.Children.OfType<LabelWidget>())
						{
							caption.Font = "SettingsRegular";
							caption.WordWrap = true;
							caption.Bounds = new WidgetBounds(8, 0, width - 64, 36);
						}
					}
				}
				if (row.IsVisible()) y += height + 4;
			}
			scroll.ContentHeight = y + 8;
		}
	}
}
