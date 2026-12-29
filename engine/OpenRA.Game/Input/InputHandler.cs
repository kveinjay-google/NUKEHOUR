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

using OpenRA.Widgets;

namespace OpenRA
{
	public class NullInputHandler : IInputHandler
	{
		// ignore all input
		public void ModifierKeys(Modifiers mods) { }
		public void OnKeyInput(KeyInput input) { }
		public void OnTextInput(string text) { }
		public void OnMouseInput(MouseInput input)
		{
			// A touch can be interrupted while loading swaps in the null handler.
			// Cancel still needs to release the widget that owned the old gesture,
			// but must never activate it or forward any other input.
			if (input.Event == MouseInputEvent.Cancel)
				Ui.HandleInput(input);
		}
	}

	public class DefaultInputHandler : IInputHandler
	{
		readonly World world;
		public DefaultInputHandler(World world)
		{
			this.world = world;
		}

		static Widget RestrictedMenuRoot()
		{
			var window = Ui.CurrentWindow();
			return RoomInputPolicy.IsNavigationWindow(window?.Id) ? window : Ui.Root.GetOrNull("MENU_ROOT");
		}

		public bool AllowsTouchInput => RoomInputPolicy.AllowsSource(RoomInputPolicy.ForWorld(world), true);
		public Modifiers FilterHardwareModifiers(Modifiers mods) => RoomInputPolicy.HardwareModifiers(RoomInputPolicy.ForWorld(world), mods);

		public void ModifierKeys(Modifiers mods)
		{
			Game.HandleModifierKeys(FilterHardwareModifiers(mods));
		}

		public void OnKeyInput(KeyInput input)
		{
			Sync.RunUnsynced(world, () =>
			{
				// Keyboard commands remain available alongside either pointer input mode.
				// Ui retains text focus and modal dispatch for the active interface.
				Ui.HandleKeyPress(input);
			});
		}

		public void OnTextInput(string text)
		{
			Sync.RunUnsynced(world, () => Ui.HandleTextInput(text));
		}

		public void OnMouseInput(MouseInput input)
		{
			Sync.RunUnsynced(world, () =>
			{
				if (input.Event == MouseInputEvent.Cancel ||
					RoomInputPolicy.AllowsSource(RoomInputPolicy.ForWorld(world), input.IsTouch))
				{
					Ui.HandleInput(input);
					return;
				}

				var menu = RestrictedMenuRoot();
				var options = Ui.Root.GetOrNull("OPTIONS_BUTTON");
				var focus = Ui.MouseFocusWidget;
				var menuFocus = false;
				for (var ancestor = focus; ancestor != null; ancestor = ancestor.Parent)
					menuFocus |= ancestor == menu || ancestor == options;
				// A forbidden device may remain connected while a permitted touch drag
				// owns focus. Its motion must not cancel or release that gesture.
				if (menuFocus && focus.HandleMouseInputOuter(input))
					return;
				if (menu?.HandleMouseInputOuter(input) != true)
					options?.HandleMouseInputOuter(input);
			});
		}
	}

	public class MouseButtonPreference
	{
		public MouseButton Action => Game.Settings.Game.UseClassicMouseStyle ? MouseButton.Left : MouseButton.Right;

		public MouseButton Cancel => Game.Settings.Game.UseClassicMouseStyle ? MouseButton.Right : MouseButton.Left;
	}
}
