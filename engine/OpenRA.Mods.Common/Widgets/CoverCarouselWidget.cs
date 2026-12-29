using System;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets
{
	// Own the pointer for the entire gesture: swiping across a poster must never open its link.
	public sealed class CoverCarouselWidget : Widget
	{
		public int DragThreshold = 8;
		public int ContentWidth;
		public bool ShowScrollIndicator;
		public int Offset { get; private set; }
		int2 start;
		int startOffset;
		bool dragged;
		ButtonWidget pressed;
		double renderedOffset;
		long lastFrame;
		long lastMotion;
		int lastX;
		double velocity;

		public static int ClampOffset(int offset, int viewport, int content)
			=> Math.Clamp(offset, Math.Min(0, viewport - content), 0);

		public void SetContentWidth(int width)
		{
			ContentWidth = Math.Max(0, width);
			Offset = ClampOffset(Offset, Bounds.Width, ContentWidth);
		}

		public void ScrollBy(int delta)
			=> Offset = ClampOffset(Offset + delta, Bounds.Width, ContentWidth);

		public override int2 ChildOrigin => RenderOrigin + new int2((int)Math.Round(renderedOffset), 0);

		public static double EaseOffset(double current, double target, double seconds)
			=> target + (current - target) * Math.Exp(-14 * Math.Clamp(seconds, 0, .1));

		public override void Tick()
		{
			var now = Game.RunTime;
			var elapsed = lastFrame == 0 ? 0 : (now - lastFrame) / 1000d;
			lastFrame = now;
			renderedOffset = HasMouseFocus ? Offset : EaseOffset(renderedOffset, Offset, elapsed);
			renderedOffset = Math.Clamp(renderedOffset, Math.Min(0, Bounds.Width - ContentWidth), 0);
		}
		public override bool EventBoundsContains(int2 location) => RenderBounds.Contains(location);

		public override void DrawOuter()
		{
			if (!IsVisible()) return;
			Game.Renderer.EnableScissor(RenderBounds);
			foreach (var child in Children) child.DrawOuter();
			Game.Renderer.DisableScissor();
			if (ShowScrollIndicator && ContentWidth > Bounds.Width)
			{
				var width = Math.Min(160, Bounds.Width / 4);
				var track = new Rectangle(RenderBounds.X + (Bounds.Width - width) / 2, RenderBounds.Bottom - 4, width, 3);
				WidgetUtils.FillRectWithColor(track, Color.FromArgb(110, 120, 120, 120));
				var thumbWidth = Math.Max(12, width * Bounds.Width / ContentWidth);
				var x = track.X + (int)((width - thumbWidth) * -renderedOffset / (ContentWidth - Bounds.Width));
				WidgetUtils.FillRectWithColor(new Rectangle(x, track.Y, thumbWidth, track.Height), Color.FromArgb(235, 213, 162, 95));
			}
		}

		ButtonWidget CardAt(int2 location)
		{
			if (!RenderBounds.Contains(location)) return null;
			foreach (var grid in Children)
				foreach (var card in grid.Children)
					if (card is ButtonWidget button && button.IsVisible() && !button.IsDisabled() && button.RenderBounds.Contains(location))
						return button;
			return null;
		}

		public override bool HandleMouseInputOuter(MouseInput mi)
			=> (HasMouseFocus || (IsVisible() && EventBoundsContains(mi.Location))) && HandleMouseInput(mi);

		public override bool HandleMouseInput(MouseInput mi)
		{
			if (mi.Event == MouseInputEvent.Scroll)
			{
				var delta = mi.Delta.X != 0 ? mi.Delta.X : mi.Delta.Y;
				ScrollBy(delta * Math.Max(40, Bounds.Height / 3));
				return true;
			}
			if (mi.Event == MouseInputEvent.Cancel) return HasMouseFocus && YieldMouseFocus(mi);
			if (mi.Event == MouseInputEvent.Down)
			{
				if (mi.Button != MouseButton.Left || !TakeMouseFocus(mi)) return false;
				Offset = ClampOffset((int)Math.Round(renderedOffset), Bounds.Width, ContentWidth);
				velocity = 0;
				lastMotion = Game.RunTime;
				lastX = mi.Location.X;
				start = mi.Location;
				startOffset = Offset;
				dragged = false;
				pressed = CardAt(mi.Location);
				return true;
			}
			if (!HasMouseFocus) return false;
			if (mi.Event == MouseInputEvent.Move || mi.Event == MouseInputEvent.Up)
			{
				var movement = mi.Location - start;
				dragged |= Math.Abs(movement.X) > DragThreshold || Math.Abs(movement.Y) > DragThreshold;
				if (dragged)
				{
					Offset = ClampOffset(startOffset + movement.X, Bounds.Width, ContentWidth);
					renderedOffset = Offset;
					var elapsed = Game.RunTime - lastMotion;
					if (elapsed > 0 && mi.Event == MouseInputEvent.Move)
						velocity = Math.Clamp((mi.Location.X - lastX) * 1000d / elapsed, -2400, 2400);
					lastMotion = Game.RunTime;
					lastX = mi.Location.X;
				}
				if (mi.Event == MouseInputEvent.Up)
				{
					var activate = !dragged && pressed != null && pressed == CardAt(mi.Location) ? pressed : null;
					var glide = dragged && Game.RunTime - lastMotion < 120 ? (int)Math.Clamp(velocity * .16, -Bounds.Width / 2d, Bounds.Width / 2d) : 0;
					YieldMouseFocus(mi);
					ScrollBy(glide);
					activate?.OnClick();
				}
				return true;
			}
			return false;
		}

		public override bool YieldMouseFocus(MouseInput mi)
		{
			pressed = null;
			dragged = false;
			return base.YieldMouseFocus(mi);
		}
	}
}
