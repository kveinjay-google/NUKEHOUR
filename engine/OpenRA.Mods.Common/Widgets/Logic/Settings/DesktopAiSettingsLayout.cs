using System;
using System.Linq;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public static class DesktopAiSettingsLayout
	{
		public static bool IsApplied(ScrollPanelWidget scroll) => scroll.Layout is AiRowsLayout;

		public static void Apply(ScrollPanelWidget scroll) => Configure(scroll, DesktopSettingsLayout.ControlHeight, "SettingsRegular");

		public static void Configure(ScrollPanelWidget scroll, int target, string font, bool touchControls = false, bool compactMetadata = false)
		{
			var Inset = Math.Max(8, target / 4);
			var Gap = Math.Max(8, target / 4);
			var Height = target;
			var width = Math.Max(1, scroll.Bounds.Width - 2 * Inset - scroll.ScrollbarWidth);
			var y = scroll.TopBottomSpacing;
			void Row(Widget row, int x, int rowWidth)
			{
				var labelWidth = rowWidth * 34 / 100;
				var controlX = labelWidth + Gap;
				var labels = row.Children.OfType<LabelWidget>().ToArray();
				var controls = row.Children.Where(c => c is ButtonWidget || c is SliderWidget || c is TextFieldWidget).ToArray();
				var value = labels.FirstOrDefault(l => l.Id?.EndsWith("_VALUE", StringComparison.Ordinal) == true);
				var rowHeight = Height;
				foreach (var label in labels)
				{
					label.Font = font;
					if (Game.Renderer != null) SettingsLogic.BindWrappedSettingsLabel(label);
					label.Align = label == value ? TextAlign.Right : TextAlign.Left;
					label.Bounds = label == value ? row.Id == "AI_STYLE_ROW" ? new WidgetBounds(controlX, 0, rowWidth - controlX, Height) : new WidgetBounds(rowWidth - 72, 0, 72, Height)
						: new WidgetBounds(0, 0, value == null && controls.Length == 0 ? rowWidth : labelWidth, rowHeight);
				}
				foreach (var control in controls)
				{
					control.Bounds = new WidgetBounds(controlX, 0, Math.Max(1, rowWidth - controlX - (value == null ? 0 : 82)), Height);
					if (control is ButtonWidget button) { button.Font = font; button.TruncateLabel = true; }
					if (control is TextFieldWidget field) field.Font = font;
					if (control is SliderWidget slider)
					{
						slider.UseTouchStepControls = touchControls;
						slider.TouchStep = 1;
						slider.TouchFont = font;
						if (value != null)
							value.IsVisible = () => !touchControls || !slider.IsVisible();
						if (touchControls)
							slider.Bounds.Width = rowWidth - controlX;
					}
				}
				if (Game.Renderer != null)
					foreach (var label in labels.Where(l => l.IsVisible()))
					{
						label.Bounds.Height = Math.Max(Height, Game.Renderer.Fonts[font].Measure(label.GetText()).Y);
						rowHeight = Math.Max(rowHeight, label.Bounds.Height);
					}
				row.Bounds = new WidgetBounds(x, y, rowWidth, rowHeight);
			}

			void Actions(params string[] ids)
			{
				var rows = ids.Select(id => scroll.Children.FirstOrDefault(r => r.Id == id)).Where(r => r != null).ToArray();
				var visible = rows.Where(r => r.IsVisible()).ToArray();
				var actionWidth = Math.Max(1, (width - Gap * Math.Max(0, visible.Length - 1)) / Math.Max(1, visible.Length));
				var index = 0;
				foreach (var row in rows)
				{
					row.Bounds = new WidgetBounds(Inset + index * (actionWidth + Gap), y, actionWidth, Height);
					foreach (var button in row.Children.OfType<ButtonWidget>())
					{
						button.Font = font;
						button.Bounds = new WidgetBounds(0, 0, actionWidth, Height);
					}
					if (row.IsVisible()) index++;
				}
				if (visible.Length > 0) y += Height + 12;
			}

			var actionIds = new[] { "AI_CREATE_ROW", "AI_EDIT_ROW", "AI_DELETE_ROW", "AI_DEFAULT_ROW", "AI_RESET_ROW", "AI_SAVE_ROW", "AI_CANCEL_ROW" };
			foreach (var id in compactMetadata ? new[] { "AI_PRESET_ROW", "AI_NAME_ROW" } : new[] { "AI_PRESET_ROW", "AI_NAME_ROW", "AI_STATUS_ROW", "AI_BONUSES_ROW" })
			{
				var row = scroll.Children.FirstOrDefault(r => r.Id == id);
				if (row != null && row.IsVisible()) { Row(row, Inset, width); y += row.Bounds.Height + Gap; }
			}
			if (compactMetadata)
			{
				var metadata = scroll.Children.Where(r => r.IsVisible() && (r.Id == "AI_STATUS_ROW" || r.Id == "AI_BONUSES_ROW")).ToArray();
				var metadataWidth = (width - Gap * Math.Max(0, metadata.Length - 1)) / Math.Max(1, metadata.Length);
				for (var i = 0; i < metadata.Length; i++)
					Row(metadata[i], Inset + i * (metadataWidth + Gap), metadataWidth);
				if (metadata.Length > 0) y += metadata.Max(row => row.Bounds.Height) + Gap;
			}
			Actions(actionIds.Take(4).ToArray());
			var parameters = scroll.Children.Where(r => r.IsVisible() && !actionIds.Contains(r.Id) &&
				r.Id != "AI_PRESET_ROW" && r.Id != "AI_NAME_ROW" && r.Id != "AI_STATUS_ROW" && r.Id != "AI_NOTE_ROW" && r.Id != "AI_BONUSES_ROW").ToArray();
			var columns = width >= target * (touchControls ? 24 : 15) ? 2 : 1;
			var columnGap = Math.Max(Gap, target * 3 / 4);
			var cellWidth = (width - (columns - 1) * columnGap) / columns;
			var lineHeight = 0;
			for (var i = 0; i < parameters.Length; i++)
			{
				Row(parameters[i], Inset + (i % columns) * (cellWidth + columnGap), cellWidth);
				lineHeight = Math.Max(lineHeight, parameters[i].Bounds.Height);
				if (i % columns == columns - 1 || i == parameters.Length - 1)
				{
					y += lineHeight + Gap;
					lineHeight = 0;
				}
			}
			Actions(actionIds.Skip(4).ToArray());
			var note = scroll.Children.FirstOrDefault(r => r.Id == "AI_NOTE_ROW");
			if (note != null && note.IsVisible()) { Row(note, Inset, width); y += note.Bounds.Height + Gap; }
			scroll.ContentHeight = y + scroll.TopBottomSpacing;
			scroll.Layout = new AiRowsLayout(scroll, target, font, touchControls, compactMetadata);
		}

		sealed class AiRowsLayout : ILayout
		{
			readonly ScrollPanelWidget scroll;
			readonly int target;
			readonly string font;
			readonly bool touchControls;
			readonly bool compactMetadata;
			public AiRowsLayout(ScrollPanelWidget scroll, int target, string font, bool touchControls, bool compactMetadata) { this.scroll = scroll; this.target = target; this.font = font; this.touchControls = touchControls; this.compactMetadata = compactMetadata; }
			public void AdjustChild(Widget child) => Configure(scroll, target, font, touchControls, compactMetadata);
			public void AdjustChildren() => Configure(scroll, target, font, touchControls, compactMetadata);
		}
	}
}
