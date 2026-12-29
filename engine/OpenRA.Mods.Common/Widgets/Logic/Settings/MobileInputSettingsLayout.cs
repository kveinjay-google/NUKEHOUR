using System;
using System.Linq;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	// Reflow existing controls: bindings and platform visibility remain unchanged.
	public static class MobileInputSettingsLayout
	{
		static readonly string[][] Rows =
		{
			new[] { "TOUCH_PAN_SPEED_CONTAINER", "TOUCH_JOYSTICK_SPEED_CONTAINER", "TOUCH_JOYSTICK_SIZE_CONTAINER" },
			new[] { "TOUCH_PAN_AXES_CONTAINER", "TOUCH_JOYSTICK_AXES_CONTAINER", "TOUCH_PRODUCTION_LAYOUT_CONTAINER" },
			new[] { "TOUCH_TRAILS_CONTAINER", "TOUCH_PRODUCTION_CANCEL_CONTAINER" },
			new[] { "TOUCH_HANDED_MODE_CONTAINER" }
		};

		public static void Apply(ScrollPanelWidget scroll, IosSettingsLayout layout)
		{
			var gap = layout.Scale(8);
			var width = Math.Max(1, scroll.Bounds.Width - 2 * gap);
			var column = Math.Max(1, (width - 2 * gap) / 3);
			var target = layout.MinimumTarget;
			var y = scroll.TopBottomSpacing;
			var header = scroll.GetOrNull("INPUT_SECTION_HEADER");
			if (header != null) header.IsVisible = () => false;
			foreach (var row in Rows)
			{
				if (!row.Any(id => scroll.GetOrNull(id)?.IsVisible() == true)) continue;
				var rowHeight = target;
				for (var i = 0; i < row.Length; i++)
				{
					var cell = scroll.GetOrNull(row[i]);
					if (cell == null || !cell.IsVisible()) continue;
					var checks = cell.Children.OfType<CheckboxWidget>().ToArray();
					var height = Math.Max(target, checks.Length * target);
					var cellWidth = row[i] is "TOUCH_PRODUCTION_CANCEL_CONTAINER" or "TOUCH_HANDED_MODE_CONTAINER" ? 2 * column + gap : column;
					cell.Bounds = new WidgetBounds(gap + i * (column + gap), y, cellWidth, height);
					rowHeight = Math.Max(rowHeight, height);
					var labelWidth = Math.Min(layout.Scale(112), column * 40 / 100);
					foreach (var child in cell.Children)
					{
						if (child is CheckboxWidget check)
						{
							check.Font = "IosTouchLabel";
							var caption = check.Id switch { "TOUCH_PAN_INVERT_X" => "pan-x", "TOUCH_PAN_INVERT_Y" => "pan-y", "TOUCH_JOYSTICK_INVERT_X" => "joystick-x", "TOUCH_JOYSTICK_INVERT_Y" => "joystick-y", _ => null };
							if (caption != null) check.GetText = () => FluentProvider.GetMessage("touch-grid-" + caption);
							check.Bounds = new WidgetBounds(0, Array.IndexOf(checks, check) * target, cellWidth, target);
						}
						else if (child is LabelWidget label)
						{
							label.Font = "IosTouchLabel"; label.WordWrap = true;
							var caption = label.Id switch { "TOUCH_PAN_SPEED_LABEL" => "pan-speed", "TOUCH_JOYSTICK_SPEED_LABEL" => "joystick-speed", "TOUCH_JOYSTICK_SIZE_LABEL" => "size", "TOUCH_PRODUCTION_LAYOUT_LABEL" => "production", _ => null };
							if (caption != null) label.GetText = () => FluentProvider.GetMessage("touch-grid-" + caption);
							if (child.Id?.EndsWith("_DESCRIPTION", StringComparison.Ordinal) == true)
							{
								label.Bounds = new WidgetBounds(0, target, cellWidth, layout.Scale(24));
								cell.Bounds.Height = target + layout.Scale(24);
								rowHeight = Math.Max(rowHeight, cell.Bounds.Height);
							}
							else if (child.Id?.EndsWith("_VALUE", StringComparison.Ordinal) == true)
								label.IsVisible = () => false;
							else label.Bounds = new WidgetBounds(0, 0, labelWidth, target);
						}
						else
						{
							child.Bounds = new WidgetBounds(labelWidth + gap, 0, Math.Max(1, cellWidth - labelWidth - gap), target);
							if (child is ButtonWidget button)
							{
								button.Font = "IosTouchLabel";
								if (button.Id == "TOUCH_JOYSTICK_SIZE_DROPDOWN") button.GetText = () => InputSettingsLogic.SelectedIosVirtualJoystickSize(Game.Settings.Game) + " pt";
								if (button.Id == "TOUCH_PRODUCTION_LAYOUT_DROPDOWN") button.GetText = () => FluentProvider.GetMessage("touch-grid-mode-" + Game.Settings.Game.IosProductionPaletteMode);
							}
						}
					}
				}
				y += rowHeight + gap;
			}
			// Preserve any additional visible platform controls below the touch grid.
			foreach (var item in scroll.Children.Where(c => c != header && !Rows.Any(r => r.Contains(c.Id))))
			{
				if (!item.IsVisible()) continue;
				item.Bounds = new WidgetBounds(gap, y, width, Math.Max(target, item.Bounds.Height));
				y += item.Bounds.Height + gap;
			}
			scroll.ContentHeight = y;
			scroll.Layout = new InputGrid(scroll, layout);
		}

		sealed class InputGrid : ILayout
		{
			readonly ScrollPanelWidget scroll;
			readonly IosSettingsLayout layout;
			public InputGrid(ScrollPanelWidget scroll, IosSettingsLayout layout) { this.scroll = scroll; this.layout = layout; }
			public void AdjustChild(Widget child) => Apply(scroll, layout);
			public void AdjustChildren() => Apply(scroll, layout);
		}
	}
}
