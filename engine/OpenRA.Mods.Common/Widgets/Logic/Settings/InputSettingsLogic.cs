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
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public class InputSettingsLogic : ChromeLogic
	{
		[FluentReference]
		const string Classic = "options-control-scheme.classic";

		[FluentReference]
		const string Modern = "options-control-scheme.modern";

		[FluentReference]
		const string Disabled = "options-mouse-scroll-type.disabled";

		[FluentReference]
		const string Standard = "options-mouse-scroll-type.standard";

		[FluentReference]
		const string Inverted = "options-mouse-scroll-type.inverted";

		[FluentReference]
		const string Joystick = "options-mouse-scroll-type.joystick";

		[FluentReference]
		const string TouchJoystickSmall = "options-touch-joystick-size.small";

		[FluentReference]
		const string TouchJoystickMedium = "options-touch-joystick-size.medium";

		[FluentReference]
		const string TouchJoystickLarge = "options-touch-joystick-size.large";

		[FluentReference]
		const string TouchProductionAutomatic = "options-touch-production-layout.automatic";

		[FluentReference]
		const string TouchProductionLarge = "options-touch-production-layout.large";

		[FluentReference]
		const string TouchProductionDouble = "options-touch-production-layout.double";

		[FluentReference]
		const string TouchProductionCompact = "options-touch-production-layout.compact";

		static InputSettingsLogic() { }

		readonly string classic;
		readonly string modern;

		[ObjectCreator.UseCtor]
		public InputSettingsLogic(Action<string, string, Func<Widget, Func<bool>>, Func<Widget, Action>> registerPanel, string panelID, string label)
		{
			classic = FluentProvider.GetMessage(Classic);
			modern = FluentProvider.GetMessage(Modern);

			registerPanel(panelID, label, InitPanel, ResetPanel);
		}

		Func<bool> InitPanel(Widget panel)
		{
			var gs = Game.Settings.Game;
			var scrollPanel = panel.Get<ScrollPanelWidget>("SETTINGS_SCROLLPANEL");
			BindIosVirtualJoystickSizeDropdown(panel, gs);
			BindIosProductionPaletteModeDropdown(panel, gs);
			BindHandedModeDropdown(panel, gs);
			BindIosProductionCancelButtons(panel, gs, Platform.IsIOS);
			if (panel.GetOrNull<CheckboxWidget>("TOUCH_TRAILS_CHECKBOX") != null)
				SettingsUtils.BindCheckboxPref(panel, "TOUCH_TRAILS_CHECKBOX", gs, "ShowTouchTrails");

			SettingsUtils.BindCheckboxPref(panel, "ALTERNATE_SCROLL_CHECKBOX", gs, "UseAlternateScrollButton");
			SettingsUtils.BindCheckboxPref(panel, "EDGESCROLL_CHECKBOX", gs, "ViewportEdgeScroll");
			SettingsUtils.BindCheckboxPref(panel, "LOCKMOUSE_CHECKBOX", gs, "LockMouseWindow");
			SettingsUtils.BindSliderPref(panel, "ZOOMSPEED_SLIDER", gs, "ZoomSpeed");
			SettingsUtils.BindSliderPref(panel, "SCROLLSPEED_SLIDER", gs, "ViewportEdgeScrollStep");
			SettingsUtils.BindSliderPref(panel, "UI_SCROLLSPEED_SLIDER", gs, "UIScrollSpeed");

			var touchPan = panel.GetOrNull<SliderWidget>("TOUCH_PAN_SPEED_SLIDER");
			if (touchPan != null)
			{
				gs.TouchPanSpeed = float.IsFinite(gs.TouchPanSpeed) ? Math.Clamp(gs.TouchPanSpeed, 0.5f, 3f) : 1f;
				SettingsUtils.BindSliderPref(panel, "TOUCH_PAN_SPEED_SLIDER", gs, "TouchPanSpeed");
				panel.Get<LabelWidget>("TOUCH_PAN_SPEED_VALUE").GetText = () => $"{gs.TouchPanSpeed:0.0}×";
			}

			var touchJoystick = panel.GetOrNull<SliderWidget>("TOUCH_JOYSTICK_SPEED_SLIDER");
			if (touchJoystick != null)
			{
				gs.TouchJoystickSpeed = float.IsFinite(gs.TouchJoystickSpeed) ? Math.Clamp(gs.TouchJoystickSpeed, 0.5f, 3f) : 1f;
				SettingsUtils.BindSliderPref(panel, "TOUCH_JOYSTICK_SPEED_SLIDER", gs, "TouchJoystickSpeed");
				panel.Get<LabelWidget>("TOUCH_JOYSTICK_SPEED_VALUE").GetText = () => $"{gs.TouchJoystickSpeed:0.0}×";
			}

			if (panel.GetOrNull<CheckboxWidget>("TOUCH_JOYSTICK_INVERT_X") != null)
				SettingsUtils.BindCheckboxPref(panel, "TOUCH_JOYSTICK_INVERT_X", gs, "TouchJoystickInvertX");
			if (panel.GetOrNull<CheckboxWidget>("TOUCH_JOYSTICK_INVERT_Y") != null)
				SettingsUtils.BindCheckboxPref(panel, "TOUCH_JOYSTICK_INVERT_Y", gs, "TouchJoystickInvertY");
			if (panel.GetOrNull<CheckboxWidget>("TOUCH_PAN_INVERT_X") != null)
				SettingsUtils.BindCheckboxPref(panel, "TOUCH_PAN_INVERT_X", gs, "TouchPanInvertX");
			if (panel.GetOrNull<CheckboxWidget>("TOUCH_PAN_INVERT_Y") != null)
				SettingsUtils.BindCheckboxPref(panel, "TOUCH_PAN_INVERT_Y", gs, "TouchPanInvertY");

			var mouseControlDropdown = panel.Get<DropDownButtonWidget>("MOUSE_CONTROL_DROPDOWN");
			mouseControlDropdown.OnMouseDown = _ => ShowMouseControlDropdown(mouseControlDropdown, gs);
			mouseControlDropdown.GetText = () => gs.UseClassicMouseStyle ? classic : modern;

			var mouseScrollDropdown = panel.Get<DropDownButtonWidget>("MOUSE_SCROLL_TYPE_DROPDOWN");
			mouseScrollDropdown.OnMouseDown = _ => ShowMouseScrollDropdown(mouseScrollDropdown, gs);
			mouseScrollDropdown.GetText = () => gs.MouseScroll.ToString();

			var mouseControlDescClassic = panel.Get("MOUSE_CONTROL_DESC_CLASSIC");
			mouseControlDescClassic.IsVisible = () => gs.UseClassicMouseStyle;

			var mouseControlDescModern = panel.Get("MOUSE_CONTROL_DESC_MODERN");
			mouseControlDescModern.IsVisible = () => !gs.UseClassicMouseStyle;

			foreach (var container in new[] { mouseControlDescClassic, mouseControlDescModern })
			{
				var classicScrollRight = container.Get("DESC_SCROLL_RIGHT");
				classicScrollRight.IsVisible = () => gs.UseClassicMouseStyle ^ gs.UseAlternateScrollButton;

				var classicScrollMiddle = container.Get("DESC_SCROLL_MIDDLE");
				classicScrollMiddle.IsVisible = () => !gs.UseClassicMouseStyle ^ gs.UseAlternateScrollButton;

				var zoomDesc = container.Get("DESC_ZOOM");
				zoomDesc.IsVisible = () => gs.ZoomModifier == Modifiers.None;

				var zoomDescModifier = container.Get<LabelWidget>("DESC_ZOOM_MODIFIER");
				zoomDescModifier.IsVisible = () => gs.ZoomModifier != Modifiers.None;

				var zoomDescModifierTemplate = zoomDescModifier.GetText();
				var zoomDescModifierLabel = new CachedTransform<Modifiers, string>(
					mod => zoomDescModifierTemplate.Replace("MODIFIER", mod.ToString()));
				zoomDescModifier.GetText = () => zoomDescModifierLabel.Update(gs.ZoomModifier);

				var edgescrollDesc = container.Get<LabelWidget>("DESC_EDGESCROLL");
				edgescrollDesc.IsVisible = () => gs.ViewportEdgeScroll;
			}

			// Apply mouse focus preferences immediately
			var lockMouseCheckbox = panel.Get<CheckboxWidget>("LOCKMOUSE_CHECKBOX");
			var oldOnClick = lockMouseCheckbox.OnClick;
			lockMouseCheckbox.OnClick = () =>
			{
				// Still perform the old behaviour for clicking the checkbox, before
				// applying the changes live.
				oldOnClick();

				MakeMouseFocusSettingsLive();
			};

			var zoomModifierDropdown = panel.Get<DropDownButtonWidget>("ZOOM_MODIFIER");
			zoomModifierDropdown.OnMouseDown = _ => ShowZoomModifierDropdown(zoomModifierDropdown, gs);
			zoomModifierDropdown.GetText = () => gs.ZoomModifier.ToString();

			SettingsUtils.AdjustSettingsScrollPanelLayout(scrollPanel);

			return () => false;
		}

		Action ResetPanel(Widget panel)
		{
			var gs = Game.Settings.Game;
			var dgs = new GameSettings();

			return () =>
			{
				ResetIosVirtualJoystickSize(gs);
				ResetIosProductionPaletteMode(gs);
				ResetHandedMode(gs);
				ResetIosProductionCancelButtons(gs);
				gs.UseClassicMouseStyle = dgs.UseClassicMouseStyle;
				gs.MouseScroll = dgs.MouseScroll;
				gs.UseAlternateScrollButton = dgs.UseAlternateScrollButton;
				gs.LockMouseWindow = dgs.LockMouseWindow;
				gs.ViewportEdgeScroll = dgs.ViewportEdgeScroll;
				gs.ViewportEdgeScrollStep = dgs.ViewportEdgeScrollStep;
				gs.ZoomSpeed = dgs.ZoomSpeed;
				gs.UIScrollSpeed = dgs.UIScrollSpeed;
				gs.TouchPanSpeed = dgs.TouchPanSpeed;
				gs.TouchJoystickSpeed = dgs.TouchJoystickSpeed;
				var touchJoystick = panel.GetOrNull<SliderWidget>("TOUCH_JOYSTICK_SPEED_SLIDER");
				if (touchJoystick != null)
					touchJoystick.Value = gs.TouchJoystickSpeed;
				gs.TouchJoystickInvertX = dgs.TouchJoystickInvertX;
				gs.TouchJoystickInvertY = dgs.TouchJoystickInvertY;
				gs.TouchPanInvertX = dgs.TouchPanInvertX;
				gs.TouchPanInvertY = dgs.TouchPanInvertY;
				gs.ShowTouchTrails = dgs.ShowTouchTrails;
				TouchTrailOverlay.Current.Clear();
				var touchPan = panel.GetOrNull<SliderWidget>("TOUCH_PAN_SPEED_SLIDER");
				if (touchPan != null)
					touchPan.Value = gs.TouchPanSpeed;
				gs.ZoomModifier = dgs.ZoomModifier;

				panel.Get<SliderWidget>("SCROLLSPEED_SLIDER").Value = gs.ViewportEdgeScrollStep;
				panel.Get<SliderWidget>("UI_SCROLLSPEED_SLIDER").Value = gs.UIScrollSpeed;

				MakeMouseFocusSettingsLive();
			};
		}

		public static int[] IosVirtualJoystickSizes() => new[] { 112, 128, 144 };

		public static int SelectedIosVirtualJoystickSize(GameSettings settings) =>
			IosViewportControlsLayout.NormalizeJoystickPoints(settings.IosVirtualJoystickSize);

		public static string IosVirtualJoystickSizeLabelKey(int requested) =>
			IosViewportControlsLayout.NormalizeJoystickPoints(requested) switch
			{
				112 => TouchJoystickSmall,
				144 => TouchJoystickLarge,
				_ => TouchJoystickMedium
			};

		public static void SelectIosVirtualJoystickSize(GameSettings settings, int requested)
		{
			settings.IosVirtualJoystickSize = IosViewportControlsLayout.NormalizeJoystickPoints(requested);
		}

		public static void ResetIosVirtualJoystickSize(GameSettings settings)
		{
			settings.IosVirtualJoystickSize = new GameSettings().IosVirtualJoystickSize;
		}

		public static void BindIosVirtualJoystickSizeDropdown(Widget panel, GameSettings settings)
		{
			var dropdown = panel.GetOrNull<DropDownButtonWidget>("TOUCH_JOYSTICK_SIZE_DROPDOWN");
			if (dropdown == null)
				return;

			dropdown.OnMouseDown = _ => ShowIosVirtualJoystickSizeDropdown(dropdown, settings);
			dropdown.GetText = () => FluentProvider.GetMessage(
				IosVirtualJoystickSizeLabelKey(SelectedIosVirtualJoystickSize(settings)));
		}

		static void ShowIosVirtualJoystickSizeDropdown(DropDownButtonWidget dropdown, GameSettings settings)
		{
			ScrollItemWidget SetupItem(int size, ScrollItemWidget itemTemplate)
			{
				var item = ScrollItemWidget.Setup(itemTemplate,
					() => SelectedIosVirtualJoystickSize(settings) == size,
					() => SelectIosVirtualJoystickSize(settings, size));
				item.Get<LabelWidget>("LABEL").GetText = () =>
					FluentProvider.GetMessage(IosVirtualJoystickSizeLabelKey(size));
				return item;
			}

			dropdown.ShowDropDown("LABEL_DROPDOWN_TEMPLATE", 500, IosVirtualJoystickSizes(), SetupItem);
		}

		public static void ResetIosProductionCancelButtons(GameSettings settings)
		{
			settings.IosProductionCancelButtons = new GameSettings().IosProductionCancelButtons;
		}

		public static void BindIosProductionCancelButtons(Widget panel, GameSettings settings, bool isIos)
		{
			var container = panel.GetOrNull("TOUCH_PRODUCTION_CANCEL_CONTAINER");
			if (container == null)
				return;

			container.IsVisible = () => isIos;
			var checkbox = container.Get<CheckboxWidget>("TOUCH_PRODUCTION_CANCEL_CHECKBOX");
			checkbox.IsChecked = () => settings.IosProductionCancelButtons;
			checkbox.OnClick = () => settings.IosProductionCancelButtons = !settings.IosProductionCancelButtons;
		}

		public static void SelectHandedMode(GameSettings settings, bool leftHanded) => settings.LeftHandedMode = leftHanded;

		public static void ResetHandedMode(GameSettings settings) => settings.LeftHandedMode = false;

		public static void BindHandedModeDropdown(Widget panel, GameSettings settings)
		{
			var dropdown = panel.GetOrNull<DropDownButtonWidget>("TOUCH_HANDED_MODE_DROPDOWN");
			if (dropdown == null) return;
			string Label(bool left) => FluentProvider.GetMessage(left ? "option-handed-left" : "option-handed-right");
			dropdown.GetText = () => Label(settings.LeftHandedMode);
			dropdown.OnMouseDown = _ =>
			{
				ScrollItemWidget Setup(bool left, ScrollItemWidget template)
				{
					var item = ScrollItemWidget.Setup(template, () => settings.LeftHandedMode == left,
						() => SelectHandedMode(settings, left));
					item.Get<LabelWidget>("LABEL").GetText = () => Label(left);
					return item;
				}
				dropdown.ShowDropDown("LABEL_DROPDOWN_TEMPLATE", 240, new[] { false, true }, Setup);
			};
		}

		public static IosProductionPaletteMode[] IosProductionPaletteModes() => new[]
		{
			IosProductionPaletteMode.Automatic,
			IosProductionPaletteMode.LargeSingleColumn,
			IosProductionPaletteMode.DoubleColumn,
			IosProductionPaletteMode.CompactThreeColumns
		};

		public static string IosProductionPaletteModeLabelKey(IosProductionPaletteMode mode) => mode switch
		{
			IosProductionPaletteMode.LargeSingleColumn => TouchProductionLarge,
			IosProductionPaletteMode.DoubleColumn => TouchProductionDouble,
			IosProductionPaletteMode.CompactThreeColumns => TouchProductionCompact,
			_ => TouchProductionAutomatic
		};

		public static void SelectIosProductionPaletteMode(GameSettings settings, IosProductionPaletteMode mode)
		{
			settings.IosProductionPaletteMode = Enum.IsDefined(typeof(IosProductionPaletteMode), mode) ?
				mode : IosProductionPaletteMode.Automatic;
		}

		public static void ResetIosProductionPaletteMode(GameSettings settings)
		{
			settings.IosProductionPaletteMode = new GameSettings().IosProductionPaletteMode;
		}

		public static void BindIosProductionPaletteModeDropdown(Widget panel, GameSettings settings)
		{
			var dropdown = panel.GetOrNull<DropDownButtonWidget>("TOUCH_PRODUCTION_LAYOUT_DROPDOWN");
			if (dropdown == null)
				return;

			dropdown.OnMouseDown = _ => ShowIosProductionPaletteModeDropdown(dropdown, settings);
			dropdown.GetText = () => FluentProvider.GetMessage(
				IosProductionPaletteModeLabelKey(settings.IosProductionPaletteMode));
		}

		static void ShowIosProductionPaletteModeDropdown(
			DropDownButtonWidget dropdown, GameSettings settings)
		{
			ScrollItemWidget SetupItem(IosProductionPaletteMode mode, ScrollItemWidget itemTemplate)
			{
				var item = ScrollItemWidget.Setup(itemTemplate,
					() => settings.IosProductionPaletteMode == mode,
					() => SelectIosProductionPaletteMode(settings, mode));
				item.Get<LabelWidget>("LABEL").GetText = () =>
					FluentProvider.GetMessage(IosProductionPaletteModeLabelKey(mode));
				return item;
			}

			dropdown.ShowDropDown("LABEL_DROPDOWN_TEMPLATE", 500,
				IosProductionPaletteModes(), SetupItem);
		}

		public static void ShowMouseControlDropdown(DropDownButtonWidget dropdown, GameSettings s)
		{
			var options = new Dictionary<string, bool>()
			{
				{ FluentProvider.GetMessage(Classic), true },
				{ FluentProvider.GetMessage(Modern), false },
			};

			ScrollItemWidget SetupItem(string o, ScrollItemWidget itemTemplate)
			{
				var item = ScrollItemWidget.Setup(itemTemplate,
					() => s.UseClassicMouseStyle == options[o],
					() => s.UseClassicMouseStyle = options[o]);
				item.Get<LabelWidget>("LABEL").GetText = () => o;
				return item;
			}

			dropdown.ShowDropDown("LABEL_DROPDOWN_TEMPLATE", 500, options.Keys, SetupItem);
		}

		static void ShowMouseScrollDropdown(DropDownButtonWidget dropdown, GameSettings s)
		{
			var options = new Dictionary<string, MouseScrollType>()
			{
				{ FluentProvider.GetMessage(Disabled), MouseScrollType.Disabled },
				{ FluentProvider.GetMessage(Standard), MouseScrollType.Standard },
				{ FluentProvider.GetMessage(Inverted), MouseScrollType.Inverted },
				{ FluentProvider.GetMessage(Joystick), MouseScrollType.Joystick },
			};

			ScrollItemWidget SetupItem(string o, ScrollItemWidget itemTemplate)
			{
				var item = ScrollItemWidget.Setup(itemTemplate,
					() => s.MouseScroll == options[o],
					() => s.MouseScroll = options[o]);
				item.Get<LabelWidget>("LABEL").GetText = () => o;
				return item;
			}

			dropdown.ShowDropDown("LABEL_DROPDOWN_TEMPLATE", 500, options.Keys, SetupItem);
		}

		static void ShowZoomModifierDropdown(DropDownButtonWidget dropdown, GameSettings s)
		{
			var options = new Dictionary<string, Modifiers>()
			{
				{ ModifiersExts.DisplayString(Modifiers.Alt), Modifiers.Alt },
				{ ModifiersExts.DisplayString(Modifiers.Ctrl), Modifiers.Ctrl },
				{ ModifiersExts.DisplayString(Modifiers.Meta), Modifiers.Meta },
				{ ModifiersExts.DisplayString(Modifiers.Shift), Modifiers.Shift },
				{ ModifiersExts.DisplayString(Modifiers.None), Modifiers.None }
			};

			ScrollItemWidget SetupItem(string o, ScrollItemWidget itemTemplate)
			{
				var item = ScrollItemWidget.Setup(itemTemplate,
					() => s.ZoomModifier == options[o],
					() => s.ZoomModifier = options[o]);
				item.Get<LabelWidget>("LABEL").GetText = () => o;
				return item;
			}

			dropdown.ShowDropDown("LABEL_DROPDOWN_TEMPLATE", 500, options.Keys, SetupItem);
		}

		static void MakeMouseFocusSettingsLive()
		{
			var gameSettings = Game.Settings.Game;

			if (gameSettings.LockMouseWindow)
				Game.Renderer.GrabWindowMouseFocus();
			else
				Game.Renderer.ReleaseWindowMouseFocus();
		}
	}
}
