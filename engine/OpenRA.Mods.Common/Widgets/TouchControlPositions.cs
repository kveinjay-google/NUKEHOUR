using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Primitives;

namespace OpenRA.Mods.Common.Widgets
{
	public static class TouchControlPositions
	{
		static Dictionary<string, int2> Read(string text)
		{
			var result = new Dictionary<string, int2>();
			foreach (var entry in (text ?? "").Split(';').Take(128))
			{
				var parts = entry.Split(':');
				if (parts.Length == 3 && int.TryParse(parts[1], out var x) && int.TryParse(parts[2], out var y))
					result[parts[0]] = new int2(Math.Clamp(x, 0, 10000), Math.Clamp(y, 0, 10000));
			}
			return result;
		}

		public static Rectangle Clamp(Rectangle rect, Rectangle available) => new(
			Math.Clamp(rect.X, available.Left, Math.Max(available.Left, available.Right - rect.Width)),
			Math.Clamp(rect.Y, available.Top, Math.Max(available.Top, available.Bottom - rect.Height)), rect.Width, rect.Height);

		public static Rectangle Restore(string id, Rectangle fallback, Rectangle available, bool leftHanded = false)
		{
			if (!Read(Game.Settings.Game.IosTouchPositions).TryGetValue(id, out var value)) return fallback;
			value = HandedControlsLayout.ReflectNormalized(value, leftHanded);
			return Clamp(new Rectangle(available.X + value.X * Math.Max(0, available.Width - fallback.Width) / 10000,
				available.Y + value.Y * Math.Max(0, available.Height - fallback.Height) / 10000, fallback.Width, fallback.Height), available);
		}

		public static void Save(string id, Rectangle rect, Rectangle available, bool leftHanded = false)
		{
			rect = Clamp(rect, available);
			var positions = Read(Game.Settings.Game.IosTouchPositions);
			positions[id] = HandedControlsLayout.ReflectNormalized(new int2((rect.X - available.X) * 10000 / Math.Max(1, available.Width - rect.Width),
				(rect.Y - available.Y) * 10000 / Math.Max(1, available.Height - rect.Height)), leftHanded);
			Game.Settings.Game.IosTouchPositions = string.Join(";", positions.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key}:{p.Value.X}:{p.Value.Y}"));
			Game.Settings.Save();
		}
	}
}
