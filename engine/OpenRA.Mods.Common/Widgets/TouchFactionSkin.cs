#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is
 * made available under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using OpenRA.Graphics;
using OpenRA.Mods.Common.Widgets.Logic;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets
{
	public interface ITouchFactionSkinTarget
	{
		void ApplySkin(string skin);
	}

	public static class TouchFactionSkin
	{
		const string Default = "allies";
		static string active = Default;

		public static string Active => active;

		// Keep the production footer, edit icon and activation lights on their
		// parent theme. Only touch controls have optional country-specific art.
		public static string ActiveControls { get; private set; } = Default;

		public static string Resolve(string internalName)
		{
			if (string.IsNullOrEmpty(internalName))
				return Default;

			if (ChromeMetrics.TryGet("TouchFactionSuffix-" + internalName, out string touch))
				return Normalize(touch);
			if (ChromeMetrics.TryGet("FactionSuffix-" + internalName, out string fallback))
				return Normalize(fallback);

			return Default;
		}

		public static string ResolveForPlayer(string internalName, bool spectating) =>
			spectating ? Default : Resolve(internalName);

		public static string ActivateForPlayer(string internalName, bool spectating)
		{
			SetActive(ResolveForPlayer(internalName, spectating));
			if (!spectating && HasCountryControls(internalName))
				ActiveControls = internalName;

			return active;
		}

		public static void SetActive(string skin)
		{
			ActiveControls = active = Normalize(skin);
		}

		public static void ResetActive() => SetActive(Default);

		static bool HasCountryControls(string skin) => skin is "china" or "japan";

		static string ParentSkin(string skin) => HasCountryControls(skin) ? Resolve(skin) : Normalize(skin);

		internal static string JoystickPartCollection(string skin, string part)
		{
			if (!HasCountryControls(skin))
				return null;

			var collection = "eastasia-joystick-" + skin;
			return EastAsiaChrome.Has(collection, part) ? collection : null;
		}

		// A button can move between the ring, the rail and the edit tray.
		// Resolve by its original symbol, never by its current position.
		public static string ControlIconCollection(string skin, string image, string fallback)
		{
			if (!HasCountryControls(skin) || string.IsNullOrEmpty(image))
				return fallback;

			var action = image is "ios-deploy" or "ios-select-type" or "ios-force-attack";
			var collection = (action ? "eastasia-actions-" : "eastasia-shortcuts-") + skin;
			if (!EastAsiaChrome.Has(collection, image))
				return fallback;

			// BindButtonIcon appends -highlighted when an order is latched.
			// The collapse icon is drawn directly and does not need that variant.
			return image is "collapse" or "expand" || EastAsiaChrome.Has(collection + "-highlighted", image)
				? collection : fallback;
		}

		public static string CountryPanel(string skin)
		{
			if (!HasCountryControls(skin))
				return null;

			var name = "eastasia-quickbar-" + skin;
			if (ChromeProvider.Collections?.TryGetValue(name, out var atlas) != true ||
				atlas.PanelRegion is not { Length: 8 } || string.IsNullOrEmpty(atlas.Image))
				return null;

			// PanelRegion collections have no named regions. Check the mounted
			// files once per skin change, not while painting the panel.
			var files = Game.ModData?.DefaultFileSystem;
			bool Available(string path) => string.IsNullOrEmpty(path) || files == null || files.Exists(path);
			return Available(atlas.Image) && Available(atlas.Image2x) && Available(atlas.Image3x) ? name : null;
		}

		public static string JoystickCollection(string skin) =>
			"ios-touch-joystick-" + ParentSkin(skin);

		public static string ActionCollection(string skin) =>
			"ios-touch-actions-" + ParentSkin(skin);

		public static string QuickbarPanelCollection(string skin, bool expanded) =>
			(expanded ? "ios-touch-quickbar-panel-" : "ios-touch-quickbar-panel-compact-") + Normalize(skin);

		public static string QuickbarButtonCollection(string skin) =>
			"ios-touch-quickbar-button-" + Normalize(skin);

		public static string QuickbarToggleCollection(string skin) =>
			"ios-touch-quickbar-toggle-" + Normalize(skin);

		public static string CommandGlyphCollection(string skin) =>
			"ios-commandbar-glyphs-" + Normalize(skin);

		static string Normalize(string suffix)
		{
			return suffix == "allies" || suffix == "soviets" || suffix == "yuri" ? suffix : Default;
		}
	}
}
