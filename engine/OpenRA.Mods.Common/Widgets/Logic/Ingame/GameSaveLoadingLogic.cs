#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using OpenRA.Primitives;
using OpenRA.Saves;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public class GameSaveLoadingLogic : ChromeLogic
	{
		readonly Widget gallery;
		readonly OpenRA.Graphics.Sprite battlefield;
		readonly World world;
		bool failureShown;
		Size gallerySize;
		Rectangle gallerySafe;
		Size galleryPoints;

		[ObjectCreator.UseCtor]
		public GameSaveLoadingLogic(Widget widget, ModData modData, World world)
		{
			this.world = world;
			widget.Get<ProgressBarWidget>("PROGRESS").GetPercentage = () => (GameSaveProgress.Active ? GameSaveProgress.Percentage : world.GameSaveLoadingPercentage);
			var percentage = widget.GetOrNull<LabelWidget>("PERCENTAGE");
			if (percentage != null)
				percentage.GetText = () => (GameSaveProgress.Active ? GameSaveProgress.Percentage : world.GameSaveLoadingPercentage) + "%";

			var preview = widget.GetOrNull<MapPreviewWidget>("CARD_MAP");
			if (preview != null)
			{
				gallery = widget;
				var map = modData.MapCache[world.Map.Uid];
				preview.Preview = () => map;
				preview.IsVisible = () => map.Status == MapStatus.Available && map.Preview != null;
				var save = Game.GetLocalSavePresentation(world);
				battlefield = SaveGalleryPreview.Read(save.PreviewPath);
				var battle = gallery.Get<ImageWidget>("BATTLEFIELD");
				battle.GetSprite = () => battlefield;
				battle.IsVisible = () => battlefield != null;
				gallery.Get("CARD_FALLBACK").IsVisible = () => battlefield == null && !preview.IsVisible();
				if (map.Status == MapStatus.Available)
					map.GetMinimap();
				var caption = gallery.Get<LabelWidget>("MAP_CAPTION");
				var title = save.DisplayName ?? world.Map.Title;
				caption.GetText = () => WidgetUtils.TruncateText(title, Math.Max(1, caption.Bounds.Width), Game.Renderer.Fonts[caption.Font]);
				Tick();
			}

			var keyhandler = widget.Get<LogicKeyListenerWidget>("CANCEL_HANDLER");
			keyhandler.AddHandler(e =>
			{
				if (e.Event == KeyInputEvent.Down && e.Key == Keycode.ESCAPE)
				{
					Game.Disconnect();
					Ui.ResetAll();
					Game.LoadShellMap();
					return true;
				}

				return false;
			});

			Game.HideCursor = true;
		}

		public static void HandleRestoreFailure(World world)
		{
			Game.RunAfterTick(() =>
			{
				if (!Game.IsWorldActive(world))
					return;

				Game.Disconnect();
				Ui.ResetAll();
				Game.HideCursor = false;
				Game.LoadShellMap();
				ConfirmationDialogs.ButtonPrompt(Game.ModData, "dialog-save-error-title", "notification-save-restore-failed",
					onConfirm: () => { }, confirmText: "button-back");
			});
		}

		public override void Tick()
		{
			if (world.GameSaveRestorationFailed)
			{
				if (!failureShown)
				{
					failureShown = true;
					HandleRestoreFailure(world);
				}

				return;
			}

			if (gallery == null)
				return;

			var size = Game.Renderer.Resolution;
			var snapshot = IosScreenMetrics.SnapshotFor(size);
			var safe = snapshot.SafeBounds;
			if (size == gallerySize && safe == gallerySafe && snapshot.NativePointSize == galleryPoints)
				return;

			gallerySize = size;
			gallerySafe = safe;
			galleryPoints = snapshot.NativePointSize;
			gallery.Bounds = new WidgetBounds(0, 0, size.Width, size.Height);
			gallery.Get("ARCHIVE_SURFACE").Bounds = gallery.Bounds;
			var gap = Math.Clamp(safe.Height / 75, 4, 12);
			var header = Math.Clamp(safe.Height / 7, 42, 100);
			var title = gallery.Get<LabelWidget>("TITLE");
			title.IsVisible = () => !FluentProvider.CurrentLanguage.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
			title.Bounds = new WidgetBounds(safe.X + safe.Width / 8, safe.Y + safe.Height / 24, safe.Width * 3 / 4, header * 3 / 5);
			title.Font = title.Bounds.Height >= 38 ? "Title" : "SettingsBold";
			var heading = gallery.Get<ImageWidget>("TITLE_ACCENT");
			heading.ImageCollection = "cc-save-browser-headings";
			heading.ImageName = "loading-heading";
			var headingHeight = Math.Clamp(safe.Height * 16 / 100, 48, 110);
			var headingWidth = Math.Min(safe.Width * 3 / 4, headingHeight * 16 / 3);
			heading.Bounds = new WidgetBounds(safe.X + (safe.Width - headingWidth) / 2, safe.Y + safe.Height / 24, headingWidth, headingHeight);
			gallery.Get("ARCHIVE_BODY").Bounds = gallery.Bounds;

			var progressHeight = Math.Max(24, safe.Height / 18);
			var progressY = safe.Y + safe.Height * 83 / 100;
			var cardY = safe.Y + safe.Height / 5;
			var cardHeight = Math.Max(1, safe.Height * 3 / 5);
			var cardWidth = Math.Max(1, Math.Min(safe.Width * 3 / 4, cardHeight * 19 / 10));
			var cardX = safe.X + (safe.Width - cardWidth) / 2;
			gallery.Get("STATUS_BAND").Bounds = new WidgetBounds(cardX, cardY, cardWidth, cardHeight);
			gallery.Get("STATUS_BAND").IsVisible = () => false;
			gallery.Get("CARD_TRIM").IsVisible = () => false;
			var captionHeight = Math.Min(cardHeight / 2, Math.Max(28, cardHeight / 5));
			var wellWidth = Math.Max(1, cardWidth - 2 * gap);
			var wellHeight = Math.Max(1, cardHeight - captionHeight - gap);
			gallery.Get("CARD_WELL").Bounds = new WidgetBounds(cardX + gap, cardY + gap, wellWidth, wellHeight);
			gallery.Get("CARD_MAP").Bounds = new WidgetBounds(cardX + gap + 3, cardY + gap + 3, Math.Max(1, wellWidth - 6), Math.Max(1, wellHeight - 6));
			gallery.Get("BATTLEFIELD").Bounds = new WidgetBounds(cardX + 1, cardY + 1, cardWidth - 2, wellHeight);
			gallery.Get("CARD_TRIM").Bounds = gallery.Get("STATUS_BAND").Bounds;
			gallery.Get("CARD_FALLBACK").Bounds = gallery.Get("CARD_MAP").Bounds;
			var caption = gallery.Get<LabelWidget>("MAP_CAPTION");
			caption.Font = captionHeight >= 40 ? "SettingsTitle" : "SettingsBold";
			caption.Bounds = new WidgetBounds(cardX + gap, cardY + cardHeight - captionHeight, wellWidth, captionHeight);

			var stripWidth = safe.Width * 483 / 627;
			var stripX = safe.X + (safe.Width - stripWidth) / 2;
			var barWidth = stripWidth;
			gallery.Get("PROGRESS").Bounds = new WidgetBounds(stripX, progressY, barWidth, progressHeight);
			gallery.Get("PERCENTAGE").Bounds = new WidgetBounds(stripX, progressY, barWidth, progressHeight);
		}

		protected override void Dispose(bool disposing)
		{
			if (disposing)
				battlefield?.Sheet.Dispose();
			Game.HideCursor = false;
			base.Dispose(disposing);
		}
	}
}
