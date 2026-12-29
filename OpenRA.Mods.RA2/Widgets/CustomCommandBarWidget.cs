#region Copyright & License Information
/*
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Mods.Common.Widgets.Logic.Ingame;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Widgets
{
	public class CustomCommandBarWidget : BackgroundWidget, IIosViewportControlsObstacle, IIndependentTouchInput, ICustomViewportActionsOwner
	{
		public bool IsEditingControls => editMode;
		public Rectangle ControlPlacementBounds => touchAvailableBounds;
		const int Pad = 6;
		const int Gap = 2;
		const int ExpandedButtonHeight = 52;
		const int DesktopCompactButtonHeight = 28;
		const int DesktopCompactButtonWidth = 34;
		const int TouchCompactButtonSize = 44;
		const int EditDeadzone = 8;
		const int RowGap = 6;
		const int EditButtonWidth = 72;
		const int DesktopCollapseButtonWidth = 34;

		readonly Dictionary<string, ButtonWidget> buttons = new();
		readonly Dictionary<string, Action> originalClicks = new();
		readonly Dictionary<string, Action<MouseInput>> originalMouseDowns = new();
		readonly Dictionary<string, Action<MouseInput>> originalFocusReleased = new();
		readonly Dictionary<string, Action<KeyInput>> originalKeyPresses = new();
		readonly Dictionary<string, LabelWidget> labels = new();
		readonly Dictionary<string, ImageWidget> icons = new();

		List<string> visibleOrder = new();
		List<string> ringOrder = new();
		readonly Dictionary<string, Rectangle> ringBounds = new();
		Rectangle ringDropBounds;
		Rectangle trayDropBounds;
		int trayPage;
		bool customizedTouchLayout;
		int maximumRailSlots = int.MaxValue;
		ButtonWidget trayPrevious, trayNext;
		public bool OwnsViewportActions => setupDone && UseTouchLayout;
		bool editMode;

		internal bool IsEditingLayout => editMode;
		bool testEditorOpened;
		bool expanded;
		bool setupDone;
		string lastTouchSkin;
		string countryPanel;
		bool lastTouchExpanded;
		bool touchLayoutInitialized;
		bool? lastTouchCtrlEnabled;
		int lastTouchLandingSelectionHash = -1;
		bool lastTouchLandingAvailable;
		Size lastTouchResolution;
		Size lastTouchNativePointSize;
		Rectangle lastTouchSafeBounds;
		int lastTouchJoystickPoints;
		Rectangle touchViewportObstacle;
		readonly List<Rectangle> touchPanelBounds = new();
		readonly List<Rectangle> touchActivePanelBounds = new();
		public Rectangle ViewportObstacleBounds => touchLayoutInitialized ? touchViewportObstacle : RenderBounds;

		public Rectangle? ViewportObstacleFor(IosScreenSnapshot snapshot)
		{
			// The joystick can tick first during an iPad window resize. Its saved
			// placement bounds and the footer must come from the same layout pass.
			if (ShouldRefreshTouchLayout(true, touchLayoutInitialized, lastTouchResolution,
				lastTouchNativePointSize, lastTouchSafeBounds, snapshot) ||
				lastLeftHandedMode != (Game.Settings?.Game?.LeftHandedMode ?? false))
				return null;

			return touchViewportObstacle;
		}

		readonly TouchCommandBarDrag touchBarDrag = new();
		bool lastLeftHandedMode;
		int2? touchPosition;
		int2? touchPositionBeforeDrag;
		int2 touchBarDragOrigin;
		Rectangle touchAvailableBounds;

		string dragId;
		int2 dragStart;
		bool dragMoved;

		ButtonWidget editButton;
		ButtonWidget collapseButton;
		ImageWidget collapseIcon;
		ImageWidget editIcon;
		LabelWidget editHint;
		MacCommandDock macDock;
		readonly World world;

		[ObjectCreator.UseCtor]
		public CustomCommandBarWidget(World world) : this()
		{
			this.world = world;
		}

		public CustomCommandBarWidget()
		{
			IsVisible = () => !Platform.IsIOS || IosFloatingControlsPreferences.Visible;
		}

		void EnsureSetup()
		{
			if (setupDone)
				return;

			var slots = GetOrNull("COMMAND_SLOTS");
			if (slots == null)
				return;

			foreach (var def in CommandBarCatalog.All)
			{
				var button = slots.GetOrNull<ButtonWidget>(def.Id);
				if (button == null)
					continue;

				buttons[def.Id] = button;
				labels[def.Id] = button.GetOrNull<LabelWidget>("LABEL");
				icons[def.Id] = button.GetOrNull<ImageWidget>("ICON");
			}

			if (UseTouchLayout)
			{
				var actions = Ui.Root.GetOrNull("IOS_VIEWPORT_ACTIONS");
				foreach (var id in new[] { "DEPLOY", "SELECT_TYPE", "FORCE_ATTACK" })
				{
					var action = actions?.GetOrNull<ButtonWidget>(id);
					if (action == null) continue;
					if (buttons.TryGetValue(id, out var duplicate))
					{
						action.Key = duplicate.Key;
						action.DisableKeyRepeat = duplicate.DisableKeyRepeat;
						slots.RemoveChild(duplicate);
					}
					actions.Children.Remove(action);
					slots.AddChild(action);
					buttons[id] = action;
					labels[id] = action.GetOrNull<LabelWidget>("LABEL");
					icons[id] = action.GetOrNull<ImageWidget>("ICON");
				}
				trayPrevious = new ButtonWidget(Game.ModData) { Text = "‹", Background = "", DisableKeySound = true };
				trayNext = new ButtonWidget(Game.ModData) { Text = "›", Background = "", DisableKeySound = true };
				trayPrevious.GetText = () => "‹"; trayNext.GetText = () => "›";
				trayPrevious.OnClick = () => { trayPage = Math.Max(0, trayPage - 1); ApplyLayout(true); };
				trayNext.OnClick = () => { trayPage++; ApplyLayout(true); };
				AddChild(trayPrevious); AddChild(trayNext);
			}

			if (buttons.Count == 0)
				return;

			editButton = GetOrNull<ButtonWidget>("EDIT_TOGGLE");
			collapseButton = GetOrNull<ButtonWidget>("COLLAPSE_TOGGLE");
			editHint = GetOrNull<LabelWidget>("EDIT_HINT");

			if (MacCommandDockLayout.Enabled(Platform.CurrentPlatform) && collapseButton != null)
			{
				// Dock construction refreshes tooltips, which re-enters mouse handling.
				// Publish the setup guard before that callback to prevent recursive construction.
				setupDone = true;
				try
				{
					macDock = new MacCommandDock(this, buttons, collapseButton, editButton, editHint, world);
				}
				catch
				{
					setupDone = false;
					throw;
				}
				return;
			}

			if (editButton != null)
			{
				editButton.OnClick = ToggleEditMode;
				editButton.IsHighlighted = () => editMode;
				editIcon = editButton.GetOrNull<ImageWidget>("ICON");
				if (editIcon != null)
				{
					editIcon.IsVisible = () => UseTouchLayout;
					editIcon.GetImageName = () => TouchFactionSkin.Active;
					var desktopText = editButton.GetText;
					editButton.GetText = () => UseTouchLayout ? string.Empty : desktopText();
				}
			}

			if (collapseButton != null)
			{
				collapseIcon = collapseButton.GetOrNull<ImageWidget>("ICON");
				collapseButton.OnClick = ToggleExpanded;
				collapseButton.IsHighlighted = () => !expanded;
				collapseButton.GetText = () => "";
				if (collapseIcon != null)
					collapseIcon.GetImageName = () => expanded ? "collapse" : "expand";
				collapseButton.GetTooltipText = () => expanded
					? FluentProvider.GetMessage("button-command-bar-collapse.tooltip")
					: FluentProvider.GetMessage("button-command-bar-expand.tooltip");
			}

			if (UseTouchLayout)
				foreach (var button in TouchChromeButtons())
					button.OnLongPress ??= () => { if (!editMode) ToggleEditMode(); };

			var prefs = CommandBarPreferences.Load();
			visibleOrder = CommandBarLayoutPolicy.NormalizeVisibleOrder(
				prefs.VisibleOrder, UseTouchLayout, prefs.Version).Where(id => buttons.ContainsKey(id)).ToList();
			if (!UseTouchLayout && visibleOrder.Count == 0)
				visibleOrder = CommandBarLayoutPolicy.NormalizeVisibleOrder(
					CommandBarCatalog.DefaultVisibleIds(), UseTouchLayout, CommandBarLayoutPolicy.CurrentVersion)
					.Where(id => buttons.ContainsKey(id)).ToList();

			customizedTouchLayout = prefs.Customized;
			ringOrder = prefs.RingOrder.Where(buttons.ContainsKey).ToList();
			if (UseTouchLayout)
				visibleOrder.RemoveAll(ringOrder.Contains);

			if (UseTouchLayout)
			{
				foreach (var pair in icons)
					if (pair.Value != null)
						if (!buttons[pair.Key].Children.OfType<ButtonActivationOverlayWidget>().Any())
							buttons[pair.Key].AddChild(new ButtonActivationOverlayWidget(buttons[pair.Key], pair.Value, () => TouchFactionSkin.Active));
				if (collapseIcon != null)
					if (!collapseButton.Children.OfType<ButtonActivationOverlayWidget>().Any())
						collapseButton.AddChild(new ButtonActivationOverlayWidget(collapseButton, collapseIcon, () => TouchFactionSkin.Active));
				if (editIcon != null)
					if (!editButton.Children.OfType<ButtonActivationOverlayWidget>().Any())
						editButton.AddChild(new ButtonActivationOverlayWidget(editButton, editIcon, () => TouchFactionSkin.Active));
			}

			expanded = prefs.Expanded;
			touchPosition = prefs.TouchPosition;

			setupDone = true;
			ApplyLayout(false);
		}

		void ToggleExpanded()
		{
			if (editMode)
				ExitEditMode(true);

			expanded = !expanded;
			CommandBarPreferences.Save(visibleOrder, expanded, ringOrder: ringOrder, customized: customizedTouchLayout);
			ApplyLayout(false);
		}

		void ToggleEditMode()
		{
			if (!expanded)
			{
				expanded = true;
				CommandBarPreferences.Save(visibleOrder, expanded, ringOrder: ringOrder, customized: customizedTouchLayout);
			}

			if (editMode)
				ExitEditMode(true);
			else
				EnterEditMode();
		}

		readonly Dictionary<string, Func<bool>> originalDisabled = new();

		void EnterEditMode()
		{
			editMode = true;
			foreach (var kv in buttons)
			{
				originalClicks[kv.Key] = kv.Value.OnClick;
				originalDisabled[kv.Key] = kv.Value.IsDisabled;
				if (UseTouchLayout) kv.Value.IsDisabled = () => false;
				originalMouseDowns[kv.Key] = kv.Value.OnMouseDown;
				originalFocusReleased[kv.Key] = kv.Value.OnFocusReleased;
				originalKeyPresses[kv.Key] = kv.Value.OnKeyPress;

				var id = kv.Key;
				kv.Value.OnMouseDown = _ =>
				{
					dragId = id;
					dragStart = Viewport.LastMousePos;
					dragMoved = false;
				};
				kv.Value.OnClick = () =>
				{
					if (!UseTouchLayout && !dragMoved)
						ToggleSlot(id);
				};
				if (UseTouchLayout)
					kv.Value.OnKeyPress = _ => { };
				kv.Value.OnFocusReleased = input =>
				{
					if (!UseTouchLayout || !editMode || dragId != id)
						return;

					if (input.Event == MouseInputEvent.Up && dragMoved)
					{
						if (CommitTouchDrop(id, input.Location))
						{
							customizedTouchLayout = true;
							CommandBarPreferences.Save(visibleOrder, expanded, ringOrder: ringOrder, customized: true);
						}
					}

					dragId = null;
					dragMoved = false;
					ApplyLayout(editMode);
				};
			}

			ApplyLayout(true);
		}

		void ExitEditMode(bool save)
		{
			editMode = false;
			dragId = null;
			dragMoved = false;

			foreach (var kv in buttons)
			{
				if (originalDisabled.TryGetValue(kv.Key, out var disabled))
					kv.Value.IsDisabled = disabled;
				if (originalClicks.TryGetValue(kv.Key, out var click))
					kv.Value.OnClick = click;
				if (originalMouseDowns.TryGetValue(kv.Key, out var down))
					kv.Value.OnMouseDown = down;
				if (originalFocusReleased.TryGetValue(kv.Key, out var released))
					kv.Value.OnFocusReleased = released;
				if (originalKeyPresses.TryGetValue(kv.Key, out var keyPress))
					kv.Value.OnKeyPress = keyPress;
			}

			originalDisabled.Clear();
			originalClicks.Clear();
			originalMouseDowns.Clear();
			originalFocusReleased.Clear();
			originalKeyPresses.Clear();

			if (save)
				CommandBarPreferences.Save(visibleOrder, expanded, ringOrder: ringOrder, customized: customizedTouchLayout);

			ApplyLayout(false);
		}

		void ToggleSlot(string id)
		{
			if (visibleOrder.Contains(id))
			{
				if (!CommandBarLayoutPolicy.CanHide(id, UseTouchLayout))
					return;

								visibleOrder.Remove(id);
			}
			else
			{
				ringOrder.Remove(id);
				visibleOrder.Add(id);
			}

			ApplyLayout(true);
		}

		IEnumerable<string> HiddenIds()
		{
			return CommandBarLayoutPolicy.AvailableIds(CommandBarCatalog.All.Select(s => s.Id), UseTouchLayout)
				.Where(id => buttons.ContainsKey(id) && !visibleOrder.Contains(id) && !ringOrder.Contains(id));
		}

		static readonly string[] DesktopCompactIds =
		{
			"ATTACK_MOVE", "FORCE_MOVE", "FORCE_ATTACK", "GUARD",
			"DEPLOY", "SCATTER", "REPAIR", "AUTO_REPAIR", "SELL", "BEACON", "STOP", "QUEUE_ORDERS",
			"STANCE_ATTACKANYTHING", "STANCE_DEFEND", "STANCE_RETURNFIRE", "STANCE_HOLDFIRE"
		};

		static readonly string[] TouchCompactIds =
		{
			"CTRL_TOGGLE", "GROUP_01", "GROUP_02", "GROUP_03", "GROUP_04", "GROUP_05", "PRODUCTION_X5",
			"QUEUE_ORDERS", "AUTO_REPAIR", "SELL", "BEACON", "STOP", "CYCLE_BASE", "DESELECT"
		};

		static bool UseTouchLayout => OperatingSystem.IsIOS();
		static int CompactButtonHeight => UseTouchLayout ? TouchCompactButtonSize : DesktopCompactButtonHeight;
		static int CompactButtonWidth => UseTouchLayout ? TouchCompactButtonSize : DesktopCompactButtonWidth;
		static int CollapseButtonWidth => UseTouchLayout ? TouchCompactButtonSize : DesktopCollapseButtonWidth;

		public static string PanelBackgroundFor(bool isIos, bool expanded, string skin) =>
			isIos ? expanded ? TouchFactionSkin.QuickbarPanelCollection(skin, true) : string.Empty :
			expanded ? "commandbar-panel" : "commandbar-panel-compact";

		public static bool ShowTouchPanel(bool iconsOnly, bool editing) => editing || !iconsOnly;

		static string NormalizeTouchSkin(string skin) =>
			skin is "allies" or "soviets" or "yuri" ? skin : "allies";

		public static string EditorPanelBackgroundFor(bool isIos, bool editing, bool expanded, string skin) =>
			isIos && editing && expanded ? "ios-quickbar-editor-panel-" + NormalizeTouchSkin(skin) + "-v1" :
			PanelBackgroundFor(isIos, expanded, skin);

		public static string ButtonBackgroundFor(bool isIos, string desktopBackground, string skin) =>
			isIos ? string.Empty : desktopBackground;

		public static string TouchSlotBackgroundFor(
			bool isIos, string id, string desktopBackground, string skin) =>
			ButtonBackgroundFor(isIos, desktopBackground, skin);

		public static string TouchCtrlBackgroundFor(bool enabled, string skin) =>
			string.Empty; // Normal/latched chrome is part of the circular icon itself.

		public static bool UsesRecreatedTouchCandidateIcon(string id) =>
			!TouchCompactIds.Contains(id) && id is not "DEPLOY" and not "SELECT_TYPE" and not "FORCE_ATTACK";

		public static string TouchIconCollectionFor(string id, string skin) =>
			id is "SELL" or "BEACON" or "AUTO_REPAIR" or "BUY_CRATE" ? "commandbar-round-" + NormalizeTouchSkin(skin) :
			id == "DESELECT" ? "commandbar-deselect-" + NormalizeTouchSkin(skin) :
			UsesRecreatedTouchCandidateIcon(id) ? "ios-quickbar-candidates-" + NormalizeTouchSkin(skin) + "-v2" :
			id is "DEPLOY" or "SELECT_TYPE" or "FORCE_ATTACK" ? TouchFactionSkin.ActionCollection(skin) :
			id == "CTRL_TOGGLE" ? TouchFactionSkin.ActionCollection(skin).Replace("actions-", "ctrl-", StringComparison.Ordinal) :
			id is "STOP" or "CYCLE_BASE" ? TouchUtilityIconCollectionFor(skin) :
			TouchFactionSkin.CommandGlyphCollection(skin);

		public static string TouchIconNameFor(string id, string defaultImageName) => id switch
		{
			"CANCEL_BUILD" => "cancel-build",
			"ESCAPE" => "escape",
			"DESELECT" => "deselect",
			"SELECT_BY_TYPE" => "select-type",
			_ => defaultImageName
		};

		public static string TouchUtilityIconCollectionFor(string skin) =>
			TouchFactionSkin.QuickbarToggleCollection(skin).Replace(
				"ios-touch-quickbar-toggle-", "mobile-quickbar-actions-", StringComparison.Ordinal) + "-v6";

		public static string ToggleCollectionFor(bool isIos, string desktopCollection, string skin) =>
			isIos ? TouchUtilityIconCollectionFor(skin) : desktopCollection;

		public static bool ShouldRefreshTouchChrome(
			bool isIos, string previousSkin, bool previousExpanded, string skin, bool expanded) =>
			isIos && (previousSkin != skin || previousExpanded != expanded);

		public static bool ShouldRefreshTouchLayout(
			bool isIos,
			bool initialized,
			Size previousResolution,
			Size previousNativePointSize,
			Rectangle previousSafeBounds,
			IosScreenSnapshot snapshot) =>
			isIos && (!initialized ||
				previousResolution != snapshot.EffectiveSize ||
				previousNativePointSize != snapshot.NativePointSize ||
				previousSafeBounds != snapshot.SafeBounds);

		public static void ApplyTouchChromeToTargets<T>(
			string skin,
			bool expanded,
			IEnumerable<T> buttons,
			Action<string> applyPanelBackground,
			Action<T, string> applyButtonBackground,
			Action<string> applyToggleCollection)
		{
			if (buttons == null)
				throw new ArgumentNullException(nameof(buttons));
			if (applyPanelBackground == null)
				throw new ArgumentNullException(nameof(applyPanelBackground));
			if (applyButtonBackground == null)
				throw new ArgumentNullException(nameof(applyButtonBackground));
			if (applyToggleCollection == null)
				throw new ArgumentNullException(nameof(applyToggleCollection));

			applyPanelBackground(PanelBackgroundFor(true, expanded, skin));
			var buttonBackground = string.Empty;
			foreach (var button in buttons)
				applyButtonBackground(button, buttonBackground);
			applyToggleCollection(ToggleCollectionFor(true, null, skin));
		}

		public static IEnumerable<T> TouchChromeTargets<T>(
			IEnumerable<T> slotButtons, T editButton, T collapseButton)
			where T : class
		{
			if (slotButtons == null)
				throw new ArgumentNullException(nameof(slotButtons));

			var targets = new List<T>(slotButtons);
			if (editButton != null)
				targets.Add(editButton);
			if (collapseButton != null)
				targets.Add(collapseButton);

			return targets;
		}

		int ButtonHeight => UseTouchLayout
			? TouchCommandBarSlotPolicy.Create(
				IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution, forTouchControls: true), "STOP", expanded).ButtonSize.Height
			: expanded ? ExpandedButtonHeight : CompactButtonHeight;

		int SlotWidth(string id)
		{
			return UseTouchLayout
				? TouchCommandBarSlotPolicy.Create(
					IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution, forTouchControls: true), id, expanded).ButtonSize.Width
				: expanded ? CommandBarCatalog.Get(id).Width : CompactButtonWidth;
		}

		IEnumerable<string> ActiveIds()
		{
			if (expanded)
				return CommandBarLayoutPolicy.AvailableIds(visibleOrder, UseTouchLayout);

			// Compact strip mirrors the classic unit-command bar.
			var compactIds = UseTouchLayout ? TouchCompactIds : DesktopCompactIds;
			var compact = compactIds.Where(id => buttons.ContainsKey(id) && visibleOrder.Contains(id)).ToList();
			if (compact.Count == 0)
				compact = compactIds.Where(id => buttons.ContainsKey(id)).ToList();

			return compact;
		}

		public override void Tick()
		{
			base.Tick();
			EnsureSetup();
			if (macDock != null)
			{
				macDock.Refresh();
				return;
			}
			if (setupDone)
				RefreshTouchChromeIfNeeded();
			if (setupDone && UseTouchLayout)
				RefreshTouchCtrlChrome();

			// Explicit device-test hook; normal launches never open or persist the editor.
			if (setupDone && UseTouchLayout && !testEditorOpened &&
				Environment.GetEnvironmentVariable("OPENRA_IOS_AUTOTEST_QUICKBAR_EDITOR") == "1")
			{
				testEditorOpened = true;
				expanded = true;
				EnterEditMode();
				foreach (var icon in icons.Values)
				{
					if (icon == null) continue;
					foreach (var suffix in new[] { "", "-highlighted" })
						ChromeProvider.GetImage(icon.GetImageCollection() + suffix, icon.GetImageName());
				}
				IosLoadStageJournal.Record("quickbar-editor-icons-validated", "skin=" + TouchFactionSkin.Active);
			}


			if (setupDone && UseTouchLayout)
			{
				var snapshot = IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution, forTouchControls: true);
				var landingChanged = false;
				if (world != null && lastTouchLandingSelectionHash != world.Selection.Hash)
				{
					lastTouchLandingSelectionHash = world.Selection.Hash;
					var landingAvailable = CommandBarLogic.HasGroundLandingSelection(world);
					landingChanged = lastTouchLandingAvailable != landingAvailable;
					lastTouchLandingAvailable = landingAvailable;
				}

				if (lastLeftHandedMode != Game.Settings.Game.LeftHandedMode || landingChanged || ShouldRefreshTouchLayout(
					true,
					touchLayoutInitialized,
					lastTouchResolution,
					lastTouchNativePointSize,
					lastTouchSafeBounds,
					snapshot) || lastTouchJoystickPoints != IosViewportControlsLayout.NormalizeJoystickPoints(Game.Settings.Game.IosVirtualJoystickSize))
				{
					CancelIndependentTouch();
					ApplyTouchLayout(snapshot, editMode);
				}
			}

			if (!setupDone || !editMode || dragId == null)
				return;

			if (UseTouchLayout)
			{
				if (!buttons.TryGetValue(dragId, out var touchButton) || !touchButton.HasMouseFocus)
					return;

				var touchMouse = Viewport.LastMousePos;
				if (!dragMoved && (touchMouse - dragStart).Length <= EditDeadzone)
					return;

				dragMoved = true;
				touchButton.Bounds.X = touchMouse.X - RenderOrigin.X - touchButton.Bounds.Width / 2;
				touchButton.Bounds.Y = touchMouse.Y - RenderOrigin.Y - touchButton.Bounds.Height / 2;
				return;
			}

			if (!buttons.TryGetValue(dragId, out var button) || !button.HasMouseFocus)
			{
				if (dragMoved)
					CommandBarPreferences.Save(visibleOrder, expanded, ringOrder: ringOrder, customized: customizedTouchLayout);
				dragId = null;
				dragMoved = false;
				ApplyLayout(editMode);
				return;
			}

			var mouse = Viewport.LastMousePos;
			if (!dragMoved && (mouse - dragStart).Length <= EditDeadzone)
				return;

			dragMoved = true;
			var localX = mouse.X - RenderOrigin.X;
			var onActiveRow = UseTouchLayout ? touchActivePanelBounds.Any(rect => rect.Contains(mouse)) :
				mouse.Y < RenderOrigin.Y + Pad + ButtonHeight + RowGap / 2;

			if (onActiveRow)
			{
				visibleOrder.Remove(dragId);
				var insertAt = UseTouchLayout ? InsertIndexFromTouchPoint(mouse) : InsertIndexFromLocalX(localX);
				visibleOrder.Insert(insertAt, dragId);
			}
			else
			{
				if (!CommandBarLayoutPolicy.CanHide(dragId, UseTouchLayout))
				{
					ApplyLayout(true);
					return;
				}

				visibleOrder.Remove(dragId);
			}

			ApplyLayout(true, dragId);
			button.Bounds.X = Math.Max(Pad, mouse.X - RenderOrigin.X - button.Bounds.Width / 2);
			button.Bounds.Y = UseTouchLayout ? mouse.Y - RenderOrigin.Y - button.Bounds.Height / 2 :
				onActiveRow ? Pad : Pad + ButtonHeight + RowGap;
		}

		bool CommitTouchDrop(string id, int2 point)
		{
			var placement = new VirtualButtonPlacement(visibleOrder, ringOrder);
			var moved = false;
			if (trayDropBounds.Contains(point)) moved = placement.Move(id, "tray", 0);
			else if (ringOrder.Contains(id) && !touchActivePanelBounds.Any(rect => rect.Contains(point)))
			{
				var bounds = buttons[id].RenderBounds;
				TouchControlPositions.Save(id, new Rectangle(point.X - bounds.Width / 2, point.Y - bounds.Height / 2, bounds.Width, bounds.Height), touchAvailableBounds, Game.Settings.Game.LeftHandedMode);
				return true;
			}
			else if (ringDropBounds.Contains(point))
			{
				var ringTargets = ringOrder.Where(other => other != id && ringBounds.ContainsKey(other)).ToArray();
				var before = ringTargets.FirstOrDefault(other =>
				{
					var bounds = ringBounds[other];
					var center = bounds.Location + new int2(bounds.Width / 2, bounds.Height / 2);
					return point.Y < center.Y || point.Y == center.Y && point.X < center.X;
				});
				var index = before == null ? ringOrder.Count : ringOrder.IndexOf(before);
				moved = placement.Move(id, "ring", index);
				if (moved)
				{
					var size = buttons[id].RenderBounds.Size;
					TouchControlPositions.Save(id, new Rectangle(point.X - size.Width / 2, point.Y - size.Height / 2, size.Width, size.Height), touchAvailableBounds, Game.Settings.Game.LeftHandedMode);
				}
			}
			else if (touchActivePanelBounds.Any(rect => rect.Contains(point)))
			{
				if (!visibleOrder.Contains(id) && visibleOrder.Count >= maximumRailSlots) return false;
				moved = placement.Move(id, "rail", InsertIndexFromTouchPoint(point));
			}
			else
			{
				if (!ringOrder.Contains(id) && ringOrder.Count >= VirtualButtonPlacement.MaxRingActions) return false;
				if (!placement.Move(id, "ring", ringOrder.Count)) return false;
				var size = buttons[id].RenderBounds.Size;
				TouchControlPositions.Save(id, new Rectangle(point.X - size.Width / 2, point.Y - size.Height / 2, size.Width, size.Height), touchAvailableBounds, Game.Settings.Game.LeftHandedMode);
				moved = true;
			}
			if (!moved) return false;
			visibleOrder = placement.Rail;
			ringOrder = placement.Ring;
			return true;
		}

		int InsertIndexFromTouchPoint(int2 point)
		{
			var row = touchActivePanelBounds.OrderBy(rect => Math.Abs(rect.Y + rect.Height / 2 - point.Y)).First();
			var after = visibleOrder.Count;
			for (var i = 0; i < visibleOrder.Count; i++)
			{
				if (visibleOrder[i] == dragId || !buttons.TryGetValue(visibleOrder[i], out var button) || !row.Contains(button.RenderBounds)) continue;
				var center = button.RenderBounds.X + button.Bounds.Width / 2;
				if ((Game.Settings?.Game?.LeftHandedMode ?? false) ? point.X > center : point.X < center) return i;
				after = i + 1;
			}
			return after;
		}

		int InsertIndexFromLocalX(int localX)
		{
			var x = Pad;
			for (var i = 0; i < visibleOrder.Count; i++)
			{
				if (!buttons.ContainsKey(visibleOrder[i]))
					continue;

				var width = SlotWidth(visibleOrder[i]);
				if (localX < x + width / 2)
					return i;
				x += width + Gap;
			}

			return visibleOrder.Count;
		}

		IEnumerable<string> ActiveTouchIds()
		{
			if (!expanded)
				return Array.Empty<string>();

			var active = CommandBarLayoutPolicy.AvailableIds(visibleOrder, true);
			// Ground landing otherwise has no touch entry point: the generic force-move
			// command stays suppressed for other selections and outside saved preferences.
			if (!customizedTouchLayout && !editMode && !active.Contains("FORCE_MOVE") && !ringOrder.Contains("FORCE_MOVE") && buttons.ContainsKey("FORCE_MOVE") && CommandBarLogic.HasGroundLandingSelection(world))
				active = active.Append("FORCE_MOVE");

			return active;
		}

		IEnumerable<string> HiddenTouchIds(IEnumerable<string> activeIds)
		{
			return CommandBarLayoutPolicy.AvailableIds(CommandBarCatalog.All.Select(slot => slot.Id), true)
				.Where(id => buttons.ContainsKey(id) && !activeIds.Contains(id) && !ringOrder.Contains(id));
		}

		void ApplyTouchLayout(IosScreenSnapshot snapshot, bool editing, string skipId = null)
		{
			var leftHanded = Game.Settings?.Game?.LeftHandedMode ?? false;
			var skippedBounds = skipId != null && buttons.TryGetValue(skipId, out var skippedButton) ? skippedButton.RenderBounds : Rectangle.Empty;
			var pad = TouchCommandBarSlotPolicy.Metric(snapshot, Pad);
			var gap = TouchCommandBarSlotPolicy.Metric(snapshot, Gap);
			var rowGap = 2 * pad + TouchCommandBarSlotPolicy.Metric(snapshot, RowGap);
			var rowHeight = TouchCommandBarSlotPolicy.Create(snapshot, "STOP", true).ButtonSize.Height;
			var candidateSize = TouchCommandBarSlotPolicy.CreateCandidate(snapshot, "STOP").ButtonSize;
			var collapseWidth = rowHeight;
			var editWidth = 0;
			var safe = snapshot.SafeBounds;
			var clearance = TouchCommandBarSlotPolicy.Metric(snapshot, 8);
			var footerTop = safe.Bottom - TouchCommandBarSlotPolicy.Metric(snapshot, 12) - rowHeight - 2 * pad;
			// The viewport reserves one fixed footer even when the command strip is hidden.
			var footer = Rectangle.FromLTRB(safe.Left, footerTop, safe.Right, safe.Bottom);
			var joystickPoints = IosViewportControlsLayout.NormalizeJoystickPoints(Game.Settings?.Game?.IosVirtualJoystickSize ?? IosViewportControlsLayout.DefaultJoystickPoints);
			if (!IosViewportControlsLayout.TryCreate(snapshot, joystickPoints, footer, false, out var viewport))
				return;

			Background = TouchPanel(editing);
			var left = viewport.JoystickBounds.X + viewport.JoystickBounds.Width / 2 - collapseWidth / 2 - pad;
			var sidebarBounds = IosIngameSidebarLayoutPolicy.Create(snapshot).TopBounds;
			var canonicalSidebarLeft = leftHanded ? safe.Right - sidebarBounds.Width : sidebarBounds.Left;
			var right = Math.Min(safe.Right, canonicalSidebarLeft - clearance);
			var upperLeft = Math.Max(left + pad, viewport.ActionsBounds.Right + (ringOrder.Count > 3 ? viewport.ButtonDiameter + snapshot.LogicalPoints(6) : 0) + clearance);
			var minimumWidth = TouchCommandBarSlotPolicy.Metric(snapshot, 32);
			maximumRailSlots = Math.Max(1, (right - left - 2 * pad - collapseWidth - gap) / (minimumWidth + gap));
			var renderedActiveIds = ActiveTouchIds().ToArray();
			var activeIds = CommandBarLayoutPolicy.RailIds(renderedActiveIds, maximumRailSlots,
				!editing && !customizedTouchLayout && !visibleOrder.Contains("FORCE_MOVE") && renderedActiveIds.Contains("FORCE_MOVE"));
			var rowWidth = right - left - 2 * pad;
			var fittedWidth = TouchCommandBarSlotPolicy.FitRowButtonSize(rowWidth - collapseWidth - gap, activeIds.Length, gap, rowHeight);
			var row = 0;
			var currentRowHeight = rowHeight;
			var x = left + pad + collapseWidth + gap;
			var y = footerTop + pad;
			touchPanelBounds.Clear();
			touchPanelBounds.Add(new Rectangle(left, footerTop, collapseWidth + 2 * pad, rowHeight + 2 * pad));
			var positions = new Dictionary<string, Rectangle>();
			foreach (var button in buttons.Values) button.IsVisible = () => false;

			void NextRow()
			{
				row++;
				x = upperLeft;
				y -= currentRowHeight + rowGap;
				touchPanelBounds.Add(Rectangle.Empty);
			}

			void PlaceSlot(string id, bool active = false, bool candidate = false)
			{
				if (!buttons.TryGetValue(id, out var button)) return;
				var slot = candidate
					? TouchCommandBarSlotPolicy.CreateCandidate(snapshot, id)
					: TouchCommandBarSlotPolicy.Create(snapshot, id, true);
				var width = active ? Math.Max(TouchCommandBarSlotPolicy.Metric(snapshot, 32), fittedWidth) : slot.ButtonSize.Width;
				var height = candidate ? candidateSize.Height : rowHeight;
				if (x + width + pad > right) NextRow();
				var iconSize = candidate ? slot.IconBounds.Width : Math.Min(slot.IconBounds.Width,
					Math.Max(1, Math.Min(width - 2 * gap, rowHeight)));
				var iconBounds = candidate ? slot.IconBounds :
					new Rectangle((width - iconSize) / 2, (rowHeight - iconSize) / 2, iconSize, iconSize);
				slot = new TouchCommandBarSlotLayout(new Size(width, height), iconBounds, Rectangle.Empty,
					slot.Font, false);
				var rect = new Rectangle(x, y, width, height);
				positions[id] = rect;
				button.IsVisible = () => true;
				var panel = new Rectangle(x - pad, y - pad, rect.Width + 2 * pad, rect.Height + 2 * pad);
				touchPanelBounds[row] = touchPanelBounds[row].IsEmpty ? panel : Rectangle.Union(touchPanelBounds[row], panel);
				x += slot.ButtonSize.Width + gap;
				LayoutTouchSlotChrome(id, slot);
			}

			foreach (var id in activeIds) PlaceSlot(id, true);
			touchActivePanelBounds.Clear();
			if (expanded) touchActivePanelBounds.AddRange(touchPanelBounds);
			trayDropBounds = Rectangle.Empty;
			if (editing && expanded)
			{
				currentRowHeight = candidateSize.Height;
				NextRow();
				var hidden = HiddenTouchIds(activeIds).ToArray();
				var columns = Math.Max(1, (right - upperLeft - 2 * pad) / (candidateSize.Width + gap));
				var capacity = columns * 3;
				trayPage = Math.Clamp(trayPage, 0, Math.Max(0, (hidden.Length - 1) / capacity));
				var trayStart = row;
				foreach (var id in hidden.Skip(trayPage * capacity).Take(capacity)) PlaceSlot(id, candidate: true);
				// An empty tray still accepts removed controls.
				if (touchPanelBounds[trayStart].IsEmpty)
					touchPanelBounds[trayStart] = new Rectangle(upperLeft - pad, y - pad, right - upperLeft, candidateSize.Height + 2 * pad);
				trayDropBounds = touchPanelBounds.Skip(trayStart).Where(rect => !rect.IsEmpty).Aggregate(Rectangle.Union);
				touchPanelBounds.RemoveRange(trayStart, touchPanelBounds.Count - trayStart);
				touchPanelBounds.Add(trayDropBounds);
			}

			var placed = touchPanelBounds.Where(rect => !rect.IsEmpty).Aggregate(Rectangle.Union);
			var hintHeight = TouchCommandBarSlotPolicy.Metric(snapshot, editing ? 32 : 16);
			var hintTop = placed.Top - hintHeight - gap;
			if (editing && expanded && editHint != null)
				placed = Rectangle.Union(placed, new Rectangle(upperLeft, hintTop, right - upperLeft, hintHeight));
			if (trayPrevious != null)
			{
				trayPrevious.IsVisible = trayNext.IsVisible = () => editing && expanded;
				trayPrevious.Bounds = new WidgetBounds(upperLeft - placed.X, hintTop - placed.Y, rowHeight / 2, hintHeight);
				trayNext.Bounds = new WidgetBounds(right - placed.X - rowHeight / 2, hintTop - placed.Y, rowHeight / 2, hintHeight);
				trayPrevious.IsDisabled = () => trayPage == 0;
			}
			var parentOrigin = Parent == null ? int2.Zero : Parent.ChildOrigin;
			Bounds = new WidgetBounds(placed.X - parentOrigin.X, placed.Y - parentOrigin.Y, placed.Width, placed.Height);
			foreach (var pair in positions)
			{
				var button = buttons[pair.Key];
				var rect = pair.Value;
				if (pair.Key != skipId) button.Bounds = new WidgetBounds(rect.X - placed.X, rect.Y - placed.Y, rect.Width, rect.Height);
			}

			if (collapseButton != null)
			{
				collapseButton.Bounds = new WidgetBounds(left + pad - placed.X, footerTop + pad - placed.Y, collapseWidth, rowHeight);
				collapseButton.IsVisible = () => true;
				if (collapseIcon != null)
				{
					var iconSize = TouchCommandBarSlotPolicy.Metric(snapshot, snapshot.IsCompactPhone ? 32 : 36);
					collapseIcon.Bounds = new WidgetBounds((collapseWidth - iconSize) / 2, (rowHeight - iconSize) / 2, iconSize, iconSize);
					collapseIcon.StretchToFit = true;
				}
			}

			if (editButton != null)
			{
				editButton.Bounds = new WidgetBounds(left + pad + collapseWidth + gap - placed.X, footerTop + pad - placed.Y, editWidth, rowHeight);
				editButton.IsVisible = () => false;
				if (editIcon != null)
				{
					var iconSize = TouchCommandBarSlotPolicy.Metric(snapshot, 36);
					editIcon.Bounds = new WidgetBounds((editWidth - iconSize) / 2, (rowHeight - iconSize) / 2, iconSize, iconSize);
					editIcon.StretchToFit = true;
				}
			}

			if (editHint != null)
			{
				editHint.IsVisible = () => editing && expanded;
				editHint.Bounds = new WidgetBounds(upperLeft + rowHeight / 2 - placed.X, hintTop - placed.Y, Math.Max(0, right - upperLeft - rowHeight), hintHeight);
			}
			var slots = GetOrNull("COMMAND_SLOTS");
			if (slots != null)
			{
				slots.IsVisible = () => expanded || UseTouchLayout && ringOrder.Count != 0;
				slots.Bounds = new WidgetBounds(0, 0, placed.Width, placed.Height);
			}
			// The whole panel, including the edit tray, stays out of the build column.
			touchAvailableBounds = Rectangle.FromLTRB(safe.Left, safe.Top,
				Math.Max(safe.Left, Math.Min(safe.Right, canonicalSidebarLeft)), safe.Bottom);
			var origin = touchPosition.HasValue
				? TouchCommandBarPosition.Restore(touchPosition.Value, placed.Size, touchAvailableBounds)
				: TouchCommandBarPosition.Clamp(new int2(placed.X, placed.Y), placed.Size, touchAvailableBounds);
			TranslateTouchBar(origin - new int2(placed.X, placed.Y));
			ApplyRingLayout(snapshot, viewport, skipId);
			if (leftHanded) ReflectTouchLayout(safe);
			if (!skippedBounds.IsEmpty && skipId != null)
			{
				var skipped = buttons[skipId];
				var originAfterLayout = skipped.Parent.ChildOrigin;
				skipped.Bounds = new WidgetBounds(skippedBounds.X - originAfterLayout.X, skippedBounds.Y - originAfterLayout.Y, skippedBounds.Width, skippedBounds.Height);
			}
			lastLeftHandedMode = leftHanded;
			touchViewportObstacle = footer;
			touchLayoutInitialized = true;
			lastTouchResolution = snapshot.EffectiveSize;
			lastTouchNativePointSize = snapshot.NativePointSize;
			lastTouchSafeBounds = snapshot.SafeBounds;
			lastTouchJoystickPoints = joystickPoints;
		}

		void ReflectTouchLayout(Rectangle safe)
		{
			Rectangle Reflect(Rectangle rect) => HandedControlsLayout.Reflect(rect, safe, true);
			// Capture absolute hit rectangles before moving the parent. Child art stays upright.
			var targets = buttons.Values.Cast<Widget>().Concat(new Widget[] { collapseButton, editButton, editHint, trayPrevious, trayNext })
				.Where(w => w != null).Distinct().Select(w => (Widget: w, Bounds: Reflect(w.RenderBounds))).ToArray();
			var bounds = Reflect(RenderBounds);
			var parent = Parent == null ? int2.Zero : Parent.ChildOrigin;
			Bounds = new WidgetBounds(bounds.X - parent.X, bounds.Y - parent.Y, bounds.Width, bounds.Height);
			foreach (var target in targets)
			{
				var origin = target.Widget.Parent.ChildOrigin;
				target.Widget.Bounds = new WidgetBounds(target.Bounds.X - origin.X, target.Bounds.Y - origin.Y, target.Bounds.Width, target.Bounds.Height);
			}
			for (var i = 0; i < touchPanelBounds.Count; i++) touchPanelBounds[i] = Reflect(touchPanelBounds[i]);
			for (var i = 0; i < touchActivePanelBounds.Count; i++) touchActivePanelBounds[i] = Reflect(touchActivePanelBounds[i]);
			foreach (var id in ringBounds.Keys.ToArray()) ringBounds[id] = Reflect(ringBounds[id]);
			ringDropBounds = Reflect(ringDropBounds);
			trayDropBounds = Reflect(trayDropBounds);
			touchAvailableBounds = Reflect(touchAvailableBounds);
		}

		void ApplyRingLayout(IosScreenSnapshot snapshot, IosViewportControlsLayout viewport, string skipId)
		{
			ringBounds.Clear();
			ringDropBounds = Rectangle.Union(viewport.JoystickBounds, viewport.ActionsBounds);
			var size = viewport.ButtonDiameter;
			var gap = snapshot.LogicalPoints(6);
			for (var i = 0; i < ringOrder.Count; i++)
			{
				var id = ringOrder[i];
				if (!buttons.TryGetValue(id, out var button)) continue;
				var rect = i < viewport.ActionBounds.Count ? viewport.ActionBounds[i] : new Rectangle(
					viewport.ActionsBounds.Right + gap,
					Math.Min(viewport.JoystickBounds.Bottom - size, viewport.ActionsBounds.Top + (i - 3) * (size + gap)), size, size);
				if (i >= 6)
				{
					// Positions normally come from the drop point. Spread unsaved overflow
					// across the field instead of stacking every extra action in one slot.
					var columns = Math.Max(1, touchAvailableBounds.Width / (size + gap));
					rect = new Rectangle(touchAvailableBounds.Left + (i - 6) % columns * (size + gap),
						touchAvailableBounds.Top + (i - 6) / columns * (size + gap), size, size);
				}
				rect = TouchControlPositions.Restore(id, rect, touchAvailableBounds);
				ringBounds[id] = rect;
				ringDropBounds = Rectangle.Union(ringDropBounds, rect);
				button.IsVisible = () => true;
				if (id != skipId) button.Bounds = new WidgetBounds(rect.X - RenderOrigin.X, rect.Y - RenderOrigin.Y, size, size);
				var slot = TouchCommandBarSlotPolicy.Create(snapshot, id, true);
				LayoutTouchSlotChrome(id, new TouchCommandBarSlotLayout(new Size(size, size), new Rectangle(0, 0, size, size), Rectangle.Empty, slot.Font, false));
			}
		}

		void ApplyLayout(bool editing, string skipId = null)
		{
			if (UseTouchLayout)
			{
				RefreshTouchChromeIfNeeded();
				ApplyTouchLayout(IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution, forTouchControls: true), editing, skipId);
				return;
			}

			Background = PanelBackgroundFor(false, expanded, null);

			foreach (var kv in buttons)
				kv.Value.IsVisible = () => false;

			var x = Pad;
			foreach (var id in ActiveIds())
			{
				if (!buttons.TryGetValue(id, out var button))
					continue;

				var width = SlotWidth(id);
				button.IsVisible = () => true;
				if (id != skipId)
				{
					button.Bounds.X = x;
					button.Bounds.Y = Pad;
				}

				button.Bounds.Width = width;
				button.Bounds.Height = ButtonHeight;
				LayoutSlotChrome(id, width);
				x += width + Gap;
			}

			var controlsWidth = CollapseButtonWidth + Gap + (expanded ? EditButtonWidth + Gap : 0);
			var activeWidth = x + Pad + controlsWidth;

			var trayX = Pad;
			if (editing && expanded)
			{
				foreach (var id in HiddenIds())
				{
					if (!buttons.TryGetValue(id, out var button))
						continue;

					var width = SlotWidth(id);
					button.IsVisible = () => true;
					if (id != skipId)
					{
						button.Bounds.X = trayX;
						button.Bounds.Y = Pad + ButtonHeight + RowGap;
					}

					button.Bounds.Width = width;
					button.Bounds.Height = ButtonHeight;
					LayoutSlotChrome(id, width);
					trayX += width + Gap;
				}
			}

			var trayWidth = editing && expanded ? trayX + Pad : 0;
			var minWidth = expanded ? 360 : 220;
			var totalWidth = Math.Max(Math.Max(activeWidth, trayWidth), minWidth);
			var totalHeight = editing && expanded
				? Pad + ButtonHeight + RowGap + ButtonHeight + Pad + 16
				: Pad + ButtonHeight + Pad;

			Bounds.Width = totalWidth;
			Bounds.Height = totalHeight;
			Bounds.X = (Game.Renderer.Resolution.Width - totalWidth) / 2;
			Bounds.Y = Game.Renderer.Resolution.Height - totalHeight - 12;

			if (collapseButton != null)
			{
				collapseButton.Bounds.Width = CollapseButtonWidth;
				collapseButton.Bounds.Height = UseTouchLayout ? TouchCompactButtonSize : Math.Min(34, ButtonHeight);
				collapseButton.Bounds.X = totalWidth - Pad - CollapseButtonWidth;
				collapseButton.Bounds.Y = Pad + Math.Max(0, (ButtonHeight - collapseButton.Bounds.Height) / 2);
				collapseButton.IsVisible = () => true;
				if (collapseIcon != null)
				{
					collapseIcon.Bounds.X = (collapseButton.Bounds.Width - 26) / 2;
					collapseIcon.Bounds.Y = (collapseButton.Bounds.Height - 26) / 2;
				}
			}

			if (editButton != null)
			{
				editButton.Bounds.Width = EditButtonWidth;
				editButton.Bounds.Height = 34;
				editButton.Bounds.X = totalWidth - Pad - CollapseButtonWidth - Gap - EditButtonWidth;
				editButton.Bounds.Y = Pad + Math.Max(0, (ButtonHeight - 34) / 2);
				editButton.IsVisible = () => expanded;
			}

			if (editHint != null)
			{
				editHint.IsVisible = () => editing && expanded;
				editHint.Bounds.X = Pad;
				editHint.Bounds.Y = totalHeight - 18;
				editHint.Bounds.Width = Math.Max(0, totalWidth - 2 * Pad);
				editHint.Bounds.Height = 16;
			}

			var slots = GetOrNull("COMMAND_SLOTS");
			if (slots != null)
			{
				slots.Bounds.X = 0;
				slots.Bounds.Y = 0;
				slots.Bounds.Width = totalWidth;
				slots.Bounds.Height = totalHeight;
			}
		}

		void RefreshTouchChromeIfNeeded()
		{
			RefreshTouchChrome(UseTouchLayout);
		}

		void RefreshTouchChrome(bool isIos)
		{
			if (!isIos)
				return;

			var skin = TouchFactionSkin.ActiveControls;
			if (ShouldRefreshTouchChrome(true, lastTouchSkin, lastTouchExpanded, skin, expanded))
				ApplyTouchChrome();
		}

		IEnumerable<ButtonWidget> TouchChromeButtons()
		{
			return TouchChromeTargets(buttons.Values, editButton, collapseButton);
		}

		string TouchPanel(bool editing) =>
			countryPanel ?? EditorPanelBackgroundFor(true, editing, expanded, TouchFactionSkin.Active);

		void ApplyTouchChrome()
		{
			var skin = TouchFactionSkin.Active;
			var controls = TouchFactionSkin.ActiveControls;
			countryPanel = TouchFactionSkin.CountryPanel(controls);
			ApplyTouchChromeToTargets(
				skin,
				expanded,
				TouchChromeButtons(),
				background => Background = countryPanel ?? background,
				(button, background) => button.Background = background,
				collection =>
				{
					if (collapseIcon != null)
						collapseIcon.ImageCollection = TouchFactionSkin.ControlIconCollection(
							controls, expanded ? "collapse" : "expand", collection);
				});

			foreach (var target in TouchChromeButtons()) target.DisableKeySound = target.Id == "BUY_CRATE";

			foreach (var pair in icons)
			{
				if (pair.Value == null || !buttons.TryGetValue(pair.Key, out var button))
					continue;

				var icon = pair.Value;
				var currentName = icon.GetImageName();
				var imageName = TouchIconNameFor(pair.Key, currentName);
				icon.ImageCollection = TouchFactionSkin.ControlIconCollection(
					controls, imageName, TouchIconCollectionFor(pair.Key, skin));
				if (currentName != imageName)
					icon.GetImageName = () => imageName;
				if (pair.Key == "SCATTER")
				{
					// CommandBarLogic changes the symbol after a successful command.
					// The candidate atlas only contains scatter, not form-up.
					var glyphs = TouchFactionSkin.CommandGlyphCollection(skin);
					icon.GetImageCollection = () => icon.GetImageName() == "form-up" ? glyphs : icon.ImageCollection;
				}

				WidgetUtils.BindButtonIcon(button);
			}

			RefreshTouchCtrlChrome(true);

			lastTouchSkin = controls;
			lastTouchExpanded = expanded;
		}

		void RefreshTouchCtrlChrome(bool force = false)
		{
			var enabled = TouchModifierOverride.Enabled;
			if (!force && lastTouchCtrlEnabled == enabled)
				return;

			if (buttons.TryGetValue("CTRL_TOGGLE", out var ctrlToggle))
				ctrlToggle.Background = TouchCtrlBackgroundFor(enabled, TouchFactionSkin.Active);

			lastTouchCtrlEnabled = enabled;
		}

		void LayoutTouchSlotChrome(string id, TouchCommandBarSlotLayout slot)
		{
			if (labels.TryGetValue(id, out var label) && label != null)
			{
				var showLabel = slot.ShowLabel;
				label.IsVisible = () => showLabel;
				label.Bounds.X = slot.LabelBounds.X;
				label.Bounds.Y = slot.LabelBounds.Y;
				label.Bounds.Width = slot.LabelBounds.Width;
				label.Bounds.Height = slot.LabelBounds.Height;
				label.Font = slot.Font;
			}

			if (icons.TryGetValue(id, out var icon) && icon != null)
			{
				icon.Bounds.X = slot.IconBounds.X;
				icon.Bounds.Y = slot.IconBounds.Y;
				icon.Bounds.Width = slot.IconBounds.Width;
				icon.Bounds.Height = slot.IconBounds.Height;
				icon.StretchToFit = true;
			}
		}

		void LayoutSlotChrome(string id, int width)
		{
			if (labels.TryGetValue(id, out var label) && label != null)
			{
				var showLabel = expanded;
				label.IsVisible = () => showLabel;
				label.Bounds.Y = 36;
				label.Bounds.Width = width;
				label.Bounds.Height = 14;
			}

			if (icons.TryGetValue(id, out var icon) && icon != null)
			{
				icon.Bounds.X = Math.Max(0, (width - 26) / 2);
				icon.Bounds.Y = expanded ? 6 : Math.Max(1, (CompactButtonHeight - 26) / 2);
				icon.Bounds.Width = 26;
				icon.Bounds.Height = 26;
				icon.StretchToFit = true;
			}
		}

		void TranslateTouchBar(int2 delta)
		{
			Bounds.X += delta.X;
			Bounds.Y += delta.Y;
			for (var i = 0; i < touchPanelBounds.Count; i++)
			{
				var rect = touchPanelBounds[i];
				if (!rect.IsEmpty) touchPanelBounds[i] = new Rectangle(rect.X + delta.X, rect.Y + delta.Y, rect.Width, rect.Height);
			}
			for (var i = 0; i < touchActivePanelBounds.Count; i++)
			{
				var rect = touchActivePanelBounds[i];
				touchActivePanelBounds[i] = new Rectangle(rect.X + delta.X, rect.Y + delta.Y, rect.Width, rect.Height);
			}
			if (!trayDropBounds.IsEmpty)
				trayDropBounds = new Rectangle(trayDropBounds.X + delta.X, trayDropBounds.Y + delta.Y, trayDropBounds.Width, trayDropBounds.Height);
			foreach (var pair in ringBounds)
				if (buttons.TryGetValue(pair.Key, out var button))
					button.Bounds = new WidgetBounds(pair.Value.X - RenderOrigin.X, pair.Value.Y - RenderOrigin.Y, pair.Value.Width, pair.Value.Height);

		}

		public bool BeginIndependentTouch(int2 position)
		{
			if (!UseTouchLayout || !setupDone || !touchLayoutInitialized || touchBarDrag.Active ||
				(collapseButton?.RenderBounds.Contains(position) != true && !(editMode && touchActivePanelBounds.Any(r => r.Contains(position)) && HitTestSlotId(position) == null)))
				return false;

			touchPositionBeforeDrag = touchPosition;
			touchBarDragOrigin = RenderOrigin;
			touchBarDrag.Begin(position, Game.RunTime, TouchCommandBarSlotPolicy.Metric(
				IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution, forTouchControls: true), EditDeadzone));
			collapseButton.Depressed = true;
			return true;
		}

		public void MoveIndependentTouch(int2 position)
		{
			touchBarDrag.Move(position, Game.RunTime);
			if (!touchBarDrag.Dragging) return;
			var origin = TouchCommandBarPosition.Clamp(touchBarDragOrigin + touchBarDrag.Delta, RenderBounds.Size, touchAvailableBounds);
			TranslateTouchBar(origin - RenderOrigin);
			touchPosition = HandedControlsLayout.ReflectNormalized(TouchCommandBarPosition.Normalize(origin, RenderBounds.Size, touchAvailableBounds), Game.Settings.Game.LeftHandedMode);
		}

		public void EndIndependentTouch(int2 position)
		{
			if (!touchBarDrag.Active) return;
			MoveIndependentTouch(position);
			var result = touchBarDrag.End(position, Game.RunTime);
			collapseButton.Depressed = false;
			if (result == TouchCommandBarRelease.Drag)
				CommandBarPreferences.Save(visibleOrder, expanded, touchPosition, ringOrder, customizedTouchLayout);
			else if (result == TouchCommandBarRelease.Edit)
				ToggleEditMode();
			else if (result == TouchCommandBarRelease.Tap && collapseButton.RenderBounds.Contains(position))
				ToggleExpanded();
		}

		public void CancelIndependentTouch()
		{
			if (!touchBarDrag.Active) return;
			touchBarDrag.Cancel();
			collapseButton.Depressed = false;
			touchPosition = touchPositionBeforeDrag;
			TranslateTouchBar(touchBarDragOrigin - RenderOrigin);
		}

		public override bool HandleMouseInput(MouseInput mi)
		{
			EnsureSetup();

			if (editMode && expanded && mi.Button == MouseButton.Right && mi.Event == MouseInputEvent.Up)
			{
				var id = HitTestSlotId(mi.Location);
				if (id != null)
				{
					ToggleSlot(id);
					return true;
				}
			}

			return UseTouchLayout && touchLayoutInitialized
				? expanded && touchPanelBounds.Any(rect => rect.Contains(mi.Location))
				: base.HandleMouseInput(mi);
		}

		public override bool EventBoundsContains(int2 location)
		{
			if (!UseTouchLayout || !touchLayoutInitialized) return base.EventBoundsContains(location);
			return collapseButton?.RenderBounds.Contains(location) == true ||
				trayPrevious?.IsVisible() == true && trayPrevious.RenderBounds.Contains(location) ||
				trayNext?.IsVisible() == true && trayNext.RenderBounds.Contains(location) ||
				expanded && touchPanelBounds.Any(rect => rect.Contains(location)) ||
				buttons.Values.Any(button => button.IsVisible() && button.RenderBounds.Contains(location));
		}

		public override bool HandleKeyPressOuter(KeyInput input)
		{
			if (base.HandleKeyPressOuter(input))
				return true;

			// Hidden candidates and collapsed/disabled touch UI must not disable keyboard commands.
			// Reuse button bindings/handlers so remapping, repeat suppression and disabled-state
			// checks remain identical. Visible buttons have already had first refusal above.
			// An initially hidden bar never ticks, so its presentation cache may still be empty.
			var keyboardButtons = buttons.Count > 0 ? buttons.Values.AsEnumerable() :
				GetOrNull("COMMAND_SLOTS")?.Children.OfType<ButtonWidget>() ?? Enumerable.Empty<ButtonWidget>();
			foreach (var button in keyboardButtons)
				if (button.HandleKeyPress(input))
					return true;

			return false;
		}

		public override bool HandleKeyPress(KeyInput input) => macDock?.Key(input) == true || base.HandleKeyPress(input);

		public override void Removed()
		{
			CancelIndependentTouch();
			macDock?.Removed();
			base.Removed();
		}

		public override void Draw()
		{
			EnsureSetup();
			if (macDock != null)
				macDock.Draw();
			// Only skip the rail. DrawOuter still draws the buttons, and edit mode needs its drop targets.
			else if (UseTouchLayout && !ShowTouchPanel(Game.Settings.Game.QuickbarIconsOnly, editMode))
				return;
			else if (UseTouchLayout && touchLayoutInitialized)
			{
				foreach (var rect in touchPanelBounds)
					if (!rect.IsEmpty)
						WidgetUtils.DrawPanel(TouchPanel(rect == trayDropBounds && editMode), rect);
			}
			else
				base.Draw();
		}

		string HitTestSlotId(int2 screenPos)
		{
			foreach (var kv in buttons)
			{
				if (!kv.Value.IsVisible())
					continue;
				if (kv.Value.RenderBounds.Contains(screenPos))
					return kv.Key;
			}

			return null;
		}
	}
}
