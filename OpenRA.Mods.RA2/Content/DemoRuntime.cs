using System;

namespace OpenRA.Mods.RA2.Content
{
	public enum DemoRuntimeState { Running, Paused, Stopped }

	// A synchronous, offline session. Presentation owns its own frame timer and audio.
	public sealed class DemoRuntime : IDisposable
	{
		double destinationX;
		double destinationY;
		bool manualPause;
		bool background;
		readonly double speed;
		public double Width { get; }
		public double Height { get; }
		public double X { get; private set; }
		public double Y { get; private set; }
		public double TargetX { get; }
		public double TargetY { get; }
		public double TargetRadius { get; }
		public bool IsComplete { get; private set; }
		public DemoRuntimeState State { get; private set; } = DemoRuntimeState.Running;

		internal DemoRuntime(double[] map)
		{
			Width = map[0]; Height = map[1]; X = map[2]; Y = map[3]; TargetX = map[4]; TargetY = map[5]; TargetRadius = map[6]; speed = map[7];
			destinationX = X; destinationY = Y;
		}

		public void MoveTo(double x, double y)
		{
			if (State != DemoRuntimeState.Running || IsComplete || !double.IsFinite(x) || !double.IsFinite(y)) return;
			destinationX = Math.Clamp(x, 0, Width); destinationY = Math.Clamp(y, 0, Height);
		}

		public void Tick(double seconds)
		{
			if (State != DemoRuntimeState.Running || IsComplete || !double.IsFinite(seconds) || seconds <= 0) return;
			var dx = destinationX - X; var dy = destinationY - Y;
			var distance = Math.Sqrt(dx * dx + dy * dy);
			if (distance > 0)
			{
				var fraction = Math.Min(1, speed * Math.Min(seconds, 0.25) / distance);
				X += dx * fraction; Y += dy * fraction;
			}
			dx = TargetX - X; dy = TargetY - Y;
			IsComplete = dx * dx + dy * dy <= TargetRadius * TargetRadius;
		}

		void RefreshState() { if (State != DemoRuntimeState.Stopped) State = manualPause || background ? DemoRuntimeState.Paused : DemoRuntimeState.Running; }
		public void Pause() { manualPause = true; RefreshState(); }
		public void Resume() { manualPause = false; RefreshState(); }
		public void Background() { background = true; RefreshState(); }
		public void Foreground() { background = false; RefreshState(); }
		public void Stop() { State = DemoRuntimeState.Stopped; }
		public void Dispose() { Stop(); }
	}
}
