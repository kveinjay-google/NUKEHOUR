using System;
using System.Collections.Generic;
using OpenRA.Primitives;
using OpenRA.Graphics;

namespace OpenRA
{
	// Raw touch visualization only: never dispatches or consumes gameplay input.
	public sealed class TouchTrailOverlay
	{
		public const int Lifetime = 1000;
		public const int MaxTouches = 10;
		public const int MaxPoints = 64;
		public static readonly TouchTrailOverlay Current = new();
		public sealed class Trail
		{
			public bool Active = true;
			public long Released;
			public long Started;
			public int2 Origin;
			public int ColorIndex;
			public int2 Position;
			public readonly List<(int2 Position, long Time)> Points = new();
		}

		readonly Dictionary<long, Trail> trails = new();
		public IReadOnlyDictionary<long, Trail> Trails => trails;
		readonly List<long> expired = new();
		int nextColor;
		static readonly Color[] Palette = {
			Color.FromArgb(55, 215, 255), Color.FromArgb(255, 200, 65),
			Color.FromArgb(240, 105, 225), Color.FromArgb(100, 255, 170),
		};
		public void Clear() { trails.Clear(); nextColor = 0; }

		public void Begin(long id, int2 position, long time)
		{
			Prune(time);
			if (!trails.ContainsKey(id) && trails.Count >= MaxTouches)
			{
				long? released = null;
				foreach (var item in trails)
					if (!item.Value.Active) { released = item.Key; break; }
				if (!released.HasValue)
					return;
				trails.Remove(released.Value);
			}

			trails[id] = new Trail { Started = time, Origin = position, ColorIndex = nextColor };
			nextColor = (nextColor + 1) % Palette.Length;
			Move(id, position, time);
		}

		public void Move(long id, int2 position, long time)
		{
			if (!trails.TryGetValue(id, out var trail) || !trail.Active)
				return;
			trail.Position = position;
			if (trail.Points.Count > 0 && trail.Points[^1].Position == position)
				return;
			if (trail.Points.Count >= MaxPoints)
				trail.Points.RemoveAt(0);
			trail.Points.Add((position, time));
		}

		public void End(long id, int2 position, long time)
		{
			Move(id, position, time);
			if (trails.TryGetValue(id, out var trail))
			{
				trail.Active = false;
				trail.Released = time;
			}
		}

		public void Prune(long time)
		{
			expired.Clear();
			foreach (var item in trails)
			{
				item.Value.Points.RemoveAll(p => time - p.Time >= Lifetime);
				if (!item.Value.Active && time - item.Value.Released >= Lifetime)
					expired.Add(item.Key);
			}
			foreach (var id in expired)
				trails.Remove(id);
		}

		static Color Fade(Color color, float opacity) => Color.FromArgb(
			(int)(255 * Math.Clamp(opacity, 0f, 1f)), color.R, color.G, color.B);

		// A small fixed mesh per ring: no textures, particles, or render-target allocations.
		static void Ring(RgbaColorRenderer renderer, float3 center, float radius, float width, Color color)
		{
			for (var i = 0; i < 48; i++)
			{
				var a = i * MathF.PI / 24;
				var b = (i + 1) * MathF.PI / 24;
				renderer.DrawLine(center + new float3(MathF.Cos(a) * radius, MathF.Sin(a) * radius, 0),
					center + new float3(MathF.Cos(b) * radius, MathF.Sin(b) * radius, 0), width, color);
			}
		}

		public void Draw()
		{
			if (!Game.Settings.Game.ShowTouchTrails) { Clear(); return; }
			var now = Game.RunTime;
			Prune(now);
			var renderer = Game.Renderer.RgbaColorRenderer;
			foreach (var trail in trails.Values)
			{
				var tint = Palette[trail.ColorIndex];
				for (var i = 1; i < trail.Points.Count; i++)
				{
					var a = trail.Points[i - 1];
					var b = trail.Points[i];
					var start = new float3(a.Position.X, a.Position.Y, 0);
					var end = new float3(b.Position.X, b.Position.Y, 0);
					var alphaA = 1f - (now - a.Time) / (float)Lifetime;
					var alphaB = 1f - (now - b.Time) / (float)Lifetime;
					// Dark edging remains readable on snow; the bright core survives video downscaling.
					renderer.DrawLine(start, end, 12, Fade(Color.Black, alphaA * .5f), Fade(Color.Black, alphaB * .5f));
					renderer.DrawLine(start, end, 9, Fade(tint, alphaA * .3f), Fade(tint, alphaB * .3f));
					renderer.DrawLine(start, end, 5, Fade(tint, alphaA * .95f), Fade(tint, alphaB * .95f));
					renderer.DrawLine(start, end, 2, Fade(Color.White, alphaA * .85f), Fade(Color.White, alphaB * .85f));
				}

				var opacity = trail.Active ? 1f : Math.Clamp(1f - (now - trail.Released) / (float)Lifetime, 0f, 1f);
				var center = new float3(trail.Position.X, trail.Position.Y, 0);
				var age = Math.Max(0, now - trail.Started);
				var radius = 27f + (trail.Active ? 1.5f * MathF.Sin(age * MathF.PI / 600f) : 5f * (1f - opacity));
				Ring(renderer, center, radius, 12, Fade(Color.Black, .55f * opacity));
				Ring(renderer, center, radius, 9, Fade(tint, .22f * opacity));
				Ring(renderer, center, radius, 4, Fade(tint, opacity));
				Ring(renderer, center, radius - 5, 1.5f, Fade(Color.White, .85f * opacity));
				Ring(renderer, center, 3, 3, Fade(Color.White, .9f * opacity));

				// Separate press and release waves show both ends of a recorded gesture.
				if (age < 300)
				{
					var phase = age / 300f;
					Ring(renderer, new float3(trail.Origin.X, trail.Origin.Y, 0), 18 + phase * 26,
						2.5f, Fade(tint, (1 - phase) * .8f));
				}
				if (!trail.Active && now - trail.Released < 450)
				{
					var phase = Math.Clamp((now - trail.Released) / 450f, 0f, 1f);
					Ring(renderer, center, 28 + phase * 24, 2.5f, Fade(tint, (1 - phase) * .85f));
				}
			}
		}
	}
}
