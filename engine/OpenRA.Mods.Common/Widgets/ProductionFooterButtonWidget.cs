using System;
using OpenRA.Primitives;
using OpenRA.Graphics;
using OpenRA.Widgets;
using OpenRA.Mods.Common.Widgets.Logic;

namespace OpenRA.Mods.Common.Widgets
{
	// One continuous face occupies exactly the union of the original paging slots.
	public class ProductionFooterButtonWidget : ButtonWidget
	{
		public static string ArtworkCollection(string faction, string language)
		{
			var skin = faction == "allies" || faction == "yuri" ? faction : "soviets";
			return "production-cancel-generated-" + skin + "-" +
				((language ?? "").StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? "zh" : "en");
		}

		public bool ExternalCancelBackground;
		public Rectangle? ExternalCancelLabelBounds;
		internal string SidebarCollection;
		[ObjectCreator.UseCtor]
		public ProductionFooterButtonWidget(ModData modData) : base(modData) { }
		protected ProductionFooterButtonWidget(ProductionFooterButtonWidget other) : base(other) { }
		public override Widget Clone() => new ProductionFooterButtonWidget(this);
		public static Rectangle LabelFaceBounds(Rectangle rect, bool modern) => new(
			rect.X + rect.Width * 18 / 100, rect.Y + rect.Height * 8 / 100,
			rect.Width * 64 / 100, rect.Height * (modern ? 42 : 60) / 100);
		public static float2 CenterGlyphs(Rectangle face, Rectangle glyphs) => new(
			face.X + (face.Width - glyphs.Width) / 2f - glyphs.X,
			face.Y + (face.Height - glyphs.Height) / 2f - glyphs.Y);
		public static float PressBrightness(bool pressed) => pressed ? 1.28f : 1f;
		public static void DrawCancelSprite(Sprite sprite, Rectangle rect, bool pressed)
		{
			// Reuse the exact artwork and alpha silhouette for pressed illumination.
			// The former generic wide halo used the retired footer's face bounds.
			DrawFace(sprite, rect, PressBrightness(pressed));
		}
		static void DrawFace(Sprite sprite, Rectangle rect, float brightness)
		{
			Game.Renderer.RgbaSpriteRenderer.DrawSprite(sprite,
				new float3(rect.Left, rect.Top, 0), new float3(rect.Right, rect.Top, 0),
				new float3(rect.Right, rect.Bottom, 0), new float3(rect.Left, rect.Bottom, 0),
				new float3(brightness, brightness, brightness), 1f);
		}
		public override void Draw()
		{
			if (SidebarCollection != null && !ExternalCancelBackground)
			{
				var cancel = Platform.IsIOS && Game.Settings.Game.IosProductionCancelButtons;
				var region = cancel ? "cancel" : Id == "SCROLL_UP_BUTTON" ? "up" : "down";
				var brightness = !cancel && IsDisabled() ? .5f : PressBrightness(IsFooterPressActive || IsVisuallyPressed);
				DrawFace(ChromeProvider.GetImage(SidebarCollection, region), RenderBounds, brightness);
				if (cancel)
				{
					// These faces are text-free. Centre the localized ink on the red well.
					var text = GetText();
					var font = Game.Renderer.Fonts["Bold"];
					var glyphs = font.MeasureGlyphBounds(text);
					if (glyphs.Height > RenderBounds.Height * .55f || glyphs.Width > RenderBounds.Width * .64f)
					{
						font = Game.Renderer.Fonts["TinyBold"];
						glyphs = font.MeasureGlyphBounds(text);
					}

					font.DrawTextWithContrast(text, CenterGlyphs(RenderBounds, glyphs),
						Color.FromArgb(255, 213, 95), Color.Black, 1);
				}

				return;
			}

			if (!Platform.IsIOS || !Game.Settings.Game.IosProductionCancelButtons)
			{
				base.Draw();
				return;
			}

			var rect = RenderBounds;
			var disabled = IsDisabled();
			DrawBackground(rect, disabled, IsFooterPressActive, Ui.MouseOverWidget == this, IsHighlighted());
		}
		public override void DrawBackground(Rectangle rect, bool disabled, bool pressed, bool hover, bool highlighted)
		{
			if (!Platform.IsIOS || !Game.Settings.Game.IosProductionCancelButtons)
			{
				base.DrawBackground(rect, disabled, pressed, hover, highlighted);
				return;
			}
			if (!ExternalCancelBackground)
			{
				var collection = ArtworkCollection(TouchFactionSkin.Active, FluentProvider.CurrentLanguage);
				DrawCancelSprite(ChromeProvider.GetImage(collection, "button"), rect, pressed);
			}
		}
	}
}
