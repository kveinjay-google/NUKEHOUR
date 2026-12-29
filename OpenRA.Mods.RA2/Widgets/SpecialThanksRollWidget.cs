using System;
using System.Linq;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Widgets
{
	// Plain supporter names with touch/mouse drag and slow automatic movement.
	public sealed class SpecialThanksRollWidget : Widget
	{
		long lastAdvance = -1;
		long resumeAfter;
		int dragStartY;
		double dragStartOffset;
		double scrollOffset;
		int previousHeight;
		bool dragging;
		public SpecialThanksRollWidget() { }
		SpecialThanksRollWidget(SpecialThanksRollWidget other) : base(other) { }
		public override Widget Clone() => new SpecialThanksRollWidget(this);

		public override void DrawOuter()
		{
			if (!IsVisible()) return;
			var labels = Children.OfType<LabelWidget>().ToArray();
			if (labels.Length == 0 || Bounds.Width <= 0 || Bounds.Height <= 0) return;
			var font = Game.Renderer.Fonts[labels[0].Font];
			var names = labels.Select(l => l.GetText()).Where(s => !string.IsNullOrEmpty(s)).Distinct().ToArray();
			var columns = Bounds.Width >= 1400 ? 5 : Bounds.Width >= 800 ? 4 : Bounds.Width >= 540 ? 3 : 2;
			var rows = (names.Length + columns - 1) / columns;
			var cellWidth = Bounds.Width / columns;
			var rowHeight = SupporterRollMetrics.RowHeight(Bounds.Height);
			if (previousHeight != Bounds.Height)
			{
				scrollOffset = SupporterRollMetrics.ResizeOffset(scrollOffset, previousHeight, Bounds.Height, rows);
				previousHeight = Bounds.Height;
			}
			var now = Game.RunTime;
			if (lastAdvance < 0)
				lastAdvance = now;
			var elapsed = Math.Min(100, Math.Max(0, now - lastAdvance));
			lastAdvance = now;
			if (!dragging && now >= resumeAfter)
				scrollOffset = SupporterRollMetrics.Advance(scrollOffset, rows, Bounds.Height, elapsed / 1000d);
			Game.Renderer.EnableScissor(RenderBounds);
			try
			{
				for (var row = 0; row < SupporterRollMetrics.RepeatedRowCount(rows); row++)
				{
					var y = row * rowHeight - scrollOffset;
					if (y + rowHeight <= 0 || y >= Bounds.Height) continue;
					for (var column = 0; column < columns; column++)
					{
						var index = row % rows * columns + column;
						if (index >= names.Length) continue;
						SupporterNameText.Draw(names[index], font,
							new Rectangle(RenderOrigin.X + column * cellWidth + 8,
								RenderOrigin.Y + (int)Math.Round(y), cellWidth - 16, (int)Math.Round(rowHeight)), labels[0].TextColor);
					}
				}
			}
			finally { Game.Renderer.DisableScissor(); }
		}

		public override bool HandleMouseInput(MouseInput mi)
		{
			var names = Children.OfType<LabelWidget>().Select(l => l.GetText())
				.Where(s => !string.IsNullOrEmpty(s)).Distinct().Count();
			var columns = Bounds.Width >= 1400 ? 5 : Bounds.Width >= 800 ? 4 : Bounds.Width >= 540 ? 3 : 2;
			names = (names + columns - 1) / columns;
			if (mi.Event == MouseInputEvent.Scroll)
			{
				scrollOffset = Math.Clamp(scrollOffset - mi.Delta.Y * 24, 0, SupporterRollMetrics.CycleHeight(names, Bounds.Height));
				resumeAfter = Game.RunTime + 8000;
				return true;
			}

			if (mi.Event == MouseInputEvent.Down && mi.Button == MouseButton.Left)
			{
				if (!TakeMouseFocus(mi))
					return false;
				dragging = true;
				dragStartY = mi.Location.Y;
				dragStartOffset = scrollOffset;
				return true;
			}

			if (!HasMouseFocus)
				return false;

			if (mi.Event == MouseInputEvent.Move && dragging)
			{
				scrollOffset = Math.Clamp(dragStartOffset + dragStartY - mi.Location.Y,
					0, SupporterRollMetrics.CycleHeight(names, Bounds.Height));
				return true;
			}

			if (mi.Event == MouseInputEvent.Up || mi.Event == MouseInputEvent.Cancel)
			{
				dragging = false;
				resumeAfter = Game.RunTime + 8000;
				return YieldMouseFocus(mi);
			}

			return true;
		}

		public override bool YieldMouseFocus(MouseInput mi)
		{
			dragging = false;
			return base.YieldMouseFocus(mi);
		}
	}
}
