using System;

namespace OpenRA.Server
{
	// Tracks canonical synthetic packets, never rewrites an already emitted frame.
	public sealed class ReconnectStreamState
	{
		public int LastFrame { get; private set; }
		public int ActivationFrame { get; set; } = int.MaxValue;

		public ReconnectStreamState(int lastFrame)
		{
			if (lastFrame < 0 || lastFrame == int.MaxValue)
				throw new ArgumentOutOfRangeException(nameof(lastFrame));

			LastFrame = lastFrame;
		}

		public int[] FillThrough(int frame)
		{
			var end = Math.Min(frame, ActivationFrame - 1);
			if (end <= LastFrame)
				return Array.Empty<int>();

			if ((long)end - LastFrame > 1024)
				throw new InvalidOperationException("Reconnect stream exceeds frame window");

			var frames = new int[end - LastFrame];
			for (var i = 0; i < frames.Length; i++)
				frames[i] = ++LastFrame;

			return frames;
		}
	}
}
