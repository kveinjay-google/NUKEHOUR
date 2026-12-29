using System;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets
{
	// A circular color indicator with the normal button's full touch and keyboard target.
	public sealed class ColorSwatchButtonWidget : ButtonWidget
	{
		public Color SwatchColor;
		long? selectedSince;

		[ObjectCreator.UseCtor]
		public ColorSwatchButtonWidget(ModData modData)
			: base(modData) { }

		ColorSwatchButtonWidget(ColorSwatchButtonWidget other)
			: base(other)
		{
			SwatchColor = other.SwatchColor;
		}

		public override Widget Clone() => new ColorSwatchButtonWidget(this);

		public static Rectangle CircleBounds(Rectangle target, int inset)
		{
			var diameter = Math.Max(1, Math.Min(target.Width, target.Height) - 2 * inset);
			return new Rectangle(target.X + (target.Width - diameter) / 2,
				target.Y + (target.Height - diameter) / 2, diameter, diameter);
		}

		// Animate only the visual insets. The widget and its entire touch target stay fixed.
		internal static (int Inset, int Glow) ConfigurationFrame(int diameter, long elapsed)
		{
			var resting = Math.Max(4, diameter / 9);
			if (elapsed < 0)
				return (resting, 0);

			// Keep the rebound a full pixel below the settled radius even on compact phones.
			static double Ease(double from, double to, double t) => from + (to - from) * (.5 - .5 * Math.Cos(Math.PI * t));
			var peak = Math.Max(2, diameter * .065);
			var settled = peak * .5;
			var rebound = Math.Min(peak * .22, Math.Round(settled) - 1);
			var growth = elapsed < 160 ? Ease(0, peak, elapsed / 160d) :
				elapsed < 290 ? Ease(peak, rebound, (elapsed - 160) / 130d) :
				elapsed < 390 ? Ease(rebound, settled, (elapsed - 290) / 100d) : settled;
			var inset = resting - (int)Math.Round(growth);
			var strength = 125 + (int)Math.Round(48 * Math.Cos(2 * Math.PI * (elapsed % 2550) / 2550));
			return (inset, strength);
		}

		void DrawConfigurationColor(Rectangle rect, Color edge, bool selected)
		{
			var now = Game.RunTime;
			if (selected)
				selectedSince ??= now;
			else
				selectedSince = null;

			var diameter = Math.Min(rect.Width, rect.Height);
			var (inset, glow) = ConfigurationFrame(diameter, selectedSince.HasValue ? now - selectedSince.Value : -1);
			// Keep the centre fixed through the rebound. Blend a subpixel transition
			// at every edge, including the idle and unavailable player colours.
			var rim = new LobbySelectionLight(new float2(rect.X + rect.Width * .5f, rect.Y + rect.Height * .5f));
			var radius = Math.Max(.5f, diameter * .5f - inset);
			var line = Math.Clamp(diameter / 55f, .85f, 1.85f);
			var groove = Color.FromArgb(9, 10, 13);
			var face = radius - (selected ? 3.35f : 2.45f) * line;
			rim.Band(0, face - .4f, SwatchColor, SwatchColor);
			rim.Band(face - .4f, face + .4f, SwatchColor, groove);
			if (selected)
			{
				rim.Band(face + .4f, radius - 2.4f * line, groove, groove);
				rim.Band(radius - 2.4f * line, radius - 1.7f * line, groove, SwatchColor);
				rim.DrawHalo(radius, line, Math.Max(5, diameter * .155f), SwatchColor, glow);
			}
			else
			{
				rim.Band(face + .4f, radius - .85f, groove, groove);
				rim.Band(radius - .85f, radius - .15f, groove, edge);
				rim.Band(radius - .15f, radius + .6f, edge, Color.Transparent);
			}
		}

		public override void DrawBackground(Rectangle rect, bool disabled, bool pressed, bool hover, bool highlighted)
		{
			var bounds = CircleBounds(rect, 2);
			var ring = highlighted ? Color.White : Color.FromArgb(100, 110, 120);
			if (disabled)
				ring = Color.FromArgb(80, 85, 90);
			else if (pressed || hover)
				ring = Color.FromArgb(210, 220, 230);

			if (Id?.StartsWith("CONFIG_COLOR_", StringComparison.Ordinal) == true)
			{
				DrawConfigurationColor(rect, ring, highlighted && !disabled);
				return;
			}

			if (highlighted && !disabled)
			{
				for (var inset = 0; inset < 4; inset++)
					WidgetUtils.FillEllipseWithColor(CircleBounds(rect, inset),
						Color.FromArgb(35 + inset * 15, SwatchColor.R, SwatchColor.G, SwatchColor.B));
			}
			WidgetUtils.FillEllipseWithColor(bounds, highlighted ? SwatchColor : ring);
			WidgetUtils.FillEllipseWithColor(CircleBounds(bounds, highlighted ? 3 : 1), Color.FromArgb(22, 25, 29));
			WidgetUtils.FillEllipseWithColor(CircleBounds(bounds, 5), SwatchColor);
		}
	}
}
