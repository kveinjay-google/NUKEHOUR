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
using OpenRA.Graphics;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets
{
	public class ImageWidget : Widget
	{
		public readonly string TooltipTemplate;
		public readonly string TooltipContainer;

		public string ImageCollection = "";
		public string ImageName = "";
		public bool ClickThrough = true;
		public bool StretchToFit;
		internal bool SpacedWordmark;
		public bool CoverToFit;
		public float2 CoverAlignment = new float2(0.5f, 0.5f);
		public int CornerRadius;
		public Func<string> GetImageName;
		public Func<string> GetImageCollection;
		public Func<Sprite> GetSprite;

		[FluentReference]
		public string TooltipText;

		readonly Lazy<TooltipContainerWidget> tooltipContainer;
		public Func<string> GetTooltipText;

		readonly CachedTransform<(string, string), Sprite> getImageCache = new(
			((string Collection, string Image) args) => ChromeProvider.GetImage(args.Collection, args.Image));

		public ImageWidget()
		{
			GetImageName = () => ImageName;
			GetImageCollection = () => ImageCollection;
			var tooltipCache = new CachedTransform<string, string>(s => !string.IsNullOrEmpty(s) ? FluentProvider.GetMessage(s) : "");
			GetTooltipText = () => tooltipCache.Update(TooltipText);
			tooltipContainer = Exts.Lazy(() =>
				Ui.Root.Get<TooltipContainerWidget>(TooltipContainer));

			GetSprite = () => getImageCache.Update((GetImageCollection(), GetImageName()));
		}

		protected ImageWidget(ImageWidget other)
			: base(other)
		{
			ClickThrough = other.ClickThrough;
			StretchToFit = other.StretchToFit;
			SpacedWordmark = other.SpacedWordmark;
			CoverToFit = other.CoverToFit;
			CoverAlignment = other.CoverAlignment;
			CornerRadius = other.CornerRadius;
			ImageName = other.ImageName;
			GetImageName = other.GetImageName;
			ImageCollection = other.ImageCollection;
			GetImageCollection = other.GetImageCollection;

			TooltipTemplate = other.TooltipTemplate;
			TooltipContainer = other.TooltipContainer;
			GetTooltipText = other.GetTooltipText;
			tooltipContainer = Exts.Lazy(() =>
				Ui.Root.Get<TooltipContainerWidget>(TooltipContainer));

			GetSprite = () => getImageCache.Update((GetImageCollection(), GetImageName()));
		}

		public override Widget Clone() { return new ImageWidget(this); }

		public override void Draw() => RoundedWidgetClip.Draw(RenderBounds, CornerRadius, DrawImage);

		void DrawImage()
		{
			var sprite = GetSprite();
			if (sprite == null || ReferenceEquals(sprite, ChromeProvider.MissingArtSprite))
			{
				WidgetUtils.FillRectWithColor(RenderBounds, Color.Black);
				return;
			}

			if (SpacedWordmark && ImageCollection == "nh-front-logo" && ImageName == "brand")
				SovietFrontEnd.DrawBrand(sprite, RenderBounds, centered: false);
			else if (CoverToFit)
			{
				var scale = Math.Max(RenderBounds.Width / sprite.Size.X, RenderBounds.Height / sprite.Size.Y);
				var size = new float2(sprite.Size.X * scale, sprite.Size.Y * scale);
				Game.Renderer.EnableScissor(RenderBounds);
				try
				{
					WidgetUtils.DrawSprite(sprite, new float2(RenderBounds.X + (RenderBounds.Width - size.X) * CoverAlignment.X,
						RenderBounds.Y + (RenderBounds.Height - size.Y) * CoverAlignment.Y), size);
				}
				finally { Game.Renderer.DisableScissor(); }
			}
			else if (StretchToFit)
				WidgetUtils.DrawSprite(sprite, RenderOrigin, RenderBounds.Size);
			else
				WidgetUtils.DrawSprite(sprite, RenderOrigin);
		}

		public override bool HandleMouseInput(MouseInput mi)
		{
			return !ClickThrough && RenderBounds.Contains(mi.Location);
		}

		public override void MouseEntered()
		{
			if (TooltipContainer == null || GetTooltipText == null)
				return;

			tooltipContainer.Value.SetTooltip(TooltipTemplate, new WidgetArgs() { { "getText", GetTooltipText } });
		}

		public override void MouseExited()
		{
			if (TooltipContainer == null)
				return;

			tooltipContainer.Value.RemoveTooltip();
		}
	}
}
