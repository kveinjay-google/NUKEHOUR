using System;
using OpenRA.Graphics;
using OpenRA.Primitives;
using OpenRA.Saves;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public sealed class SaveProgressOverlayWidget : Widget
	{
		public override void Draw()
		{
			if (GameSaveProgress.Active)
				SaveProgressPresentation.Draw(Game.Renderer);
		}
	}

	// Only owns a small preview texture, with no references to a loading world.
	public static class SaveProgressPresentation
	{
		static Sprite preview;
		static string caption;

		public static void Begin(bool loading, string name, string previewPath, byte[] pixels = null)
		{
			preview?.Sheet.Dispose();
			preview = pixels == null ? SaveGalleryPreview.Read(previewPath) : SaveGalleryPreview.FromPixels(pixels);
			caption = name;
			GameSaveProgress.Begin(loading);
		}

		public static void Draw(Renderer renderer)
		{
			var size = renderer.Resolution;
			var safe = IosScreenMetrics.SnapshotFor(size).SafeBounds;
			WidgetUtils.FillRectWithColor(new Rectangle(0, 0, size.Width, size.Height), Color.FromArgb(255, 8, 15, 23));
			new SaveGalleryFrameWidget { Background = "cc-save-chassis", Bounds = new WidgetBounds(0, 0, size.Width, size.Height) }.Draw();
			var font = renderer.Fonts["SettingsBold"];
			void Text(string value, int y)
			{
				value = WidgetUtils.TruncateText(value ?? "", Math.Max(1, safe.Width * 3 / 4), font);
				font.DrawTextWithShadow(value, new float2(safe.X + (safe.Width - font.Measure(value).X) / 2, y), Color.White, Color.Black, 1);
			}
			var headingHeight = Math.Clamp(safe.Height * 16 / 100, 48, 110);
			var headingWidth = Math.Min(safe.Width * 3 / 4, headingHeight * 16 / 3);
			var heading = new ImageWidget
			{
				ImageCollection = GameSaveProgress.Loading ? "cc-save-browser-headings" : "cc-save-progress-heading",
				ImageName = GameSaveProgress.Loading ? "loading-heading" : "saving",
				StretchToFit = true,
				Bounds = new WidgetBounds(safe.X + (safe.Width - headingWidth) / 2, safe.Y + safe.Height / 24, headingWidth, headingHeight)
			};
			if (FluentProvider.CurrentLanguage.StartsWith("zh", StringComparison.OrdinalIgnoreCase))
				heading.Draw();
			else
				Text(FluentProvider.GetMessage(GameSaveProgress.Loading ? "label-gamesave-loading-screen-title" : "label-save-busy"), safe.Y + safe.Height / 12);
			var card = new Rectangle(safe.X + safe.Width / 8, safe.Y + safe.Height / 5, safe.Width * 3 / 4, safe.Height * 11 / 20);
			if (preview != null)
			{
				var fit = LobbyPosterPolicy.Fit(preview.Bounds.Width, preview.Bounds.Height,
					new WidgetBounds(card.X, card.Y, card.Width, card.Height));
				WidgetUtils.DrawSprite(preview, new int2(fit.X, fit.Y), new int2(fit.Width, fit.Height));
			}
			Text(caption, safe.Y + safe.Height * 77 / 100);
			var bar = new ProgressBarWidget
			{
				Background = "cc-gamesave-control-gallery-track",
				Bar = "cc-gamesave-control-gallery-fill",
				BarMargin = new Size(3, 2),
				Percentage = GameSaveProgress.Percentage,
				Bounds = new WidgetBounds(safe.X + safe.Width / 8, safe.Y + safe.Height * 83 / 100, safe.Width * 3 / 4, Math.Max(24, safe.Height / 18))
			};
			bar.Draw();
			var percent = GameSaveProgress.Percentage + "%";
			var glyphs = font.MeasureGlyphBounds(percent);
			font.DrawTextWithShadow(percent, new float2(bar.Bounds.X + (bar.Bounds.Width - glyphs.Width) / 2 - glyphs.X,
				bar.Bounds.Y + (bar.Bounds.Height - glyphs.Height) / 2 - glyphs.Y), Color.White, Color.Black, 1);
		}
	}
}
