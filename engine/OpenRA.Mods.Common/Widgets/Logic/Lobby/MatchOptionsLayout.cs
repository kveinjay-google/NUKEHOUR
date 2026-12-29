using System;
using System.Linq;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public static class MatchOptionsLayout
	{
		public static int Category(string id)
		{
			if (id.StartsWith("crate", StringComparison.Ordinal) || id is "oil-income" or "ore-regrowth" or "gems-regrowth")
				return 2;
			if (id.StartsWith("ai-", StringComparison.Ordinal))
				return 3;
			return id switch
			{
				"cash" or "startingcash" or "startingunits" or "gamespeed" or "techlevel" or "peace-time" or "ra2-game-rules" => 0,
				"shortgame" or "explored" or "superweapons" or "superweapon-bans" or "friendlyfire" or "allybuild" or "factundeploy" or "separateteamspawns" or "buildtech" or "production-duration" or "population-player" or "population-total" => 1,
				_ => 4
			};
		}

		public static int RowPitch(int rows, int target, int gap, int availableHeight, int maxRowPitch)
		{
			var minimum = target + gap;
			if (rows < 2 || availableHeight <= 0)
				return minimum;
			return Math.Max(minimum, Math.Min(Math.Max(minimum, maxRowPitch), (availableHeight - target) / (rows - 1)));
		}

		// The separators share the content's scroll offset and clipping. Reuse
		// one non-interactive child until the option rows are rebuilt.
		sealed class RowDividers : Widget
		{
			public int Count, Pitch, Offset;

			public override void Draw()
			{
				var r = RenderBounds;
				for (var i = 1; i < Count; i++)
					WidgetUtils.FillRectWithColor(new Rectangle(r.X, r.Y + i * Pitch - Offset, r.Width, 1),
						Color.FromArgb(255, 52, 80, 96));
			}
		}

		public static int LayoutControls(Widget options, int width, int target, int gap, int availableHeight = 0, int maxRowPitch = 0, bool soviet = false)
		{
			var controls = options.Children.SelectMany(row => row.Children.Where(c =>
				c is CheckboxWidget or DropDownButtonWidget && c.IsVisible()).Select(c => (Row: row, Control: c))).ToArray();
			var cellWidth = Math.Max(1, (width - gap * 2) / 2);
			var cellHeight = target;
			var rows = (controls.Length + 1) / 2;
			var rowPitch = RowPitch(rows, target, gap, availableHeight, maxRowPitch);
			var top = rows == 1 ? Math.Max(0, (availableHeight - target) / 2) : 0;
			var labelWidth = Math.Min(cellWidth / 3, target * 3);
			if (soviet)
				labelWidth = Math.Min(cellWidth * 42 / 100, target * 5);
			var controlWidth = Math.Min(cellWidth - labelWidth - gap, target * 5);
			for (var i = 0; i < controls.Length; i++)
			{
				var (row, control) = controls[i];
				var x = i % 2 * (cellWidth + gap * 2);
				if (i % 2 == 1 && !soviet)
					x += Math.Min(gap * 2, Math.Max(0, cellWidth - labelWidth - gap - controlWidth));
				var y = top + i / 2 * rowPitch;
				control.Bounds = new WidgetBounds(x + labelWidth + gap, y, Math.Max(1, controlWidth), target);
				if (control is CheckboxWidget checkbox)
				{
					control.Bounds = new WidgetBounds(x, y, Math.Min(cellWidth, labelWidth + gap + 64), target);
					if (soviet)
					{
						control.Bounds.Width = Math.Min(cellWidth, labelWidth + gap + controlWidth);
						checkbox.WrapLabel = true;
					}

					checkbox.ToggleSwitch = true;
					checkbox.LabelOnLeft = true;
					checkbox.LabelWidth = Math.Max(1, control.Bounds.Width - 64);
				}
				var label = row.GetOrNull<LabelWidget>(control.Id + "_DESC");
				if (label != null)
					label.Bounds = new WidgetBounds(x, y, labelWidth, target);
			}
			var height = rows == 0 ? 0 : top + (rows - 1) * rowPitch + cellHeight;
			foreach (var row in options.Children)
				row.Bounds = new WidgetBounds(0, 0, width, height);
			if (soviet && options.Children.Count > 0)
			{
				// Rows may still be the templates used by the next tab. Never modify their child lists.
				var lines = options.GetOrNull<RowDividers>("MATCH_ROW_DIVIDERS");
				if (lines == null)
				{
					lines = new RowDividers { Id = "MATCH_ROW_DIVIDERS", IgnoreMouseOver = true };
					options.AddChild(lines);
				}

				lines.Bounds = new WidgetBounds(0, 0, width, height);
				lines.Count = rows;
				lines.Pitch = rowPitch;
				lines.Offset = (rowPitch - target) / 2;
			}

			return height;
		}
	}
}
