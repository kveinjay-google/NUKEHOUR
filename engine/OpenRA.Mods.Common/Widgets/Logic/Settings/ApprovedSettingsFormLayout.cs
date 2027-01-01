using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	// Keep the existing controls and bindings, but arrange each preference on a common baseline.
	// Ancestor containers remain intact so visibility and callbacks survive folding/resizing.
	public sealed class ApprovedSettingsFormLayout : ILayout
	{
		readonly ScrollPanelWidget scroll;
		readonly string panel;
		readonly int target;
		readonly int gap;
		readonly string font;
		readonly bool compactColumns;

		public ApprovedSettingsFormLayout(ScrollPanelWidget scroll, string panel, int target, int gap, string font, bool compactColumns = false)
		{
			this.scroll = scroll;
			this.panel = panel;
			this.target = target;
			this.gap = gap;
			this.font = font;
			this.compactColumns = compactColumns;
		}

		public void AdjustChild(Widget child) => AdjustChildren();

		static bool IsControl(Widget widget) => widget is ButtonWidget || widget is SliderWidget || widget is TextFieldWidget;

		List<Widget> Cells(Widget parent, List<Widget> groups)
		{
			var result = new List<Widget>();
			foreach (var child in parent.Children)
			{
				if (panel == "INPUT_PANEL" && child.Id is "MOUSE_CONTROL_DESC_CLASSIC" or "MOUSE_CONTROL_DESC_MODERN")
					continue;

				if (child.Id?.EndsWith("SECTION_HEADER", StringComparison.Ordinal) == true ||
					child.Id?.Contains("SPACER", StringComparison.Ordinal) == true)
				{
					child.Visible = false;
					continue;
				}

				if (!child.IsVisible()) continue;
				if (child.Children.Any(IsControl)) result.Add(child);
				else if (child.Children.Any(c => c is ContainerWidget))
				{
					groups.Add(child);
					result.AddRange(Cells(child, groups));
				}
				else if (child.Children.Any(c => c.IsVisible())) result.Add(child);
			}
			return result;
		}

		public void AdjustChildren()
		{
			var groups = new List<Widget>();
			var cells = Cells(scroll, groups);
			var order = panel switch
			{
				"DISPLAY_PANEL" => new[] { "PLAYER_CONTAINER", "PLAYERCOLOR_CONTAINER", "IOS_MEMORY_MODE_CONTAINER", "BATTLEFIELD_CAMERA_DROPDOWN_CONTAINER", "UI_SCALE_DROPDOWN_CONTAINER", "STATUS_BAR_DROPDOWN_CONTAINER", "TARGET_LINES_DROPDOWN_CONTAINER", "UI_FEEDBACK_CHECKBOX_CONTAINER", "FOG_OVERLAY_CHECKBOX_CONTAINER", "QUICKBAR_ICONS_ONLY_CONTAINER" },
				"AUDIO_PANEL" => new[] { "NO_AUDIO_DEVICE_CONTAINER", "CASH_TICKS_CONTAINER", "MUTE_SOUND_CONTAINER", "SOUND_VOLUME_CONTAINER", "MUTE_BACKGROUND_MUSIC_CONTAINER", "MUSIC_VOLUME_CONTAINER", "VIDEO_VOLUME_CONTAINER", "AUDIO_DEVICE_CONTAINER" },
				"INPUT_PANEL" => new[] { "TOUCH_HANDED_MODE_CONTAINER", "TOUCH_PRODUCTION_LAYOUT_CONTAINER", "TOUCH_PAN_SPEED_CONTAINER", "TOUCH_JOYSTICK_SPEED_CONTAINER", "TOUCH_JOYSTICK_SIZE_CONTAINER", "TOUCH_TRAILS_CONTAINER", "TOUCH_JOYSTICK_AXES_CONTAINER", "TOUCH_PAN_AXES_CONTAINER", "TOUCH_PRODUCTION_CANCEL_CONTAINER", "SCROLLSPEED_SLIDER_CONTAINER", "MOUSE_CONTROL_CONTAINER", "ZOOM_MODIFIER_CONTAINER" },
				_ => Array.Empty<string>()
			};
			cells = order.Select(id => cells.FirstOrDefault(c => c.Id == id)).Where(c => c != null)
				.Concat(cells.Where(c => !order.Contains(c.Id))).ToList();
			var columns = (compactColumns || panel == "INPUT_PANEL" || panel == "DISPLAY_PANEL") && scroll.Bounds.Width >= target * 13 ? 2 : 1;
			var width = Math.Max(1, (scroll.Bounds.Width - gap * (columns + 1) - scroll.ScrollbarWidth) / columns);
			var rows = (cells.Count + columns - 1) / columns;
			var rowGap = panel == "AUDIO_PANEL" && !compactColumns ? Math.Max(gap, Math.Min(target / 2, (scroll.Bounds.Height - rows * target) / Math.Max(1, rows + 1))) : gap;
			if (compactColumns && rows > 0)
			{
				var visibleRows = Math.Min(rows, Math.Max(1, (scroll.Bounds.Height - 2 * gap) / target));
				rowGap = Math.Clamp((scroll.Bounds.Height - 2 * gap - visibleRows * target) / Math.Max(1, visibleRows - 1), 0, gap);
			}
			var y = gap;
			for (var start = 0; start < cells.Count; start += columns)
			{
				var rowHeight = target;
				for (var column = 0; column < columns && start + column < cells.Count; column++)
				{
					var cell = cells[start + column];
					var height = panel == "DISPLAY_PANEL" && columns == 2 && !compactColumns ? LayoutDisplayCell(cell, width) : LayoutCell(cell, width);
					cell.Bounds = new WidgetBounds(gap + column * (width + gap), y, width, height);
					rowHeight = Math.Max(rowHeight, height);
				}
				y += rowHeight + rowGap;
			}
			scroll.ContentHeight = cells.Count == 0 ? 0 : y - rowGap + gap;
			if (panel == "INPUT_PANEL")
				LayoutMouseHelp();

			// Nested cells use scroll-relative coordinates. A viewport-sized parent
			// would be culled by ScrollPanelWidget when scrolling past the first page.
			foreach (var group in groups)
				group.Bounds = new WidgetBounds(0, 0, scroll.Bounds.Width, Math.Max(scroll.Bounds.Height, scroll.ContentHeight));
		}

		// The two help blocks share a slot below the controls. The mouse mode,
		// scroll button and zoom modifier can all change without a layout pass.
		void LayoutMouseHelp()
		{
			var blocks = new[] { scroll.GetOrNull("MOUSE_CONTROL_DESC_CLASSIC"), scroll.GetOrNull("MOUSE_CONTROL_DESC_MODERN") };
			if (!blocks.Any(b => b?.IsVisible() == true))
				return;

			var top = scroll.ContentHeight + gap;
			var width = Math.Max(1, scroll.Bounds.Width - 2 * gap - scroll.ScrollbarWidth);
			var columns = width >= 20 * target ? 2 : 1;
			var columnWidth = (width - (columns - 1) * gap) / columns;
			foreach (var block in blocks.Where(b => b != null))
			{
				var lines = block.Children.OfType<LabelWidget>().GroupBy(label => label.Id switch
				{
					"DESC_ZOOM_MODIFIER" => "DESC_ZOOM",
					"DESC_SCROLL_MIDDLE" => "DESC_SCROLL_RIGHT",
					_ => label.Id
				}).ToArray();
				var rows = (lines.Length + columns - 1) / columns;
				var y = 0;
				for (var row = 0; row < rows; row++)
				{
					var height = target / 2;
					for (var i = row; i < lines.Length; i += rows)
					{
						var x = i / rows * (columnWidth + gap);
						foreach (var label in lines[i])
						{
							label.Font = "Regular";
							label.Align = TextAlign.Left;
							label.AlignIndividualLines = true;
							label.Bounds = new WidgetBounds(x, y, columnWidth, target / 2);
							if (Game.Renderer != null)
							{
								SettingsLogic.BindWrappedSettingsLabel(label);
								label.Bounds.Height = Math.Max(label.Bounds.Height, Game.Renderer.Fonts[label.Font].Measure(label.GetText()).Y);
							}

							height = Math.Max(height, label.Bounds.Height);
						}
					}

					y += height + gap / 2;
				}

				block.Bounds = new WidgetBounds(gap, top, width, y);
				scroll.ContentHeight = Math.Max(scroll.ContentHeight, block.Bounds.Bottom + gap);
			}
		}

		int LayoutDisplayCell(Widget cell, int width)
		{
			var controls = cell.Children.Where(c => c.IsVisible() && IsControl(c)).ToArray();
			var labels = cell.Children.OfType<LabelWidget>().Where(c => c.IsVisible()).ToArray();
			var labelY = 0;
			foreach (var label in labels)
			{
				// The resolution separator belongs between its two fields.
				if (label.Id == "X") continue;
				label.Font = font;
				label.Align = TextAlign.Left;
				label.Bounds = new WidgetBounds(0, labelY, width, target / 2);
				SettingsLogic.BindWrappedSettingsLabel(label);
				var height = Game.Renderer == null ? target / 2 : Game.Renderer.Fonts[font].Measure(label.GetText()).Y;
				label.Bounds.Height = Math.Max(target / 2, height);
				labelY += label.Bounds.Height + gap;
			}

			var controlGap = labels.Any(l => l.Id == "X") ? target / 2 : gap;
			var controlWidth = Math.Max(1, (width - controlGap * (controls.Length - 1)) / Math.Max(1, controls.Length));
			var heightRequired = labelY;
			for (var i = 0; i < controls.Length; i++)
			{
				var control = controls[i];
				control.Bounds = new WidgetBounds(i * (controlWidth + controlGap), labelY, controlWidth, target);
				if (control is CheckboxWidget check)
				{
					check.Font = font;
					check.LabelOnLeft = true;
					check.LabelWidth = check.ToggleSwitch ? Math.Max(1, width - 64) : width - target;
					check.WrapLabel = true;
					check.BoxSize = Math.Max(24, target * 2 / 3);
					if (Game.Renderer != null)
					{
						var rendererFont = Game.Renderer.Fonts[font];
						var wrapped = SettingsLogic.WrapSettingsText(check.GetText(), check.LabelWidth - 8, text => rendererFont.Measure(text).X);
						check.Bounds.Height = Math.Max(target, rendererFont.Measure(wrapped).Y);
					}
				}
				else if (control is ButtonWidget button) { button.Font = font; button.TruncateLabel = true; }
				else if (control is TextFieldWidget text)
					{
						text.Font = font;
						// Match the centered value area of the dropdowns in this column.
						if (text.Id == "PLAYERNAME")
							text.RightMargin = text.LeftMargin + target;
					}
				var preview = control.GetOrNull("COLORBLOCK");
				if (preview != null)
					preview.Bounds = new WidgetBounds(gap, gap,
						Math.Max(1, control.Bounds.Width - target), Math.Max(1, target - gap * 2));
				heightRequired = Math.Max(heightRequired, control.Bounds.Bottom);
			}
			var separator = labels.FirstOrDefault(l => l.Id == "X");
			if (separator != null)
			{
				separator.Font = font;
				separator.Align = TextAlign.Center;
				separator.Bounds = new WidgetBounds(controlWidth, labelY, controlGap, target);
			}

			var colors = cell.GetOrNull<ContainerWidget>("APPROVED_COLOR_SWATCHES");
			if (colors != null && colors.IsVisible())
			{
				colors.Bounds = new WidgetBounds(0, labelY, width, target);
				var swatchGap = Math.Max(2, gap / 2);
				var swatchWidth = Math.Max(1, (width - swatchGap * 8) / 9);
				for (var i = 0; i < colors.Children.Count; i++)
					colors.Children[i].Bounds = new WidgetBounds(i * (swatchWidth + swatchGap), 0, swatchWidth, target);
				heightRequired = Math.Max(heightRequired, colors.Bounds.Bottom);
			}
			return Math.Max(target, heightRequired);
		}

		int LayoutCell(Widget cell, int width)
		{
			var labelWidth = width * 34 / 100;
			var controlX = labelWidth + gap;
			var controls = cell.Children.Where(c => c.IsVisible() && IsControl(c)).ToArray();
			var labels = cell.Children.OfType<LabelWidget>().Where(c => c.IsVisible()).ToArray();
			var sliderControl = controls.OfType<SliderWidget>().FirstOrDefault();
			if (panel == "AUDIO_PANEL" && sliderControl != null && !labels.Any(l => l.Id?.EndsWith("_VALUE", StringComparison.Ordinal) == true))
			{
				var sliderValue = new LabelWidget(Game.ModData)
				{
					Id = "APPROVED_SLIDER_VALUE",
					GetText = () => ((int)Math.Round(sliderControl.GetValue() * 100)).ToStringInvariant() + "%"
				};
				cell.AddChild(sliderValue);
				labels = labels.Append(sliderValue).ToArray();
			}
			var value = labels.FirstOrDefault(l => l.Id?.EndsWith("_VALUE", StringComparison.Ordinal) == true);
			var valueWidth = value == null ? 0 : target + gap * 2;
			var height = target;
			foreach (var label in labels)
			{
				label.Font = font;
				SettingsLogic.BindWrappedSettingsLabel(label);
				label.Align = TextAlign.Left;
				if (label.Id?.EndsWith("_HINT", StringComparison.Ordinal) == true || label.Id?.EndsWith("_DESCRIPTION", StringComparison.Ordinal) == true)
				{
					label.Font = compactColumns ? font : "Regular";
					label.Bounds = new WidgetBounds(0, target + gap / 2, width, target * 2 / 3);
					height = target + gap / 2 + label.Bounds.Height;
				}
				else label.Bounds = label == value ? new WidgetBounds(width - valueWidth, 0, valueWidth, target) :
					new WidgetBounds(0, 0, controls.Length > 0 || cell.GetOrNull("APPROVED_COLOR_SWATCHES") != null ? labelWidth : width, target);
			}
			for (var i = 0; i < controls.Length; i++)
			{
				var control = controls[i];
				if (control is CheckboxWidget check)
				{
					check.LabelOnLeft = true;
					check.LabelWidth = check.ToggleSwitch ? Math.Max(1, width - 64) : compactColumns ? width - target - gap : controlX;
					check.WrapLabel = true;
					check.BoxSize = Math.Max(24, target * 2 / 3);
					check.Font = font;
					check.Bounds = new WidgetBounds(0, i * target, width, target);
					height = Math.Max(height, (i + 1) * target);
				}
				else
				{
					var x = labels.Length == 0 ? 0 : controlX;
					var available = Math.Max(1, width - x - valueWidth);
					var size = Math.Max(1, (available - gap * (controls.Length - 1)) / controls.Length);
					control.Bounds = new WidgetBounds(x + i * (size + gap), 0, size, target);
					if (control is ButtonWidget button) { button.Font = font; button.TruncateLabel = true; }
					if (control is TextFieldWidget text)
					{
						text.Font = font;
						// Match the centered value area of the dropdowns in this column.
						if (text.Id == "PLAYERNAME")
							text.RightMargin = text.LeftMargin + target;
					}
					if (control is SliderWidget slider) slider.UseTouchStepControls = false;
				}
			}
			if (Game.Renderer != null)
			{
				var checkboxY = 0;
				foreach (var check in controls.OfType<CheckboxWidget>())
				{
					var rendererFont = Game.Renderer.Fonts[font];
					var text = SettingsLogic.WrapSettingsText(check.GetText(), check.LabelWidth - 8, value => rendererFont.Measure(value).X);
					check.Bounds.Y = checkboxY;
					check.Bounds.Height = Math.Max(check.Bounds.Height, rendererFont.Measure(text).Y);
					checkboxY += check.Bounds.Height + gap;
					height = Math.Max(height, check.Bounds.Y + check.Bounds.Height);
				}
				foreach (var label in labels)
				{
					if (checkboxY > 0 && label.Bounds.Y > 0)
						label.Bounds.Y = Math.Max(label.Bounds.Y, checkboxY - gap / 2);
					var measuredHeight = Game.Renderer.Fonts[label.Font].Measure(label.GetText()).Y;
					label.Bounds.Height = Math.Max(label.Bounds.Height, measuredHeight);
					height = Math.Max(height, label.Bounds.Bottom);
				}
			}
			var colors = cell.GetOrNull<ContainerWidget>("APPROVED_COLOR_SWATCHES");
			if (colors != null)
			{
				colors.Bounds = new WidgetBounds(controlX, 0, width - controlX, target);
				var swatchGap = compactColumns ? Math.Max(2, gap / 4) : gap;
				var swatchWidth = Math.Max(1, (colors.Bounds.Width - swatchGap * 8) / 9);
				for (var i = 0; i < colors.Children.Count; i++)
				{
					var swatch = colors.Children[i];
					swatch.Bounds = new WidgetBounds(i * (swatchWidth + swatchGap), 0, swatchWidth, target);
					foreach (var child in swatch.Children)
						child.Bounds = new WidgetBounds(5, 5, Math.Max(1, swatchWidth - 10), target - 10);
				}
			}
			return height;
		}
	}
}
