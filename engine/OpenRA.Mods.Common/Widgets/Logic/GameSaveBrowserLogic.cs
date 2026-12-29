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
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Saves;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public class GameSaveBrowserLogic : ChromeLogic
	{
		[FluentReference]
		const string RenameSaveTitle = "dialog-rename-save.title";

		[FluentReference]
		const string RenameSavePrompt = "dialog-rename-save.prompt";

		[FluentReference]
		const string RenameSaveAccept = "dialog-rename-save.confirm";

		[FluentReference]
		const string DeleteSaveTitle = "dialog-delete-save.title";

		[FluentReference("save")]
		const string DeleteSavePrompt = "dialog-delete-save.prompt";

		[FluentReference]
		const string DeleteSaveAccept = "dialog-delete-save.confirm";

		[FluentReference]
		const string DeleteAllSavesTitle = "dialog-delete-all-saves.title";

		[FluentReference("count")]
		const string DeleteAllSavesPrompt = "dialog-delete-all-saves.prompt";

		[FluentReference]
		const string DeleteAllSavesAccept = "dialog-delete-all-saves.confirm";

		[FluentReference("savePath")]
		const string SaveDeletionFailed = "notification-save-deletion-failed";

		[FluentReference]
		const string OverwriteSaveTitle = "dialog-overwrite-save.title";

		[FluentReference("file")]
		const string OverwriteSavePrompt = "dialog-overwrite-save.prompt";

		[FluentReference]
		const string OverwriteSaveAccept = "dialog-overwrite-save.confirm";

		[FluentReference]
		const string ScriptedMapSaveUnsupported = "notification-save-scripted-map-unsupported";

		readonly Widget panel;
		readonly ScrollPanelWidget gameList;
		readonly TextFieldWidget saveTextField;
		readonly List<string> games = new();
		TextFieldWidget search;
		bool searching;
		readonly Dictionary<ScrollItemWidget, MapPreview> archivePreviews = new();
		readonly Action onStart;
		readonly Action onExit;
		readonly ModData modData;
		readonly bool isSavePanel;
		readonly bool usesArchiveLayout;
		readonly string baseSavePath;

		readonly string defaultSaveFilename;
		string selectedSave;
		MapPreview selectedMap;
		Sprite currentBattlefield;
		readonly World saveWorld;
		bool saving;
		bool savedSuccessfully;
		Action refreshGames;
		bool loading;
		bool Busy => saving || loading;
		byte[] capturedBattlefield;
		string savingPath;
		readonly Dictionary<ScrollItemWidget, Sprite> battlefieldPreviews = new();
		bool managing;
		bool sharing;
		internal static Func<string, Task> PresentSaveShare { get; set; }
		Size archivePoints;
		WidgetBounds archiveListArea;
		readonly HashSet<ScrollItemWidget> archivePageItems = new();
		int archivePage;
		int archivePageCount;

		internal static bool UsesArchiveLayout(Widget widget) =>
			widget.Id == "GAMESAVE_BROWSER_PANEL" &&
			widget.GetOrNull("ARCHIVE_SURFACE") != null;

		[ObjectCreator.UseCtor]
		public GameSaveBrowserLogic(Widget widget, ModData modData, Action onExit, Action onStart, bool isSavePanel, World world)
		{
			panel = widget;
			saveWorld = isSavePanel ? world : null;
			if (saveWorld != null)
				saveWorld.GameSaveCompleted += OnSaveCompleted;
			var progress = panel.GetOrNull<ProgressBarWidget>("SAVE_PROGRESS");
			if (progress != null)
			{
				progress.IsVisible = () => Busy;
				progress.IsIndeterminate = () => false;
				progress.GetPercentage = () => GameSaveProgress.Percentage;
			}
			var busy = panel.GetOrNull<LabelWidget>("SAVE_BUSY");
			if (busy != null)
			{
				busy.IsVisible = () => Busy || savedSuccessfully;
				busy.GetText = () => FluentProvider.GetMessage(savedSuccessfully ? "label-save-completed" : "label-save-busy");
				if (!isSavePanel)
					busy.GetText = () => FluentProvider.GetMessage("label-gamesave-loading-screen-title");
			}

			this.modData = modData;
			this.onStart = onStart;
			this.onExit = onExit;
			this.isSavePanel = isSavePanel;
			usesArchiveLayout = UsesArchiveLayout(panel);
			Game.BeforeGameStart += OnGameStart;
			Game.ConnectionStateChanged += OnConnectionStateChanged;

			var cancelButton = panel.Get<ButtonWidget>("CANCEL_BUTTON");
			cancelButton.IsDisabled = () => Busy || searching;
			cancelButton.OnClick = () =>
			{
				Ui.CloseWindow();
				onExit();
			};

			gameList = panel.Get<ScrollPanelWidget>("GAME_LIST");
			var emptySaves = panel.GetOrNull<LabelWidget>("EMPTY_SAVES");
			if (emptySaves != null)
			{
				emptySaves.IsVisible = () => !isSavePanel && !games.Any(MatchesSaveSearch);
				emptySaves.GetText = () => FluentProvider.GetMessage(string.IsNullOrWhiteSpace(search?.Text)
					? "label-gamesave-browser-empty" : "label-gamesave-browser-no-matches");
			}

			if (usesArchiveLayout)
			{
				var share = panel.GetOrNull<ButtonWidget>("SHARE_BUTTON");
				if (share != null)
				{
					share.IsVisible = () => PresentSaveShare != null && !Busy;
					share.IsDisabled = () => selectedSave == null || Busy || searching || sharing;
					share.OnClick = ShareSelected;
				}

				panel.Get("MANAGE_BUTTON").IsVisible = () => false;
				foreach (var id in new[] { "RENAME_BUTTON", "DELETE_BUTTON" })
					panel.Get(id).IsVisible = () => !Busy;
				panel.Get("DELETE_ALL_BUTTON").IsVisible = () => false;
				var searchPage = panel.Get("SAVE_SEARCH_PAGE");
				searchPage.IsVisible = () => searching && !Busy;
				var searchContainer = panel.Get("SAVE_SEARCH_CONTAINER");
				search = searchContainer.Get<TextFieldWidget>("SAVE_SEARCH");
				searchContainer.Get("SAVE_SEARCH_HINT").IsVisible = () => string.IsNullOrEmpty(search.Text);
				var searchButton = panel.Get<ButtonWidget>("SEARCH_BUTTON");
				searchButton.IsVisible = () => !Busy;
				var previousSearch = "";
				searchButton.OnClick = () =>
				{
					previousSearch = search.Text;
					searching = true;
					search.TakeKeyboardFocus();
					Ui.RequestSystemTextInput(search);
				};
				panel.Get<ButtonWidget>("SEARCH_APPLY").OnClick = () =>
				{
					search.YieldKeyboardFocus();
					searching = false;
					ApplySaveFilter();
				};
				panel.Get<ButtonWidget>("SEARCH_BACK").OnClick = () =>
				{
					search.Text = previousSearch;
					search.YieldKeyboardFocus();
					searching = false;
					ApplySaveFilter();
				};
				search.OnEnterKey = _ =>
				{
					panel.Get<ButtonWidget>("SEARCH_APPLY").OnClick();
					return true;
				};
				search.OnEscKey = _ =>
				{
					panel.Get<ButtonWidget>("SEARCH_BACK").OnClick();
					return true;
				};

				bool ShowPagination() => !Busy && archivePageCount > 1 && gameList.IsVisible();
				var previous = panel.Get<ButtonWidget>("PREVIOUS_PAGE");
				previous.IsVisible = ShowPagination;
				previous.IsDisabled = () => Busy || archivePage == 0;
				previous.OnClick = () => ChangeArchivePage(archivePage - 1);
				var next = panel.Get<ButtonWidget>("NEXT_PAGE");
				next.IsVisible = ShowPagination;
				next.IsDisabled = () => Busy || archivePage >= archivePageCount - 1;
				next.OnClick = () => ChangeArchivePage(archivePage + 1);
				var pageNumber = panel.Get<LabelWidget>("PAGE_NUMBER");
				pageNumber.IsVisible = ShowPagination;
				pageNumber.GetText = () => $"{archivePage + 1} / {archivePageCount}";
			}

			if (usesArchiveLayout && !isSavePanel)
			{

				var details = panel.Get("SAVE_DETAILS");
				details.IsVisible = () => !managing;
				gameList.IsVisible = () => !managing;
				var preview = details.Get<MapPreviewWidget>("DETAIL_MAP");
				preview.Preview = () => selectedMap;
				preview.IsVisible = () => HasMapPreview(selectedMap);
				var battle = details.Get<ImageWidget>("DETAIL_BATTLEFIELD");
				battle.GetSprite = () => battlefieldPreviews.FirstOrDefault(pair => pair.Key.ItemKey == selectedSave).Value;
				battle.IsVisible = () => battle.GetSprite() != null;
				details.Get("MAP_SURFACE").IsVisible = preview.IsVisible;
				var caption = details.Get<LabelWidget>("DETAIL_TITLE");
				caption.GetText = () => WidgetUtils.TruncateText(battle.IsVisible() ? Path.GetFileNameWithoutExtension(selectedSave) : preview.IsVisible() ? selectedMap.Title :
					FluentProvider.GetMessage("label-gamesave-browser-preview-unavailable"),
					Math.Max(1, caption.Bounds.Width), Game.Renderer.Fonts[caption.Font]);
			}

			if (usesArchiveLayout && isSavePanel)
			{
				var details = panel.Get("SAVE_DETAILS");
				details.IsVisible = () => !managing;
				var preview = details.Get<MapPreviewWidget>("DETAIL_MAP");
				preview.Preview = () => selectedMap ?? modData.MapCache[saveWorld.Map.Uid];
				preview.IsVisible = () => HasMapPreview(preview.Preview());
				var battle = details.Get<ImageWidget>("DETAIL_BATTLEFIELD");
				try
				{
					currentBattlefield = SaveGalleryPreview.FromPixels(
						Game.Renderer.CaptureBattlefieldThumbnail(SaveGalleryPreview.Width, SaveGalleryPreview.Height));
				}
				catch (Exception ex) { Log.Write("debug", $"Battlefield preview unavailable: {ex.Message}"); }
				battle.GetSprite = () => selectedSave == null ? currentBattlefield :
					battlefieldPreviews.FirstOrDefault(pair => pair.Key.ItemKey == selectedSave).Value ?? currentBattlefield;
				battle.IsVisible = () => battle.GetSprite() != null;
				details.Get("DETAIL_TITLE").IsVisible = () => false;
			}

			var gameTemplate = panel.Get<ScrollItemWidget>("GAME_TEMPLATE");
			var newTemplate = panel.Get<ScrollItemWidget>("NEW_TEMPLATE");

			var mod = modData.Manifest;
			baseSavePath = Path.Combine(Platform.SupportDir, "Saves", mod.Id, modData.UserContentStorageVersion);

			// Avoid filename conflicts when creating new saves
			if (isSavePanel)
			{
				panel.Get("SAVE_TITLE").IsVisible = () => true;

				defaultSaveFilename = world.Map.Title;
				var filenameAttempt = 0;
				while (File.Exists(Path.Combine(baseSavePath, defaultSaveFilename + ".orasav")))
					defaultSaveFilename = world.Map.Title + $" ({++filenameAttempt})";

				var saveButton = panel.Get<ButtonWidget>("SAVE_BUTTON");
				saveButton.IsDisabled = () => Busy || searching || string.IsNullOrWhiteSpace(saveTextField.Text);
				saveButton.GetText = () => FluentProvider.GetMessage(savedSuccessfully ? "button-gamesave-leave-game" : "button-gamesave-browser-panel-save");
				saveButton.OnClick = () =>
				{
					if (savedSuccessfully)
						IngameMenuLogic.OnQuit(world);
					else
						Save(world);
				};
				saveButton.IsVisible = () => !managing;

				var saveWidgets = panel.Get("SAVE_WIDGETS");
				if (!usesArchiveLayout)
					gameList.Bounds.Height -= saveWidgets.Bounds.Height;
				saveWidgets.IsVisible = () => !usesArchiveLayout || (!saving && !managing);

				saveTextField = saveWidgets.Get<TextFieldWidget>("SAVE_TEXTFIELD");
				saveTextField.OnEnterKey = input => saveButton.HandleKeyPress(input);
				saveTextField.OnEscKey = input => cancelButton.HandleKeyPress(input);
			}
			else
			{
				panel.Get("LOAD_TITLE").IsVisible = () => true;
				var loadButton = panel.Get<ButtonWidget>("LOAD_BUTTON");
				loadButton.IsVisible = () => !managing;
				loadButton.IsDisabled = () => Busy || searching || selectedSave == null;
				loadButton.OnClick = Load;
			}

			refreshGames = () => LoadGames(gameTemplate, newTemplate, world);
			if (isSavePanel || Directory.Exists(baseSavePath))
				refreshGames();
			else if (usesArchiveLayout)
				gameList.RemoveChildren();
			if (usesArchiveLayout)
				LayoutArchive();

			var renameButton = panel.Get<ButtonWidget>("RENAME_BUTTON");
			renameButton.IsDisabled = () => Busy || searching || selectedSave == null;
			renameButton.OnClick = () =>
			{
				var initialName = Path.GetFileNameWithoutExtension(selectedSave);
				var invalidChars = Path.GetInvalidFileNameChars();

				ConfirmationDialogs.TextInputPrompt(modData,
					RenameSaveTitle,
					RenameSavePrompt,
					initialName,
					onAccept: newName => Rename(newName),
					onCancel: null,
					acceptText: RenameSaveAccept,
					cancelText: null,
					promptTemplate: "SAVE_RENAME_PROMPT",
					modalParent: panel,
					inputValidator: newName =>
					{
						if (newName == initialName)
							return false;

						if (string.IsNullOrWhiteSpace(newName))
							return false;

						if (newName.IndexOfAny(invalidChars) >= 0)
							return false;

						if (File.Exists(Path.Combine(Path.GetDirectoryName(selectedSave), newName + ".orasav")))
							return false;

						return true;
					});
			};

			var deleteButton = panel.Get<ButtonWidget>("DELETE_BUTTON");
			deleteButton.IsDisabled = () => Busy || searching || selectedSave == null;
			deleteButton.OnClick = () =>
			{
				ConfirmationDialogs.ButtonPrompt(modData,
					title: DeleteSaveTitle,
					text: DeleteSavePrompt,
					textArguments: new object[] { "save", Path.GetFileNameWithoutExtension(selectedSave) },
					onConfirm: () =>
					{
						Delete(selectedSave);

						if (games.Count == 0 && !isSavePanel)
						{
							Ui.CloseWindow();
							onExit();
						}
						else
							SelectFirstVisible();
					},
					confirmText: DeleteSaveAccept,
					onCancel: () => { });
			};

			var deleteAllButton = panel.Get<ButtonWidget>("DELETE_ALL_BUTTON");
			deleteAllButton.IsDisabled = () => Busy || games.Count == 0;
			deleteAllButton.OnClick = () =>
			{
				ConfirmationDialogs.ButtonPrompt(modData,
					title: DeleteAllSavesTitle,
					text: DeleteAllSavesPrompt,
					textArguments: new object[] { "count", games.Count },
					onConfirm: () =>
					{
						foreach (var s in games.ToList())
							Delete(s);

						Ui.CloseWindow();
						onExit();
					},
					confirmText: DeleteAllSavesAccept,
					onCancel: () => { });
			};

			SelectFirstVisible();
		}

		Size archiveSize;
		Rectangle archiveSafe;

		public override void Tick()
		{
			if (!usesArchiveLayout)
				return;
			var size = Game.Renderer.Resolution;
			var snapshot = IosScreenMetrics.SnapshotFor(size);
			if (size != archiveSize || snapshot.SafeBounds != archiveSafe || snapshot.NativePointSize != archivePoints)
				LayoutArchive();
		}

		void LayoutArchive()
		{
			archiveSize = Game.Renderer.Resolution;
			var snapshot = IosScreenMetrics.SnapshotFor(archiveSize);
			archiveSafe = snapshot.SafeBounds;
			archivePoints = snapshot.NativePointSize;
			var policy = IosMenuLayoutPolicy.Create(Platform.IsTouchFirst, snapshot);
			var gap = Math.Clamp(archiveSafe.Width / 78, 5, 14);
			var pad = Math.Max(8, archiveSafe.Width * 16 / 627);
			var left = archiveSafe.Left + pad;
			var width = Math.Max(1, archiveSafe.Width - 2 * pad);
			var control = Math.Clamp(Math.Max(policy.MinimumTarget, archiveSafe.Height * 45 / 418), 26, 68);
			var header = Math.Min(82, archiveSafe.Height * 82 / 418);
			var footerHeight = control + 2 * Math.Max(14, gap);
			var footerTop = archiveSafe.Bottom - footerHeight;
			var footerY = footerTop + (footerHeight - control) / 2;
			var footerInset = Math.Max(0, 36 - pad);
			var footerLeft = left + footerInset;
			var footerWidth = Math.Max(1, width - 2 * footerInset);
			var actionWidth = Math.Min(footerWidth / 3, Math.Max(75, width * (isSavePanel ? 142 : 105) / 595));
			var fieldWidth = footerWidth - gap - actionWidth;
			panel.Bounds = new WidgetBounds(0, 0, archiveSize.Width, archiveSize.Height);
			panel.Get("ARCHIVE_SURFACE").Bounds = panel.Bounds;
			var chassis = panel.Get<SaveGalleryFrameWidget>("ARCHIVE_BODY");
			chassis.Bounds = new WidgetBounds(archiveSafe.X, archiveSafe.Y + header, archiveSafe.Width, footerTop - archiveSafe.Y - header);
			var titleArt = panel.Get<ImageWidget>("TITLE_ACCENT");
			var chinese = FluentProvider.CurrentLanguage.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
			titleArt.ImageName = (isSavePanel ? "save" : "load") + (chinese ? "" : "-local");
			titleArt.Bounds = new WidgetBounds(archiveSafe.X, archiveSafe.Y, archiveSafe.Width, header);
			var backWidth = Math.Max(64, Math.Min(archiveSafe.Width * 143 / 627, header * 143 / 82));
			var back = panel.Get<ButtonWidget>("CANCEL_BUTTON");
			back.Bounds = new WidgetBounds(left, archiveSafe.Top + header / 6, backWidth, Math.Max(control, header * 3 / 5));
			back.GetText = () => chinese ? "" : FluentProvider.GetMessage("button-back");
			var manageWidth = Math.Clamp(width / 8, 64, 102);
			var manageHeight = Math.Min(control, Math.Max(24, header * 3 / 5));
			panel.Get("MANAGE_BUTTON").Bounds = new WidgetBounds(left + width - manageWidth, back.Bounds.Y, manageWidth, manageHeight);
			var title = panel.Get<LabelWidget>(isSavePanel ? "SAVE_TITLE" : "LOAD_TITLE");
			title.Bounds = new WidgetBounds(left + backWidth, archiveSafe.Top, Math.Max(1, width - 2 * backWidth), Math.Max(control, header * 3 / 5));
			title.IsVisible = () => !chinese;
			title.Font = SaveCaptionFits(title.GetText(), "Title", title.Bounds) ? "Title" : "SettingsBold";
			panel.Get("FOOTER_FRAME").Bounds = new WidgetBounds(archiveSafe.Left, footerTop, archiveSafe.Width, footerHeight);
			panel.Get(isSavePanel ? "SAVE_BUTTON" : "LOAD_BUTTON").Bounds = new WidgetBounds(footerLeft + footerWidth - actionWidth, footerY, actionWidth, control);

			var contentLeft = chassis.Bounds.X + chassis.HorizontalInset;
			var contentWidth = Math.Max(1, chassis.Bounds.Width - 2 * chassis.HorizontalInset);
			var contentTop = chassis.Bounds.Y + chassis.VerticalInset;
			var contentBottom = footerTop - chassis.VerticalInset;
			var pageButton = Math.Min(control, Math.Max(24, width / 14));
			var pageWidth = Math.Min(width / 2, Math.Max(52, width / 11));
			var pageGroup = 2 * pageButton + pageWidth;
			var pageX = contentLeft + (contentWidth - pageGroup) / 2;
			var pageY = contentBottom - control;
			var pageHeight = control;
			if (isSavePanel && contentWidth >= 560)
			{
				pageButton = Math.Min(control, width / 22);
				pageWidth = Math.Max(38, width / 17);
				pageGroup = 2 * pageButton + pageWidth;
				pageX = left + width - manageWidth - gap - pageGroup;
				pageY = back.Bounds.Y;
				pageHeight = manageHeight;
			}
			if (managing)
			{
				var actions = panel.GetOrNull<ButtonWidget>("SHARE_BUTTON")?.IsVisible() == true
					? new[] { "SHARE_BUTTON", "RENAME_BUTTON", "DELETE_BUTTON", "DELETE_ALL_BUTTON" }
					: new[] { "RENAME_BUTTON", "DELETE_BUTTON", "DELETE_ALL_BUTTON" };
				var actionsWidth = Math.Min(footerWidth, actions.Length * 160 + (actions.Length - 1) * gap);
				LayoutFooterButtons(actions, footerLeft + (footerWidth - actionsWidth) / 2, footerY, actionsWidth, control, gap);
			}
			else if (!isSavePanel)
			{
				var actions = panel.GetOrNull<ButtonWidget>("SHARE_BUTTON")?.IsVisible() == true
					? new[] { "SHARE_BUTTON", "RENAME_BUTTON", "DELETE_BUTTON", "LOAD_BUTTON" }
					: new[] { "RENAME_BUTTON", "DELETE_BUTTON", "LOAD_BUTTON" };
				var buttonWidth = Math.Clamp(footerWidth / 8, 76, 144);
				var actionsWidth = Math.Min(footerWidth, actions.Length * (buttonWidth + gap) - gap);
				var compact = footerWidth - actionsWidth - pageGroup - 2 * gap < 110;
				if (compact)
					actionsWidth = footerWidth;

				var firstActionX = footerLeft + footerWidth - actionsWidth;
				LayoutFooterButtons(actions, firstActionX, footerY, actionsWidth, control, gap);
				pageX = (compact ? contentLeft + contentWidth : firstActionX - gap) - pageGroup;
				pageY = compact ? contentBottom - control : footerY;
				var searchLeft = compact ? contentLeft : footerLeft;
				var searchWidth = Math.Clamp(pageX - searchLeft - gap, 1, 260);
				var container = panel.Get("SAVE_SEARCH_CONTAINER");
				container.Bounds = new WidgetBounds(searchLeft, pageY, searchWidth, control);
				search.Bounds = new WidgetBounds(0, 0, searchWidth, control);
				container.Get("SAVE_SEARCH_HINT").Bounds = new WidgetBounds(14, 0, Math.Max(1, searchWidth - 28), control);
				if (compact)
					contentBottom = pageY - gap;
			}

			archiveListArea = new WidgetBounds(contentLeft, contentTop, contentWidth, Math.Max(1, contentBottom - contentTop));
			panel.Get("PREVIOUS_PAGE").Bounds = new WidgetBounds(pageX, pageY, pageButton, pageHeight);
			panel.Get("PAGE_NUMBER").Bounds = new WidgetBounds(pageX + pageButton, pageY, pageWidth, pageHeight);
			panel.Get("NEXT_PAGE").Bounds = new WidgetBounds(pageX + pageButton + pageWidth, pageY, pageButton, pageHeight);
			foreach (var button in panel.Children.OfType<ButtonWidget>())
				button.Font = SaveCaptionFits(button.GetText(), "SettingsBold", button.Bounds) ? "SettingsBold" : "Bold";

			panel.Get("EMPTY_SAVES").Bounds = archiveListArea;
			if (isSavePanel)
			{
				var widgets = panel.Get("SAVE_WIDGETS");
				widgets.Bounds = new WidgetBounds(footerLeft, footerY, fieldWidth, control);
				var captionWidth = Math.Min(fieldWidth / 3, Math.Max(64, width * 114 / 595));
				widgets.Get("NAME_CAPTION").Bounds = new WidgetBounds(0, 0, captionWidth, control);
				saveTextField.Bounds = new WidgetBounds(captionWidth + gap, 0, Math.Max(1, fieldWidth - captionWidth - gap), control);
			}
			else
			{
				var details = panel.Get("SAVE_DETAILS");
				details.Bounds = archiveListArea;
				var h = Math.Max(1, details.Bounds.Height - control);
				details.Get("MAP_SURFACE").Bounds = new WidgetBounds(0, 0, contentWidth, h);
				details.Get("CAPTION_SURFACE").Bounds = new WidgetBounds(0, h, contentWidth, control);
				details.Get("DETAIL_MAP").Bounds = new WidgetBounds(gap, gap, contentWidth - 2 * gap, Math.Max(1, h - 2 * gap));
				details.Get("DETAIL_TITLE").Bounds = new WidgetBounds(gap, h, contentWidth - 2 * gap, control);
			}

			var primaryAction = panel.Get(isSavePanel ? "SAVE_BUTTON" : "LOAD_BUTTON");
			var busyWidth = Math.Max(1, primaryAction.Bounds.X - footerLeft - gap);
			var progressHeight = Math.Clamp(control / 6, 4, 10);
			var busyLabel = panel.Get<LabelWidget>("SAVE_BUSY");
			busyLabel.Bounds = new WidgetBounds(footerLeft, footerY, busyWidth, control - progressHeight - 4);
			busyLabel.Font = SaveCaptionFits(busyLabel.GetText(), "SettingsBold", busyLabel.Bounds) ? "SettingsBold" : "Bold";
			panel.Get("SAVE_PROGRESS").Bounds = new WidgetBounds(footerLeft, footerY + control - progressHeight, busyWidth, progressHeight);

			gameList.Background = null;
			gameList.BorderWidth = gameList.TopBottomSpacing = 0;
			gameList.ItemSpacing = gap;
			LayoutSaveArchive(gap, control);
			LayoutArchiveRows();
		}

		void LayoutSaveArchive(int gap, int control)
		{
			var chassis = panel.Get<SaveGalleryFrameWidget>("ARCHIVE_BODY");
			chassis.Bounds = panel.Bounds;
			var heading = panel.Get<ImageWidget>("TITLE_ACCENT");
			var chinese = FluentProvider.CurrentLanguage.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
			heading.IsVisible = () => chinese;
			heading.ImageCollection = "cc-save-browser-headings";
			heading.ImageName = isSavePanel ? "save-heading" : "load-heading";
			panel.Get("FOOTER_FRAME").IsVisible = () => false;
			var left = archiveSafe.X + chassis.HorizontalInset;
			var width = Math.Max(1, archiveSafe.Width - 2 * chassis.HorizontalInset);
			var shortScreen = archivePoints.Height < 500;
			var verticalInset = shortScreen ? Math.Min(chassis.VerticalInset, archiveSafe.Height / 16) : chassis.VerticalInset;
			var top = archiveSafe.Y + verticalInset;
			var title = panel.Get<LabelWidget>(isSavePanel ? "SAVE_TITLE" : "LOAD_TITLE");
			var headingHeight = shortScreen ? control : Math.Clamp(archiveSafe.Height * 16 / 100, 48, 110);
			var headingWidth = Math.Min(width, headingHeight * 16 / 3);
			heading.Bounds = new WidgetBounds(left + (width - headingWidth) / 2, top, headingWidth, headingHeight);
			title.IsVisible = () => !chinese;
			title.Bounds = heading.Bounds;
			var bottom = archiveSafe.Bottom - verticalInset;
			var footerY = bottom - control;
			var bodyTop = top + headingHeight + gap;
			var bodyHeight = Math.Max(1, footerY - gap - bodyTop);
			var listWidth = Math.Max(1, (width - gap) * 43 / 100);
			archiveListArea = new WidgetBounds(left, bodyTop, listWidth, Math.Max(1, bodyHeight - control - gap));
			var details = panel.Get("SAVE_DETAILS");
			var right = left + listWidth + gap;
			var rightWidth = Math.Max(1, width - listWidth - gap);
			var previewHeight = archiveListArea.Height;
			details.Bounds = new WidgetBounds(right, bodyTop, rightWidth, previewHeight);
			details.Get("MAP_SURFACE").IsVisible = () => false;
			details.Get("CAPTION_SURFACE").IsVisible = () => false;
			details.Get("DETAIL_MAP").Bounds = new WidgetBounds(0, 0, rightWidth, previewHeight);
			details.Get("DETAIL_BATTLEFIELD").Bounds = details.Get("DETAIL_MAP").Bounds;
			if (isSavePanel)
			{
				var widgets = panel.Get("SAVE_WIDGETS");
				widgets.IsVisible = () => !Busy && !savedSuccessfully && !managing;
				widgets.Bounds = new WidgetBounds(right, bodyTop + previewHeight + gap, rightWidth - control - gap, control);
				widgets.Get("NAME_CAPTION").IsVisible = () => false;
				saveTextField.Bounds = new WidgetBounds(0, 0, rightWidth - control - gap, control);
			}
			var caption = details.Get<LabelWidget>("DETAIL_TITLE");
			caption.IsVisible = () => false;
			var searchButton = panel.Get("SEARCH_BUTTON");
			searchButton.Bounds = new WidgetBounds(left + width - control, top, control, control);
			searchButton.Get("SEARCH_ICON").Bounds = new WidgetBounds(0, 0, control, control);
			var searchPage = panel.Get("SAVE_SEARCH_PAGE");
			searchPage.Bounds = panel.Bounds;
			searchPage.Get("SEARCH_FRAME").Bounds = new WidgetBounds(0, 0, panel.Bounds.Width, panel.Bounds.Height);
			var fieldWidth = Math.Min(640, width);
			panel.Get("SAVE_SEARCH_CONTAINER").Bounds = new WidgetBounds(left + (width - fieldWidth) / 2, top + gap, fieldWidth, control);
			search.Bounds = new WidgetBounds(0, 0, fieldWidth, control);
			panel.Get("SAVE_SEARCH_HINT").Bounds = new WidgetBounds(14, 0, Math.Max(1, fieldWidth - 28), control);
			searchPage.Get("SEARCH_BACK").Bounds = new WidgetBounds(left, footerY, (width - gap) / 2, control);
			searchPage.Get("SEARCH_APPLY").Bounds = new WidgetBounds(left + (width + gap) / 2, footerY, (width - gap) / 2, control);

			var back = panel.Get<ButtonWidget>("CANCEL_BUTTON");
			back.Background = "lobby-metal-control";
			back.GetText = () => FluentProvider.GetMessage(savedSuccessfully ? "button-gamesave-return-game" : "button-back");
			var footerActions = new List<string>();
			if (PresentSaveShare != null)
				footerActions.Add("SHARE_BUTTON");
			footerActions.AddRange(new[] { "RENAME_BUTTON", "DELETE_BUTTON", "CANCEL_BUTTON", isSavePanel ? "SAVE_BUTTON" : "LOAD_BUTTON" });
			LayoutFooterButtons(footerActions.ToArray(), left, footerY, width, control, gap);
			var primary = panel.Get<ButtonWidget>(isSavePanel ? "SAVE_BUTTON" : "LOAD_BUTTON");
			primary.Background = "lobby-metal-primary";
			panel.Get("MANAGE_BUTTON").Bounds = new WidgetBounds(right + rightWidth - control, bodyTop + previewHeight + gap, control, control);
			var pageWidth = Math.Min(60, listWidth / 3);
			var pageX = left + (listWidth - 3 * pageWidth) / 2;
			panel.Get("PREVIOUS_PAGE").Bounds = new WidgetBounds(pageX, bodyTop + bodyHeight - control, pageWidth, control);
			panel.Get("PAGE_NUMBER").Bounds = new WidgetBounds(pageX + pageWidth, bodyTop + bodyHeight - control, pageWidth, control);
			panel.Get("NEXT_PAGE").Bounds = new WidgetBounds(pageX + 2 * pageWidth, bodyTop + bodyHeight - control, pageWidth, control);
			panel.Get("FOOTER_FRAME").Bounds = new WidgetBounds(left, footerY, width, control);
			back.IsVisible = () => !Busy;
			var busyWidth = back.Bounds.Width;
			var progressHeight = Math.Clamp(control / 6, 4, 10);
			panel.Get("SAVE_BUSY").Bounds = savedSuccessfully
				? new WidgetBounds(right, bodyTop + previewHeight + gap, rightWidth - control - gap, control)
				: new WidgetBounds(left, footerY, busyWidth, control - progressHeight - 4);
			panel.Get("SAVE_PROGRESS").Bounds = new WidgetBounds(left, footerY + control - progressHeight, busyWidth, progressHeight);
			foreach (var id in new[] { "PREVIOUS_PAGE", "NEXT_PAGE" })
			{
				var button = panel.Get<ButtonWidget>(id);
				button.Background = "";
				button.Font = "SettingsBold";
			}
			panel.Get<ButtonWidget>("PREVIOUS_PAGE").GetText = () => "‹";
			panel.Get<ButtonWidget>("NEXT_PAGE").GetText = () => "›";
			panel.Get<LabelWidget>("PAGE_NUMBER").Font = "SettingsBold";
		}

		void LayoutFooterButtons(string[] actions, int left, int footerY, int width, int control, int gap)
		{
			for (var i = 0; i < actions.Length; i++)
			{
				var x = i * (width + gap) / actions.Length;
				var end = (i + 1) * (width + gap) / actions.Length - gap;
				panel.Get(actions[i]).Bounds = new WidgetBounds(left + x, footerY, end - x, control);
			}
		}

		static bool SaveCaptionFits(string text, string font, WidgetBounds bounds)
		{
			var glyphs = Game.Renderer.Fonts[font].MeasureGlyphBounds(text);
			return glyphs.Width + 12 <= bounds.Width && glyphs.Height + 8 <= bounds.Height;
		}

		ScrollItemWidget[] LayoutArchiveRows(int? requestedPage = null)
		{
			var gap = gameList.ItemSpacing;
			var width = archiveListArea.Width;
			var height = archiveListArea.Height;
			var rows = gameList.Children.OfType<ScrollItemWidget>()
				.Where(row => row.ItemKey == null || MatchesSaveSearch(row.ItemKey)).ToArray();
			const int pageSize = 4;

			archivePageCount = (rows.Length + pageSize - 1) / pageSize;
			var selectedIndex = Array.FindIndex(rows, row => row.ItemKey == selectedSave);
			archivePage = Math.Clamp(requestedPage ?? Math.Max(0, selectedIndex) / pageSize, 0, Math.Max(0, archivePageCount - 1));
			var visibleRows = rows.Skip(archivePage * pageSize).Take(pageSize).ToArray();
			archivePageItems.Clear();
			archivePageItems.UnionWith(visibleRows);

			gameList.Bounds = new WidgetBounds(archiveListArea.X, archiveListArea.Y, width, height);
			gameList.ContentHeight = visibleRows.Length == 0 ? 0 : height;
			gameList.ScrollToTop();

			foreach (var old in battlefieldPreviews.Keys.Where(row => !archivePageItems.Contains(row)).ToArray())
			{
				battlefieldPreviews[old]?.Sheet.Dispose();
				battlefieldPreviews.Remove(old);
			}

			var inset = Math.Clamp(gap / 2, 4, 9);
			for (var index = 0; index < visibleRows.Length; index++)
			{
				var row = visibleRows[index];
				if (usesArchiveLayout)
				{
					LayoutSaveRow(row, index, pageSize, width, height, gap);
					continue;
				}
				var x = index * (width + gap) / pageSize;
				var cardWidth = (index + 1) * (width + gap) / pageSize - gap - x;
				row.Bounds = new WidgetBounds(x, 0, cardWidth, height);
				var title = row.Get<LabelWidget>("TITLE");
				var innerWidth = Math.Max(1, cardWidth - 2 * inset);
				var date = row.GetOrNull<LabelWidget>("DATE");
				if (date == null)
				{
					row.Get("ADD_MARK").IsVisible = () => true;
					title.IsVisible = () => true;
					var mark = Math.Min(innerWidth / 3, height / 4);
					row.Get("ADD_MARK").Bounds = new WidgetBounds((cardWidth - mark) / 2, height * 39 / 100 - mark / 2, mark, mark);
					title.Bounds = new WidgetBounds(inset, height * 51 / 100, innerWidth, height / 4);
					title.Font = SaveCaptionFits(title.GetText(), "SettingsBold", title.Bounds) ? "SettingsBold" : "Bold";
					continue;
				}

				ResolveArchivePreview(row);
				if (!battlefieldPreviews.ContainsKey(row))
					battlefieldPreviews[row] = SaveGalleryPreview.Read(row.ItemKey);
				var captionHeight = Math.Min(Math.Max(44, height - height * 168 / 230), height / 2);
				var previewHeight = Math.Max(1, height - captionHeight - inset);
				var titleHeight = captionHeight / 2;
				row.Get("CARD_WELL").Bounds = new WidgetBounds(inset, inset, innerWidth, previewHeight);
				row.Get("CARD_MAP").Bounds = new WidgetBounds(inset + 3, inset + 3, Math.Max(1, innerWidth - 6), Math.Max(1, previewHeight - 6));
				var fallback = row.Get<LabelWidget>("CARD_FALLBACK");
				fallback.Bounds = new WidgetBounds(inset + 3, inset, Math.Max(1, innerWidth - 6), previewHeight);
				var pictureHeight = height - captionHeight;
				row.Get("BATTLEFIELD").Bounds = new WidgetBounds(inset, inset, innerWidth, Math.Max(1, pictureHeight - inset));

				title.Bounds = new WidgetBounds(inset, height - captionHeight, innerWidth, titleHeight);
				title.Font = titleHeight >= 34 ? "BigBold" : titleHeight >= 22 ? "SettingsBold" : "Bold";
				date.Bounds = new WidgetBounds(inset, height - captionHeight + titleHeight, innerWidth, Math.Max(1, captionHeight - titleHeight - 4));
				date.Font = SaveCaptionFits(date.GetText(), "Regular", date.Bounds) ? "Regular" : "Small";
			}

			return visibleRows;
		}

		void LayoutSaveRow(ScrollItemWidget row, int index, int pageSize, int width, int height, int gap)
		{
			var rowHeight = Math.Max(1, (height - (pageSize - 1) * gap) / pageSize);
			row.Bounds = new WidgetBounds(0, index * (rowHeight + gap), width, rowHeight);
			var title = row.Get<LabelWidget>("TITLE");
			title.Font = "SettingsBold";
			var date = row.GetOrNull<LabelWidget>("DATE");
			if (date == null)
			{
				row.Get("ADD_MARK").IsVisible = () => false;
				title.Bounds = new WidgetBounds(gap, 0, Math.Max(1, width - 2 * gap), rowHeight);
				return;
			}
			ResolveArchivePreview(row);
			if (!battlefieldPreviews.ContainsKey(row))
				battlefieldPreviews[row] = SaveGalleryPreview.Read(row.ItemKey);
			foreach (var id in new[] { "CARD_WELL", "CARD_MAP", "CARD_FALLBACK", "BATTLEFIELD" })
				row.Get(id).IsVisible = () => false;
			var padding = Math.Max(8, gap);
			var innerWidth = Math.Max(1, width - 2 * padding);
			var dateWidth = Math.Min(innerWidth / 2, Game.Renderer.Fonts["Regular"].Measure(date.GetText()).X + padding);
			title.Bounds = new WidgetBounds(padding, 0, Math.Max(1, innerWidth - dateWidth - padding), rowHeight);
			title.Align = TextAlign.Left;
			title.Font = SaveCaptionFits(title.GetText(), "SettingsBold", title.Bounds) ? "SettingsBold" : "Bold";
			date.Bounds = new WidgetBounds(width - padding - dateWidth, 0, dateWidth, rowHeight);
			date.Align = TextAlign.Right;
			date.Font = SaveCaptionFits(date.GetText(), "Regular", date.Bounds) ? "Regular" : "Small";
		}

		static bool HasMapPreview(MapPreview preview) => preview?.Status == MapStatus.Available && preview.Preview != null;

		MapPreview ResolveArchivePreview(ScrollItemWidget item)
		{
			if (item == null || item.ItemKey == null)
				return null;

			if (archivePreviews.TryGetValue(item, out var preview))
				return preview;

			try
			{
				var settings = GameSave.ReadPreviewSettings(item.ItemKey);
				if (!string.IsNullOrEmpty(settings.Map))
				{
					preview = modData.MapCache[settings.Map];
					if (preview.Status == MapStatus.Available)
						preview.GetMinimap();
				}
			}
			catch (Exception e)
			{
				Log.Write("debug", $"Save preview unavailable: {e.Message}");
			}

			archivePreviews.Add(item, preview);
			return preview;
		}

		void ChangeArchivePage(int page)
		{
			var rows = LayoutArchiveRows(page);
			if (!archivePageItems.Any(row => row.ItemKey == selectedSave))
				Select(rows.FirstOrDefault()?.ItemKey);
		}

		void LoadGames(ScrollItemWidget gameTemplate, ScrollItemWidget newTemplate, World world)
		{
			gameList.RemoveChildren();
			games.Clear();
			archivePreviews.Clear();
			foreach (var sprite in battlefieldPreviews.Values) sprite?.Sheet.Dispose();
			battlefieldPreviews.Clear();
			if (isSavePanel)
			{
				var item = ScrollItemWidget.Setup(newTemplate,
					() => selectedSave == null,
					() => Select(null),
					() => { });
				if (usesArchiveLayout)
				{
					item.IsVisible = () => archivePageItems.Contains(item);
					item.IsDisabled = () => Busy;
				}
				gameList.AddChild(item);
			}

			var savePaths = (Directory.Exists(baseSavePath) ? Directory.GetFiles(baseSavePath, "*.orasav", SearchOption.AllDirectories) : Array.Empty<string>())
				.OrderByDescending(p => File.GetLastWriteTime(p))
				.ToList();

			foreach (var savePath in savePaths)
			{
				games.Add(savePath);

				// Create the item manually so the click handlers can refer to itself
				// This simplifies the rename handling (only needs to update ItemKey)
				var item = gameTemplate.Clone() as ScrollItemWidget;
				item.ItemKey = savePath;
				item.IsVisible = () => !usesArchiveLayout || archivePageItems.Contains(item);
				item.IsSelected = () => selectedSave == item.ItemKey;
				item.IsDisabled = () => Busy;
				item.OnClick = () => Select(item.ItemKey);

				if (isSavePanel)
					item.OnDoubleClick = () => Save(world);
				else
					item.OnDoubleClick = Load;

				var label = item.Get<LabelWithTooltipWidget>("TITLE");
				BindSaveTitle(label, () => Path.GetFileNameWithoutExtension(item.ItemKey));

				var date = File.GetLastWriteTime(savePath).ToString("MM-dd HH:mm", CultureInfo.CurrentCulture);
				item.Get<LabelWidget>("DATE").GetText = () => date;

				if (usesArchiveLayout)
				{
					var preview = item.Get<MapPreviewWidget>("CARD_MAP");
					preview.Preview = () => archivePreviews.GetValueOrDefault(item);
					preview.IsVisible = () => HasMapPreview(preview.Preview());
					var battle = item.Get<ImageWidget>("BATTLEFIELD");
					battle.GetSprite = () => battlefieldPreviews.GetValueOrDefault(item);
					battle.IsVisible = () => battle.GetSprite() != null;
					var fallback = item.Get<LabelWidget>("CARD_FALLBACK");
					fallback.IsVisible = () => !battle.IsVisible() && !preview.IsVisible();
					fallback.GetText = () => WidgetUtils.TruncateText(
						FluentProvider.GetMessage("label-gamesave-browser-preview-unavailable"),
						Math.Max(1, fallback.Bounds.Width), Game.Renderer.Fonts[fallback.Font]);
				}
				gameList.AddChild(item);
			}
		}

		static void BindSaveTitle(LabelWithTooltipWidget label, Func<string> getTitle)
		{
			// Responsive layout and font selection can run after items are populated.
			// Measure the current bounds/font instead of retaining a stale truncation.
			label.GetText = () => WidgetUtils.TruncateText(getTitle(), Math.Max(1, label.Bounds.Width),
				Game.Renderer.Fonts[label.Font]);
			label.GetTooltipText = getTitle;
		}

		bool MatchesSaveSearch(string path)
		{
			return string.IsNullOrWhiteSpace(search?.Text) ||
				Path.GetFileNameWithoutExtension(path).Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase);
		}

		void ApplySaveFilter()
		{
			if (selectedSave == null || !MatchesSaveSearch(selectedSave))
				Select(games.FirstOrDefault(MatchesSaveSearch));
			if (usesArchiveLayout)
				LayoutArchiveRows();
		}

		void Rename(string newName)
		{
			try
			{
				var oldPath = selectedSave;
				var newPath = Path.Combine(Path.GetDirectoryName(oldPath), newName + ".orasav");
				File.Move(oldPath, newPath);
				SaveGalleryPreview.Rename(oldPath, newPath);

				games[games.IndexOf(oldPath)] = newPath;
				foreach (var c in gameList.Children)
				{
					if (c is not ScrollItemWidget item || item.ItemKey != oldPath)
						continue;

					item.ItemKey = newPath;
					BindSaveTitle(item.Get<LabelWithTooltipWidget>("TITLE"), () => Path.GetFileNameWithoutExtension(item.ItemKey));
				}

				if (selectedSave == oldPath)
					Select(newPath);
				ApplySaveFilter();
			}
			catch (Exception ex)
			{
				Console.WriteLine(ex);
				Log.Write("debug", ex.ToString());
			}
		}

		void Delete(string savePath)
		{
			try
			{
				File.Delete(savePath);
				SaveGalleryPreview.Delete(savePath);
			}
			catch (Exception ex)
			{
				TextNotificationsManager.Debug(FluentProvider.GetMessage(SaveDeletionFailed, "savePath", savePath));
				Log.Write("debug", ex.ToString());
				return;
			}

			if (savePath == selectedSave)
				Select(null);

			var item = gameList.Children
				.Select(c => c as ScrollItemWidget)
				.FirstOrDefault(c => c.ItemKey == savePath);

			gameList.RemoveChild(item);
			archivePreviews.Remove(item);
			games.Remove(savePath);
		}

		void SelectFirstVisible()
		{
			Select(isSavePanel ? null : games.FirstOrDefault(MatchesSaveSearch));
			if (usesArchiveLayout)
				LayoutArchiveRows();

			if (isSavePanel)
			{
				if (!Platform.IsTouchFirst)
					saveTextField.TakeKeyboardFocus();
				saveTextField.CursorPosition = saveTextField.Text.Length;
			}
		}

		void Select(string savePath)
		{
			selectedSave = savePath;
			selectedMap = savePath != null && usesArchiveLayout
				? ResolveArchivePreview(gameList.Children.OfType<ScrollItemWidget>().FirstOrDefault(item => item.ItemKey == savePath))
				: null;
			if (isSavePanel)
			{
				saveTextField.Text = savePath == null ? defaultSaveFilename : Path.GetFileNameWithoutExtension(savePath);
				saveTextField.CursorPosition = saveTextField.Text.Length;
			}
		}

		async void ShareSelected()
		{
			if (selectedSave == null || sharing || saving || PresentSaveShare == null)
				return;

			sharing = true;
			try
			{
				var settings = GameSave.ReadPreviewSettings(selectedSave);
				var map = modData.MapCache[settings.Map];
				if (map.Status != MapStatus.Available)
				{
					ShowLoadError("notification-save-map-unavailable");
					return;
				}
				await ShareCopyAsync(selectedSave, path => disposed ? Task.CompletedTask : PresentSaveShare(path), map.Package, modData.Manifest.Id, modData.UserContentStorageVersion);
			}
			catch (Exception ex)
			{
				Log.Write("debug", ex.ToString());
				Game.RunAfterTick(() =>
				{
					if (!disposed && Ui.CurrentWindow() == panel)
						ShowLoadError("notification-save-share-failed");
				});
			}
			finally
			{
				Game.RunAfterTick(() => sharing = false);
			}
		}

		internal static async Task ShareCopyAsync(string source, Func<string, Task> present, OpenRA.FileSystem.IReadOnlyPackage map = null, string mod = "ra2", string storage = "nukehour-storage-v1")
		{
			var directory = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "nukehour-share-" + Guid.NewGuid().ToString("N")));
			var copy = Path.Combine(directory.FullName, Path.GetFileName(source) + (map == null ? "" : ".zip"));
			try
			{
				await Task.Run(() =>
				{
					if (map == null) File.Copy(source, copy);
					else GameSavePackage.Export(source, map, copy, mod, storage);
				});
				await present(copy);
			}
			finally
			{
				try
				{
					File.Delete(copy);
					directory.Delete();
				}
				catch (Exception e) when (e is IOException or UnauthorizedAccessException)
				{
					Log.Write("debug", $"Temporary save export cleanup failed: {e.Message}");
				}
			}
		}

		void Load()
		{
			if (Busy || selectedSave == null)
				return;

			// Parse the save to find the map UID
			Session.Global settings;
			try
			{
				settings = GameSave.ReadPreviewSettings(selectedSave);
			}
			catch (Exception ex)
			{
				Log.Write("debug", ex.ToString());
				ShowLoadError("notification-save-load-failed");
				return;
			}
			var map = modData.MapCache[settings.Map];
			if (map.Status != MapStatus.Available)
			{
				ShowLoadError("notification-save-map-unavailable");
				return;
			}

			loading = true;
			SaveProgressPresentation.Begin(true, Path.GetFileNameWithoutExtension(selectedSave), selectedSave);

			var orders = new List<Order>()
			{
				Order.FromTargetString("LoadGameSave", Path.GetFileName(selectedSave), true),
				Order.Command($"state {Session.ClientState.Ready}")
			};

			try
			{
				Game.CreateAndStartLocalServer(map.Uid, orders, settings.Skirmish, Path.GetFileNameWithoutExtension(selectedSave), selectedSave);
			}
			catch (Exception ex)
			{
				loading = false;
				Log.Write("debug", ex.ToString());
				ShowLoadError("notification-save-load-failed");
			}
		}

		void OnConnectionStateChanged(OrderManager manager, string password, NetworkConnection connection)
		{
			if (!loading || connection.ConnectionState != ConnectionState.NotConnected)
				return;

			loading = false;
			Game.Disconnect();
			ShowLoadError("notification-save-load-failed");
		}

		void ShowLoadError(string message)
		{
			GameSaveProgress.Cancel();
			ConfirmationDialogs.ButtonPrompt(modData, "dialog-save-error-title", message,
				onConfirm: () => { }, confirmText: "button-back");
		}

		void Save(World world)
		{
			if (saving)
				return;
			if (world.WorldActor.TraitOrDefault<GameSaveSnapshotProvider>() != null &&
				!GameSaveSnapshotProvider.SupportsRuntimeState(world))
			{
				ShowLoadError(ScriptedMapSaveUnsupported);
				return;
			}
			var filename = saveTextField.Text + ".orasav";
			var testPath = Path.Combine(
				Platform.SupportDir,
				"Saves",
				modData.Manifest.Id,
				modData.UserContentStorageVersion,
				filename);

			void Inner()
			{
				saving = true;
				savedSuccessfully = false;
				savingPath = testPath;
				try { capturedBattlefield = Game.Renderer.CaptureBattlefieldThumbnail(SaveGalleryPreview.Width, SaveGalleryPreview.Height); }
				catch (Exception ex) { Log.Write("debug", $"Battlefield capture unavailable: {ex.Message}"); }
				SaveProgressPresentation.Begin(false, saveTextField.Text, selectedSave, capturedBattlefield);
				try
				{
					world.RequestGameSave(filename);
				}
				catch (Exception ex)
				{
					Log.Write("debug", ex.ToString());
					OnSaveCompleted(false);
				}
			}

			if (File.Exists(testPath))
			{
				ConfirmationDialogs.ButtonPrompt(modData,
					title: OverwriteSaveTitle,
					text: OverwriteSavePrompt,
					textArguments: new object[] { "file", saveTextField.Text },
					onConfirm: Inner,
					confirmText: OverwriteSaveAccept,
					onCancel: () => { });
			}
			else
				Inner();
		}

		void OnSaveCompleted(bool success)
		{
			if (!saving)
				return;
			saving = false;
			if (success)
				SaveGalleryPreview.Write(savingPath, capturedBattlefield);
			capturedBattlefield = null;
			if (!success)
			{
				GameSaveProgress.Cancel();
				ShowLoadError(GameSaveProgress.StorageFailure ? "notification-save-storage-failed" : "notification-save-write-failed");
				return;
			}
			savedSuccessfully = true;
			refreshGames();
			if (usesArchiveLayout) LayoutArchive();
			Select(savingPath);
		}

		void OnGameStart()
		{
			Ui.CloseWindow();
			onStart();
		}

		bool disposed;
		protected override void Dispose(bool disposing)
		{
			if (disposing && !disposed)
			{
				disposed = true;
				foreach (var sprite in battlefieldPreviews.Values)
					sprite?.Sheet.Dispose();
				battlefieldPreviews.Clear();
				currentBattlefield?.Sheet.Dispose();
				currentBattlefield = null;
				Game.BeforeGameStart -= OnGameStart;
				Game.ConnectionStateChanged -= OnConnectionStateChanged;
				if (saveWorld != null)
					saveWorld.GameSaveCompleted -= OnSaveCompleted;
			}

			base.Dispose(disposing);
		}

		public static bool IsLoadPanelEnabled(Manifest mod)
		{
			var baseSavePath = Path.Combine(Platform.SupportDir, "Saves", mod.Id, Game.ModData != null && Game.ModData.Manifest.Id == mod.Id ? Game.ModData.UserContentStorageVersion : mod.Metadata.Version);
			if (!Directory.Exists(baseSavePath))
				return false;

			return Directory.GetFiles(baseSavePath, "*.orasav", SearchOption.AllDirectories).Length > 0;
		}
	}
}
