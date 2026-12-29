using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.IO;
using System.Threading.Tasks;
using OpenRA.Mods;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public partial class LobbyLogic
	{
		DropDownButtonWidget modLibraryButton;
		WidgetBounds modMapFullBounds, modMapSplitBounds;
		bool modMapBoundsKnown;
		bool modLibraryReading;
		void InitializeModLibrary()
		{
			var mapButton = lobby.GetOrNull<ButtonWidget>("CHANGEMAP_BUTTON");
			if (mapButton == null || modData.Manifest.Id != "ra2" || modData.Manifest.IsClassicYuri) return;
			modLibraryButton = new DropDownButtonWidget(modData)
			{
				Id = "ROOM_MOD_SELECTOR", Font = mapButton.Font, Background = mapButton.Background,
				HideArrow = true, ConsumeDisabledInput = true,
				PreferPopupAbove = true,
				GetPopupSafeBounds = () => IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution).SafeBounds,
				PreparePanel = popup => LobbyPositionPickerLayout.Prepare((ScrollPanelWidget)popup,
					IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution), Platform.IsIOS),
				GetText = () => orderManager.RoomMods.DownloadPercent is int percent ? PosterText("mod-downloading") + $" {percent}%" :
					orderManager.RoomMods.Missing ? PosterText("mod-download") : orderManager.RoomMods.Busy ? PosterText("mod-syncing") : orderManager.RoomMods.SelectedId.Length == 0 ? PosterText("base-game") : orderManager.RoomMods.SelectedName,
				IsVisible = () => mapButton.IsVisible() && !PosterScene && panel != PanelType.Options,
				IsDisabled = () => !orderManager.RoomMods.Supported || modLibraryReading ||
					(!orderManager.RoomMods.Missing && (!Game.IsHost || orderManager.LocalClient?.IsReady == true || !orderManager.RoomMods.CanSelect))
			};
			modLibraryButton.OnClick = () =>
			{
				if (orderManager.RoomMods.Missing) { orderManager.RoomMods.Download(); return; }
				ReadModLibrary();
			};
			mapButton.Parent.AddChild(modLibraryButton);
			orderManager.RoomMods.Changed += ModLibraryChanged;
		}
		void ModLibraryChanged()
		{
			InvalidateStartStatus();
			var status = orderManager.RoomMods.Status;
			if (status.Length > 0 && !orderManager.RoomMods.StatusIsDownloadProgress) TextNotificationsManager.AddSystemLine(status);
		}
		void ReadModLibrary()
		{
			if (modLibraryReading) return; modLibraryReading = true;
			ModIoQueue.Run(() => ModPackageLibrary.Open(Platform.SupportDir).ReadCatalog()).ContinueWith(task => Game.RunAfterTick(() =>
			{
				modLibraryReading = false; if (disposed) return;
				if (task.IsFaulted) { TextNotificationsManager.AddSystemLine(task.Exception.GetBaseException().Message); return; }
				var choices = new List<DropDownOption> { new() { Title = PosterText("base-game"), IsSelected = () => orderManager.RoomMods.SelectedId == "", OnClick = () => orderManager.RoomMods.Select(null) } };
				foreach (var package in task.Result.Where(p => p.Modes.Contains(skirmishMode ? "skirmish" : "multiplayer")))
				{
					var entry = package;
					choices.Add(new DropDownOption { Title = ModPackageDisplayName.Resolve(entry.Name, FluentProvider.CurrentLanguage),
						Detail = string.Join(" · ", new[] { entry.Version, ModPackageDisplayName.Resolve(entry.Description, FluentProvider.CurrentLanguage) }.Where(value => !string.IsNullOrWhiteSpace(value))),
						PreviewPath = entry.Preview == "preview.png" ? Path.Combine(entry.InstallPath, entry.Preview) : null,
						IsSelected = () => orderManager.RoomMods.SelectedDigest == entry.PackageDigest, OnClick = () => orderManager.RoomMods.Select(entry) });
				}
				var selectableCount = choices.Count;
				if (Platform.CurrentPlatform == PlatformType.OSX)
					choices.Add(new DropDownOption { Title = PosterText("import-mod"), IsSelected = () => false, OnClick = ImportMacMod });
				else if (Platform.IsIOS)
					choices.Add(new DropDownOption { Title = PosterText("manage-import-mod"), IsSelected = () => false, OnClick = () => Game.OpenContentManagement() });
				if (posterRoot != null && PosterScene)
				{
					ShowPosterModLibrary(choices, selectableCount);
					return;
				}
				modLibraryButton.ShowDropDown("LABEL_DROPDOWN_TEMPLATE", 320, choices, (option, template) =>
				{
					var item = ScrollItemWidget.Setup(template, option.IsSelected, option.OnClick);
					var label = item.Get<LabelWidget>("LABEL");
					label.GetText = () => WidgetUtils.TruncateText(option.Title,
						Math.Max(1, label.Bounds.Width), Game.Renderer.Fonts[label.Font]);
					return item;
				});
			}));
		}
		void ImportMacMod()
		{
			if (Platform.CurrentPlatform != PlatformType.OSX || modLibraryReading) return;
			modLibraryReading = true;
			ModIoQueue.Run(() =>
			{
				var start = new ProcessStartInfo("/usr/bin/osascript") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
				start.ArgumentList.Add("-e"); start.ArgumentList.Add("POSIX path of (choose file with prompt \"选择 .nhmod 或标准 Mod ZIP 文件\")");
				using var process = Process.Start(start);
				var path = process.StandardOutput.ReadToEnd().Trim(); process.WaitForExit();
				if (process.ExitCode != 0 || path.Length == 0) return "";
				var package = ModPackageLibrary.Import(Platform.SupportDir, path);
				return "已导入 " + package.Name.Values.First();
			}).ContinueWith(task => Game.RunAfterTick(() =>
			{
				modLibraryReading = false; if (disposed) return;
				TextNotificationsManager.AddSystemLine(task.IsFaulted ? task.Exception.GetBaseException().Message : task.Result);
			}));
		}
		void LayoutModLibrary()
		{
			if (modLibraryButton == null) return;
			if (PosterScene || panel == PanelType.Options) return;
			var button = lobby.Get<ButtonWidget>("CHANGEMAP_BUTTON");
			if (!modMapBoundsKnown || !button.Bounds.Equals(modMapSplitBounds)) { modMapFullBounds = button.Bounds; modMapBoundsKnown = true; }
			var full = modMapFullBounds; var half = Math.Max(1, (full.Width - 4) / 2);
			button.Bounds = modMapSplitBounds = new WidgetBounds(full.X, full.Y, half, full.Height);
			modLibraryButton.Bounds = new WidgetBounds(full.X + half + 4, full.Y, full.Width - half - 4, full.Height);
			modLibraryButton.Background = button.Background; modLibraryButton.Font = button.Font;
		}
	}
}
