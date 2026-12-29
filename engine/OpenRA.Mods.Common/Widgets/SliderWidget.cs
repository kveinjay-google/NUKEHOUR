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
using OpenRA.Graphics;
using OpenRA.Primitives;
using OpenRA.Widgets;
using TouchPolicy = OpenRA.Mods.Common.Widgets.Logic.IosTouchWidgetPolicy;
using TouchStepperSegment = OpenRA.Mods.Common.Widgets.Logic.TouchStepperSegment;

namespace OpenRA.Mods.Common.Widgets
{
	public class SliderWidget : InputWidget
	{
		public event Action<float> OnChange = _ => { };
		public int Ticks = 0;
		public int TrackHeight = 5;
		public int ThumbWidth;
		public int ThumbHeight;
		public string Thumb = "slider-thumb";
		public string Track = "slider-track";
		public string FillTrack;
		public int FillInset;
		public bool DirectTouch;
		public string TouchBackground = "button";
		public float MinimumValue = 0;
		public float MaximumValue = 1;
		public float Value = 0;
		public Func<float> GetValue;
		public bool UseTouchStepControls = false;
		public bool ShowMultiplier;
		public float TouchStep = 0.1f;
		public string TouchFont;

		protected bool isMoving = false;
		int grabOffset;
		int lastDragX;
		TouchStepperSegment? touchPressedSegment;
		readonly TouchScrollHandoff touchScrollHandoff = new();

		public SliderWidget()
		{
			GetValue = () => Value;
		}

		public SliderWidget(SliderWidget other)
			: base(other)
		{
			OnChange = other.OnChange;
			Ticks = other.Ticks;
			MinimumValue = other.MinimumValue;
			MaximumValue = other.MaximumValue;
			Value = other.Value;
			TrackHeight = other.TrackHeight;
			ThumbWidth = other.ThumbWidth;
			ThumbHeight = other.ThumbHeight;
			Thumb = other.Thumb;
			Track = other.Track;
			FillTrack = other.FillTrack;
			FillInset = other.FillInset;
			DirectTouch = other.DirectTouch;
			TouchBackground = other.TouchBackground;
			GetValue = other.GetValue;
			UseTouchStepControls = other.UseTouchStepControls;
			TouchStep = other.TouchStep;
			ShowMultiplier = other.ShowMultiplier;
			TouchFont = other.TouchFont;
		}

		public void UpdateValue(float newValue)
		{
			var oldValue = Value;
			Value = newValue.Clamp(MinimumValue, MaximumValue);
			if (oldValue != Value)
				OnChange(Value);
		}

		public override bool HandleMouseInput(MouseInput mi)
		{
			if (DirectTouch && isMoving && (mi.Event == MouseInputEvent.Cancel || IsDisabled()))
				return YieldMouseFocus(mi);

			if (mi.Button != MouseButton.Left) return false;
			if (IsDisabled()) return false;
			if (UseTouchStepControls)
			{
				if (mi.Event == MouseInputEvent.Down)
				{
					touchScrollHandoff.Begin(this, mi);
					if (!TakeMouseFocus(mi))
					{
						touchScrollHandoff.Cancel();
						return false;
					}

					touchPressedSegment = TouchPolicy.StepperSegmentAt(
						mi.Location.X - RenderBounds.X, RenderBounds.Width);
					return true;
				}

				if (!HasMouseFocus)
					return false;

				if (mi.Event == MouseInputEvent.Move && touchScrollHandoff.TryTake(mi))
					return true;

				if (mi.Event == MouseInputEvent.Up)
				{
					if (touchScrollHandoff.TryTake(mi, true))
						return true;

					touchScrollHandoff.Cancel();
					var releaseSegment = TouchPolicy.StepperSegmentAt(
						mi.Location.X - RenderBounds.X, RenderBounds.Width);
					if (RenderBounds.Contains(mi.Location) && releaseSegment == touchPressedSegment)
						UpdateValue(TouchPolicy.StepValue(
							GetValue(), MinimumValue, MaximumValue, TouchStep, releaseSegment));

					touchPressedSegment = null;
					YieldMouseFocus(mi);
				}

				return true;
			}

			if (DirectTouch)
				return HandleDirectTouch(mi);

			if (mi.Event == MouseInputEvent.Down && !TakeMouseFocus(mi)) return false;
			if (!HasMouseFocus) return false;

			switch (mi.Event)
			{
				case MouseInputEvent.Up:
					isMoving = false;
					YieldMouseFocus(mi);
					break;

				case MouseInputEvent.Down:
					isMoving = true;
					/* TODO: handle snapping to ticks properly again */
					/* TODO: handle nudge via clicking outside the thumb */
					UpdateValue(ValueFromPx(mi.Location.X - RenderBounds.Left));
					break;

				case MouseInputEvent.Move:
					if (isMoving)
						UpdateValue(ValueFromPx(mi.Location.X - RenderBounds.Left));
					break;
			}

			return ThumbRect.Contains(mi.Location);
		}

		bool HandleDirectTouch(MouseInput mi)
		{
			var x = mi.Location.X - RenderBounds.Left;
			if (mi.Event == MouseInputEvent.Down)
			{
				if (!TakeMouseFocus(mi))
					return false;

				isMoving = true;
				lastDragX = x;
				// A wide thumb must stay under the finger without jumping on contact.
				var thumb = ThumbRect;
				var grabbed = mi.Location.X >= thumb.Left && mi.Location.X < thumb.Right;
				grabOffset = grabbed ? x - PxFromValue(Value) : 0;
				if (!grabbed)
					UpdateValue(ValueFromPx(x));
				return true;
			}

			if (!isMoving || !HasMouseFocus || mi.Event is not (MouseInputEvent.Move or MouseInputEvent.Up))
				return false;

			if (x != lastDragX)
			{
				lastDragX = x;
				UpdateValue(ValueFromPx(x - grabOffset));
			}

			if (mi.Event == MouseInputEvent.Up)
				YieldMouseFocus(mi);
			return true;
		}

