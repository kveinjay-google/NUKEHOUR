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
	public class ScrollItemWidget : ButtonWidget
	{
		public new string Background = "scrollitem";
		public readonly bool EnableChildMouseOver = false;
		public string ItemKey;
		public int CornerRadius;

		CachedTransform<(bool, bool, bool, bool, bool), Sprite[]> getPanelCache;

		[ObjectCreator.UseCtor]
		public ScrollItemWidget(ModData modData)
			: base(modData)
		{
			IsVisible = () => false;
			VisualHeight = 0;
			getPanelCache = WidgetUtils.GetCachedStatefulPanelImages(Background);
		}

		protected ScrollItemWidget(ScrollItemWidget other)
			: base(other)
		{
			IsVisible = () => false;
			VisualHeight = 0;
			Key = other.Key;
			Background = other.Background;
			CornerRadius = other.CornerRadius;
			EnableChildMouseOver = other.EnableChildMouseOver;
			getPanelCache = WidgetUtils.GetCachedStatefulPanelImages(Background);
		}

		public override void Initialize(WidgetArgs args)
		{
			base.Initialize(args);

			// HACK: We want to default IgnoreChildMouseOver to true in this widget
			// but still allow it to be disabled
			IgnoreChildMouseOver = !EnableChildMouseOver;
		}

		public Func<bool> IsSelected = () => false;

		public void SetBackground(string background)
		{
			Background = background;
			getPanelCache = WidgetUtils.GetCachedStatefulPanelImages(background);
		}

		public override void Draw() => RoundedWidgetClip.Draw(RenderBounds, CornerRadius, DrawBackground);

		void DrawBackground()
		{
			if (string.IsNullOrEmpty(Background))
				return;

			// PERF: Only check for ourself or our direct children
			var hover = Ui.MouseOverWidget == this;
			if (!IgnoreChildMouseOver && !hover)
				hover = Children.Contains(Ui.MouseOverWidget);

			if ((LobbyPosterArt.SovietConsole && SovietFrontEnd.Resolve(Background) != SovietFrontEnd.Material.Original) ||
				WidgetUtils.UsesStretchedMetalPanel(Background))
			{
				var suffix = IsDisabled() ? "-disabled" : Depressed ? "-pressed" :
					IsSelected() || IsHighlighted() ? "-highlighted" : hover ? "-hover" : "";
				var collection = Background + suffix;
				if (SovietFrontEnd.Draw(collection, RenderBounds)) return;
				if (ChromeProvider.TryGetPanelImages(collection) == null)
					collection = Background;
				LobbyPosterArt.DrawPanel(collection, RenderBounds);
				return;
			}

			WidgetUtils.DrawPanel(RenderBounds, getPanelCache.Update((IsDisabled(), Depressed, hover, false, IsSelected() || IsHighlighted())));
		}

		public override Widget Clone() { return new ScrollItemWidget(this); }

		public static ScrollItemWidget Setup(ScrollItemWidget template, Func<bool> isSelected, Action onClick)
		{
			var w = template.Clone() as ScrollItemWidget;
			w.IsVisible = () => true;
			w.IsSelected = isSelected;
			w.OnClick = onClick;
			return w;
		}

		public static ScrollItemWidget Setup(ScrollItemWidget template, Func<bool> isSelected, Action onClick, Action onDoubleClick)
		{
			var w = Setup(template, isSelected, onClick);
			w.OnDoubleClick = onDoubleClick;
			return w;
		}

		public static ScrollItemWidget Setup(string key, ScrollItemWidget template, Func<bool> isSelected, Action onClick, Action onDoubleClick)
		{
			var w = Setup(template, isSelected, onClick);
			w.OnDoubleClick = onDoubleClick;
			w.ItemKey = key;
			return w;
		}
	}
}
