using System;
using OpenRA.Graphics;
using OpenRA.Primitives;

namespace OpenRA
{
	// Keep genuine pointer motion separate from touch and synthetic tooltip refreshes.
	public sealed class MouseEdgeScrollState
	{
		bool hasPosition;
		int2 position;

		public void Reset() => hasPosition = false;

		public void Update(MouseInput input)
		{
			if (input.IsTouch || input.Event == MouseInputEvent.Cancel)
				Reset();
			else if (input.Event is MouseInputEvent.Move or MouseInputEvent.Down or MouseInputEvent.Up)
			{
				position = input.Location;
				hasPosition = true;
			}
		}

		public ScrollDirection Directions(Size resolution, int margin, bool enabled,
			bool focused, bool mouseAllowed, bool modalOpen)
		{
			if (!hasPosition || !enabled || !focused || !mouseAllowed || modalOpen ||
				resolution.Width < 2 || resolution.Height < 2 ||
				position.X < 0 || position.Y < 0 || position.X >= resolution.Width || position.Y >= resolution.Height)
				return ScrollDirection.None;

			margin = Math.Max(1, Math.Min(margin, Math.Min(resolution.Width, resolution.Height) / 2));
			var result = ScrollDirection.None;
			if (position.X < margin)
				result |= ScrollDirection.Left;
			if (position.Y < margin)
				result |= ScrollDirection.Up;
			if (position.X >= resolution.Width - margin)
				result |= ScrollDirection.Right;
			if (position.Y >= resolution.Height - margin)
				result |= ScrollDirection.Down;
			return result;
		}
	}
}
