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
using System.Linq;
using OpenRA.Traits;
using OpenRA.Graphics;
using OpenRA.Primitives;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public static class FactionFlagPresentation
	{
		public static void Configure(ImageWidget flag)
		{
			Configure(flag, Game.ModData.Manifest.Id);
		}

		public static void ConfigureForWorld(ImageWidget flag, World world)
		{
			var icons = world.WorldActor.Info.TraitInfos<FactionInfo>().ToDictionary(f => f.InternalName, f => f.Icon);
			Configure(flag, Game.ModData.Manifest.Id, Game.ModData.RuntimeMapOverlay?.ModeId,
				f => f != null && icons.TryGetValue(f, out var icon) ? icon : null);
		}

		internal static void Configure(ImageWidget flag, string modId, string mode = null,
			Func<string, string> iconLookup = null, Func<string, string, Sprite> spriteLookup = null)
		{
			(string Collection, string Image) Art()
			{
				var faction = flag.GetImageName();
				return Resolve(modId, faction, mode, iconLookup?.Invoke(faction));
			}

			flag.GetImageCollection = () => Art().Collection;
			if (modId != "ra2")
				return;

			// Share the lobby's full flag regions, fitted to the small tooltip,
			// observer and replay slots without stretching or cropping the cloth.
			var getSprite = flag.GetSprite;
			var images = new CachedTransform<(string Collection, string Image), Sprite>(args =>
				(spriteLookup ?? ChromeProvider.GetImage)(args.Collection, args.Image));
			var scaled = new CachedTransform<(Sprite Sprite, float Scale), Sprite>(args =>
				new Sprite(args.Sprite.Sheet, args.Sprite.Bounds, args.Sprite.ZRamp,
					float3.Zero, args.Sprite.Channel, args.Sprite.BlendMode,
					args.Scale));
			flag.GetSprite = () =>
			{
				var art = Art();
				var sprite = art.Image == flag.GetImageName() ? getSprite() : images.Update(art);
				if (art.Collection == "flags" &&
					(flag.Bounds.Width <= 0 || sprite.Size.X <= flag.Bounds.Width) &&
					(flag.Bounds.Height <= 0 || sprite.Size.Y <= flag.Bounds.Height))
					return sprite;

				var height = flag.Bounds.Height > 0 ? Math.Min(21, flag.Bounds.Height) : 21;
				var scale = (float)height / sprite.Bounds.Height;
				if (flag.Bounds.Width > 0)
					scale = Math.Min(scale, (float)flag.Bounds.Width / sprite.Bounds.Width);
				return scaled.Update((sprite, scale));
			};
		}

		static (string Collection, string Image) Resolve(string modId, string faction, string mode, string icon) =>
			LobbyFactionCatalog.ResolveFlag(faction, mode, false, icon, modId);

		internal static string CollectionFor(string modId, string faction) => Resolve(modId, faction, null, null).Collection;
	}
}
