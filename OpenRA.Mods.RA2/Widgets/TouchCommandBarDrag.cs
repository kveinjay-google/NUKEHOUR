using System;
using OpenRA.Primitives;

namespace OpenRA.Mods.RA2.Widgets
{
	public enum TouchCommandBarRelease { None, Tap, Edit, Drag }

	// Uses the game monotonic clock, independent of release-only widget gestures.
	public sealed class TouchCommandBarDrag
	{
		const int HoldMilliseconds = 450;
		int2 start;
		long started;
		int deadzone;
		bool rejected;
		public bool Active { get; private set; }
		public bool Dragging { get; private set; }
		public int2 Delta { get; private set; }

		public void Begin(int2 position, long now, int movementTolerance)
		{
			start = position;
			started = now;
			deadzone = Math.Max(1, movementTolerance);
			Active = true;
			Dragging = rejected = false;
			Delta = int2.Zero;
		}

		public void Move(int2 position, long now)
		{
			if (!Active || rejected) return;
			var delta = position - start;
			var moved = Math.Abs((long)delta.X) > deadzone || Math.Abs((long)delta.Y) > deadzone;
			if (!Dragging && moved && now - started < HoldMilliseconds)
			{
				rejected = true;
				return;
			}
			if (moved && now - started >= HoldMilliseconds) Dragging = true;
			if (Dragging) Delta = delta;
		}

		public TouchCommandBarRelease End(int2 position, long now)
		{
			if (!Active) return TouchCommandBarRelease.None;
			Move(position, now);
			var result = rejected ? TouchCommandBarRelease.None : Dragging ? TouchCommandBarRelease.Drag :
				now - started >= HoldMilliseconds ? TouchCommandBarRelease.Edit : TouchCommandBarRelease.Tap;
			Cancel();
			return result;
		}

		public void Cancel()
		{
			Active = Dragging = false;
			Delta = int2.Zero;
		}
	}

	public static class TouchCommandBarPosition
	{
		public const int Scale = 10000;

		public static int2 Clamp(int2 position, Size size, Rectangle available) => new(
			Math.Clamp(position.X, available.Left, Math.Max(available.Left, available.Right - size.Width)),
			Math.Clamp(position.Y, available.Top, Math.Max(available.Top, available.Bottom - size.Height)));

		public static int2 Normalize(int2 position, Size size, Rectangle available)
		{
			var bounded = Clamp(position, size, available);
			return new int2(
				NormalizeAxis(bounded.X - available.Left, available.Width - size.Width),
				NormalizeAxis(bounded.Y - available.Top, available.Height - size.Height));
		}

		static int NormalizeAxis(int value, int travel) => travel <= 0 ? 0 : (int)Math.Round(value * (double)Scale / travel);

		public static int2 Restore(int2 normalized, Size size, Rectangle available) => new(
			available.Left + (int)Math.Round(Math.Clamp(normalized.X, 0, Scale) * (double)Math.Max(0, available.Width - size.Width) / Scale),
			available.Top + (int)Math.Round(Math.Clamp(normalized.Y, 0, Scale) * (double)Math.Max(0, available.Height - size.Height) / Scale));
	}
}
