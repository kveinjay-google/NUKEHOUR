using System;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Widgets
{
	// Feedback only: retain button geometry, localized children and click handlers.
	public sealed class MacHomeUtilityButtonWidget : ButtonWidget
	{
		[ObjectCreator.UseCtor]
		public MacHomeUtilityButtonWidget(ModData modData) : base(modData) { }
		MacHomeUtilityButtonWidget(MacHomeUtilityButtonWidget other) : base(other) { }

		public override void DrawBackground(Rectangle rect, bool disabled, bool pressed, bool hover, bool highlighted)
		{
			if (Game.Settings.Game.MenuTheme == MenuThemeMode.TacticalRounded)
			{
				ButtonWidget.DrawBackground("tactical-theme-cc-mp-control", rect, disabled, pressed, hover, highlighted);
				return;
			}
			// The shell already contains the complete utility plate. Drawing the
			// generic nine-slice here repeats its lower metal trim behind the label.
			if (Platform.CurrentPlatform != PlatformType.OSX || disabled || (!hover && !pressed && !highlighted))
				return;

			// Reuse the generated material's emissive rim, never its red enamel center.
			// The hit target includes the outer chassis; illumination belongs to its inset face.
			var insetX = Math.Max(1, rect.Width * 3 / 100);
			var insetY = Math.Max(1, rect.Height * 8 / 100);
			var face = new Rectangle(rect.X + insetX, rect.Y + insetY,
				Math.Max(0, rect.Width - 2 * insetX), Math.Max(0, rect.Height - 2 * insetY));
			WidgetUtils.DrawPanel("cc-soviet-utility-light", face);
		}

		public override Widget Clone() => new MacHomeUtilityButtonWidget(this);
	}
}