		public override bool YieldMouseFocus(MouseInput mi)
		{
			isMoving = false;
			touchScrollHandoff.OwnerYielded();
			touchPressedSegment = null;
			return base.YieldMouseFocus(mi);
		}

		protected virtual float ValueFromPx(int x)
		{
			return MinimumValue + (MaximumValue - MinimumValue) * (x - 0.5f * RenderBounds.Height) / (RenderBounds.Width - RenderBounds.Height);
		}

		protected virtual int PxFromValue(float x)
		{
			return (int)(0.5f * RenderBounds.Height + (RenderBounds.Width - RenderBounds.Height) * (x - MinimumValue) / (MaximumValue - MinimumValue));
		}

		public override Widget Clone() { return new SliderWidget(this); }

		Rectangle ThumbRect
		{
			get
			{
				var thumbPos = PxFromValue(Value);
				var rb = RenderBounds;
				var width = ThumbWidth > 0 ? Math.Min(ThumbWidth, rb.Width) : rb.Height;
				var height = ThumbHeight > 0 ? Math.Min(ThumbHeight, rb.Height) : rb.Height;
				var origin = (int)(rb.X + thumbPos - width / 2f);
				return new Rectangle(origin, rb.Y + (rb.Height - height) / 2, width, height);
			}
		}

		public override void Draw()
		{
			if (!IsVisible())
				return;

			UpdateValue(GetValue());
			if (UseTouchStepControls)
			{
				var touchBounds = RenderBounds;
				var font = Game.Renderer.Fonts[TouchFont ?? ChromeMetrics.Get<string>("ButtonFont")];
				var disabled = IsDisabled();
				var color = ChromeMetrics.Get<Color>(disabled ? "ButtonTextColorDisabled" : "ButtonTextColor");
				for (var i = 0; i < 3; i++)
				{
					var segment = (TouchStepperSegment)i;
					var bounds = TouchPolicy.StepperSegmentBounds(touchBounds, segment);
					var hover = Ui.MouseOverWidget == this && bounds.Contains(Viewport.LastMousePos);
					var pressed = HasMouseFocus && touchPressedSegment == segment && hover;
					ButtonWidget.DrawBackground(TouchBackground, bounds, disabled, pressed, hover, false);

					var text = segment switch
					{
						TouchStepperSegment.Decrement => "−",
						TouchStepperSegment.Increment => "+",
						_ when ShowMultiplier => GetValue().ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "×",
						_ => TouchPolicy.FormatStepperValue(GetValue(), MinimumValue, MaximumValue)
					};
					var textSize = font.Measure(text);
					var position = new float2(
						bounds.X + (bounds.Width - textSize.X) / 2,
						bounds.Y + (bounds.Height - textSize.Y - font.TopOffset) / 2);
					font.DrawText(text, position, color);
				}

				return;
			}

			var tr = ThumbRect;
			var rb = RenderBounds;
			var trackWidth = rb.Width - rb.Height;
			var trackOrigin = rb.X + rb.Height / 2;
			var trackRect = new Rectangle(trackOrigin - 1, rb.Y + (rb.Height - TrackHeight) / 2, trackWidth + 2, TrackHeight);

			// Tickmarks
			var tick = ChromeProvider.GetImage("slider", "tick");
			for (var i = 0; i < Ticks; i++)
			{
				var tickPos = new float2(
					trackOrigin + i * (trackRect.Width - (int)tick.Size.X) / (Ticks - 1) - tick.Size.X / 2,
					trackRect.Bottom);

				WidgetUtils.DrawSprite(tick, tickPos);
			}

			// Track
			WidgetUtils.DrawPanel(Track, trackRect);
			if (!string.IsNullOrEmpty(FillTrack))
			{
				var inset = Math.Clamp(FillInset, 0, Math.Max(0, (Math.Min(trackRect.Height, trackRect.Width) - 1) / 2));
				var start = trackRect.X + inset;
				var fillWidth = Math.Clamp(tr.X + tr.Width / 2 - start, 0, Math.Max(0, trackRect.Width - 2 * inset));
				if (fillWidth > 0)
					WidgetUtils.DrawPanel(FillTrack, new Rectangle(start, trackRect.Y + inset, fillWidth, trackRect.Height - 2 * inset));
			}

			// Thumb
			var thumbHover = Ui.MouseOverWidget == this && tr.Contains(Viewport.LastMousePos);
			if (DirectTouch && Thumb == "soviet-console-primary" && !IsDisabled())
			{
				var knob = ChromeProvider.TryGetImage("ios-touch-joystick-soviets", isMoving || thumbHover ? "thumb-active" : "thumb");
				if (knob != null && knob != ChromeProvider.MissingArtSprite)
				{
					WidgetUtils.DrawSprite(knob, new int2(tr.X, tr.Y), new int2(tr.Width, tr.Height));
					return;
				}
			}

			ButtonWidget.DrawBackground(Thumb, tr, IsDisabled(), isMoving, thumbHover, false);
		}
	}
}
