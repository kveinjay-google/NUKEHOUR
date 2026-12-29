#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is
 * made available under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version.
 */
#endregion

using System;
using OpenRA.Primitives;

namespace OpenRA.Mods.Common.Widgets.Logic
{
	public sealed class IosSettingsLayout
	{
		const int ReferenceWidth = 1180;
		const int ReferenceHeight = 720;
		const int PhoneHeightBreakpoint = 600;
		const int TabCount = 6;

		public bool Enabled { get; }
		public bool IsPhone { get; }
		public bool CompactSidebar { get; }
		public bool TabsAreHorizontal => Enabled && IsPhone && !CompactSidebar;
		public double LogicalPerPoint { get; }
		public double ViewportScale => LogicalPerPoint;
		public Rectangle SafeBounds { get; }
		public Rectangle Window { get; }
		public Rectangle Header { get; }
		public Rectangle Tabs { get; }
		public Rectangle Content { get; }
		public Rectangle ContentBody => Inset(Content, Point(10));
		public Rectangle NavigationFrame => Inset(Tabs, -Point(6));
		public Rectangle ContentFrame => Inset(Content, -Point(6));
		public Rectangle Footer { get; }
		public Rectangle Reset { get; }
		public Rectangle Back { get; }
		public Rectangle HotkeyHeader { get; }
		public Rectangle HotkeyList { get; }
		public Rectangle HotkeyFooter { get; }
		public int MinimumTarget { get; }
		public int RowHeight => MinimumTarget;
		public int SectionHeaderHeight { get; }
		public int HotkeyActionHeight => MinimumTarget;
		public int HotkeyColumns => IsPhone && Content.Width >= Point(480) ? 2 : 1;
		public int ScrollbarWidth => Point(24);
		public int SettingsScrollbarWidth => IsPhone ? 0 : ScrollbarWidth;
		public bool HotkeyScrollbarVisible => !IsPhone;
		public int HotkeyScrollbarWidth => HotkeyScrollbarVisible ? ScrollbarWidth : 0;
		public int ContentInset { get; }
		public int SidebarWidth => TabsAreHorizontal ? 0 : Tabs.Width;
		public int TabHeight { get; }
		public int TabGap { get; }
		public int ActionHeight => Reset.Height;
		public int WindowX => Window.X;
		public int WindowY => Window.Y;
		public int WindowWidth => Window.Width;
		public int WindowHeight => Window.Height;

		IosSettingsLayout(bool enabled, IosScreenSnapshot snapshot, MenuThemeMode theme = MenuThemeMode.SovietMetal, bool compactSidebar = false)
		{
			Enabled = enabled;
			LogicalPerPoint = enabled ? snapshot.LogicalPerPoint : 1;
			SafeBounds = enabled ? snapshot.SafeBounds : new Rectangle(0, 0, snapshot.EffectiveSize.Width, snapshot.EffectiveSize.Height);
			IsPhone = enabled && Math.Min(snapshot.NativePointSize.Width, snapshot.NativePointSize.Height) < PhoneHeightBreakpoint;
			CompactSidebar = enabled && (compactSidebar || IsPhone);
			MinimumTarget = Point(CompactSidebar ? 36 : 48);
			SectionHeaderHeight = Point(IsPhone ? 24 : 36);
			ContentInset = Point(CompactSidebar ? 10 : IsPhone ? 6 : 14);
			TabGap = Point(CompactSidebar ? 2 : IsPhone ? 4 : 8);
			TabHeight = Point(IsPhone ? 48 : 56);

			if (!enabled)
			{
				Window = SafeBounds;
				return;
			}

			// Keep wallpaper edge to edge. Constrain the interactive frame independently.
			Window = new Rectangle(0, 0, snapshot.EffectiveSize.Width, snapshot.EffectiveSize.Height);
			var inner = Inset(Window, ContentInset);
			if (CompactSidebar)
			{
				// Match the iPhone artwork openings, reserving a usable footer on short screens.
				var compactFrame = new SettingsFrameLayout(Window, theme, Point(82));
				var navigation = Inset(compactFrame.NavigationFrame, Point(6));
				Tabs = Rectangle.FromLTRB(Math.Max(navigation.Left, SafeBounds.Left + Point(6)), navigation.Top, navigation.Right, navigation.Bottom);
				var content = Inset(compactFrame.ContentFrame, Point(6));
				Content = Rectangle.FromLTRB(content.Left, content.Top,
					Math.Min(content.Right, SafeBounds.Right - Point(6)), content.Bottom);
				Header = new Rectangle(Content.X, Content.Y, Content.Width, 0);
				var compactFooterTop = Math.Min(compactFrame.FooterButtonTop(MinimumTarget, SafeBounds.Bottom),
					SafeBounds.Bottom - MinimumTarget - Point(2));
				Footer = new Rectangle(Tabs.X, compactFooterTop, Content.Right - Tabs.X, MinimumTarget);
				Reset = new Rectangle(Tabs.X, Footer.Y, Tabs.Width, Footer.Height);
				Back = new Rectangle(Content.Right - Point(144), Footer.Y, Point(144), Footer.Height);
				HotkeyHeader = new Rectangle(ContentBody.X, ContentBody.Y, ContentBody.Width, MinimumTarget);
				HotkeyFooter = new Rectangle(ContentBody.X, ContentBody.Bottom - Point(56), ContentBody.Width, Point(56));
				HotkeyList = Rectangle.FromLTRB(ContentBody.Left, HotkeyHeader.Bottom + Point(6), ContentBody.Right, HotkeyFooter.Top - Point(6));
				return;
			}
			var regionGap = Point(IsPhone ? 4 : 8);
			var headerHeight = 0;
			var footerHeight = Point(48);
			var contentLeft = IsPhone ? inner.X : Window.X + (int)(Window.Width * .23);
			var contentRight = IsPhone ? inner.Right : Window.X + (int)(Window.Width * .95);
			var headerTop = IsPhone ? Window.Y : Window.Y + Math.Max(ContentInset, (int)(Window.Height * .17));
			Header = new Rectangle(contentLeft, headerTop, contentRight - contentLeft, headerHeight);
			var frame = new SettingsFrameLayout(Window, theme);
			var footerTop = IsPhone ? inner.Bottom - footerHeight : frame.FooterButtonTop(footerHeight, SafeBounds.Bottom - Point(8));
			Footer = new Rectangle(contentLeft, footerTop, contentRight - contentLeft, footerHeight);

			if (IsPhone)
			{
				Tabs = new Rectangle(inner.X, Header.Bottom, inner.Width, TabHeight);
				var contentTop = Tabs.Bottom + regionGap;
				Content = Rectangle.FromLTRB(inner.Left, contentTop, inner.Right, Footer.Top - regionGap);
				var actionWidth = (Footer.Width - TabGap) / 2;
				Reset = new Rectangle(Footer.X, Footer.Y, actionWidth, Footer.Height);
				Back = Rectangle.FromLTRB(Reset.Right + TabGap, Footer.Top, Footer.Right, Footer.Bottom);
			}
			else
			{
				var navigationTop = Header.Top;
				var sidebarWidth = Math.Max(MinimumTarget, (int)(Window.Width * .145));
				var bodyBottom = Window.Y + (int)(Window.Height * .82);
				var tabsHeight = bodyBottom - navigationTop;
				Tabs = new Rectangle(Window.X + (int)(Window.Width * .04), navigationTop, sidebarWidth, tabsHeight);
				Content = Rectangle.FromLTRB(contentLeft, Header.Bottom, contentRight, bodyBottom);
				Reset = new Rectangle(Tabs.X, Footer.Y, Math.Max(sidebarWidth, Point(180)), Footer.Height);
				var backWidth = Math.Min(Point(220), Math.Max(MinimumTarget, Footer.Width / 3));
				Back = new Rectangle(Footer.Right - backWidth, Footer.Y, backWidth, Footer.Height);
			}

			var hotkeyGap = Point(IsPhone ? 2 : 8);
			var hotkeyFooterHeight = Point(IsPhone ? 64 : 72);
			HotkeyHeader = new Rectangle(ContentBody.X, ContentBody.Y, ContentBody.Width, MinimumTarget);
			HotkeyFooter = new Rectangle(ContentBody.X, ContentBody.Bottom - hotkeyFooterHeight, ContentBody.Width, hotkeyFooterHeight);
			HotkeyList = Rectangle.FromLTRB(
				ContentBody.Left,
				HotkeyHeader.Bottom + hotkeyGap,
				ContentBody.Right,
				HotkeyFooter.Top - hotkeyGap);
		}

		public static IosSettingsLayout ForPlatform(bool isIos)
		{
			var size = new Size(ReferenceWidth, ReferenceHeight);
			return new IosSettingsLayout(isIos, new IosScreenSnapshot(size, size, default));
		}

		public static IosSettingsLayout ForViewport(bool isIos, int viewportWidth, int viewportHeight)
		{
			var size = new Size(viewportWidth, viewportHeight);
			return new IosSettingsLayout(isIos, new IosScreenSnapshot(size, size, default));
		}

		public static IosSettingsLayout ForScreen(
			bool isIos, Size effectiveSize, Size nativePointSize, IosSafeAreaInsets safeAreaInsets, MenuThemeMode theme = MenuThemeMode.SovietMetal)
		{
			return new IosSettingsLayout(isIos, new IosScreenSnapshot(effectiveSize, nativePointSize, safeAreaInsets), theme);
		}

		public static IosSettingsLayout ForSnapshot(bool isIos, IosScreenSnapshot snapshot, MenuThemeMode theme = MenuThemeMode.SovietMetal, bool compactSidebar = false)
		{
			return new IosSettingsLayout(isIos, snapshot, theme, compactSidebar);
		}

		// A settings-only renderer preview: this never publishes metrics or changes the host platform.
		public static IosSettingsLayout ForPreview(string preview, Size effectiveSize, MenuThemeMode theme = MenuThemeMode.SovietMetal)
		{
			if (preview == "phone")
				return ForScreen(true, effectiveSize, new Size(844, 390), new IosSafeAreaInsets(47, 0, 47, 21), theme);
			if (preview == "tablet")
				return ForScreen(true, effectiveSize, new Size(1180, 820), new IosSafeAreaInsets(0, 0, 0, 20), theme);

			return ForScreen(false, effectiveSize, effectiveSize, default, theme);
		}

		public int Scale(int value)
		{
			return Enabled ? Point(value) : value;
		}

		public int ScaleY(int value)
		{
			return Enabled ? Point(value) : value;
		}

		public Rectangle TabBounds(int index)
		{
			if (index < 0 || index >= TabCount)
				throw new ArgumentOutOfRangeException(nameof(index));

			if (!TabsAreHorizontal)
			{
				var height = Math.Max(1, (Tabs.Height - (TabCount - 1) * TabGap) / TabCount);
				return new Rectangle(Tabs.X, Tabs.Y + index * (height + TabGap), Tabs.Width, height);
			}

			var availableWidth = Tabs.Width - (TabCount - 1) * TabGap;
			var baseWidth = availableWidth / TabCount;
			var remainder = availableWidth % TabCount;
			var x = Tabs.X + index * (baseWidth + TabGap) + Math.Min(index, remainder);
			var width = baseWidth + (index < remainder ? 1 : 0);
			return new Rectangle(x, Tabs.Y, width, Tabs.Height);
		}

		public double RowVerticalScale(int originalHeight, int minimumTouchHeight, bool isSectionHeader)
		{
			var sourceHeight = Math.Max(1, originalHeight);
			var targetHeight = isSectionHeader ? SectionHeaderHeight : RowHeight;
			var scale = targetHeight / (double)sourceHeight;
			if (minimumTouchHeight > 0)
				scale = Math.Max(scale, MinimumTarget / (double)minimumTouchHeight);

			return Math.Max(1, scale);
		}

		public double ScrollContentHorizontalScale(
			int originalScrollWidth, int originalScrollbarWidth, int newScrollWidth)
		{
			var originalContentWidth = Math.Max(1, originalScrollWidth - originalScrollbarWidth);
			var newContentWidth = Math.Max(1, newScrollWidth - SettingsScrollbarWidth);
			return newContentWidth / (double)originalContentWidth;
		}

		public Rectangle TransformBoundsFromOriginal(
			Rectangle originalBounds, double horizontalScale, double verticalScale,
			bool scalePosition, bool isTouchTarget)
		{
			var width = ScaleCoordinate(originalBounds.Width, horizontalScale);
			var height = ScaleCoordinate(originalBounds.Height, verticalScale);
			if (isTouchTarget)
			{
				width = Math.Max(MinimumTarget, width);
				height = Math.Max(MinimumTarget, height);
			}

			return new Rectangle(
				ScaleCoordinate(originalBounds.X, horizontalScale),
				scalePosition ? ScaleCoordinate(originalBounds.Y, verticalScale) : originalBounds.Y,
				width, height);
		}

		public int HotkeyItemWidth(int contentWidth)
		{
			var gap = Scale(6);
			var availableWidth = Math.Max(MinimumTarget, contentWidth - HotkeyScrollbarWidth - gap);
			return Math.Max(MinimumTarget, (availableWidth - (HotkeyColumns - 1) * gap) / HotkeyColumns);
		}

		int Point(int value) => Math.Max(1, (int)Math.Ceiling(value * LogicalPerPoint));

		static int ScaleCoordinate(int value, double scale) =>
			(int)Math.Round(value * scale, MidpointRounding.AwayFromZero);

		static Rectangle Inset(Rectangle bounds, int inset)
		{
			var horizontal = Math.Min(inset, Math.Max(0, (bounds.Width - 1) / 2));
			var vertical = Math.Min(inset, Math.Max(0, (bounds.Height - 1) / 2));
			return new Rectangle(bounds.X + horizontal, bounds.Y + vertical,
				Math.Max(1, bounds.Width - 2 * horizontal), Math.Max(1, bounds.Height - 2 * vertical));
		}
	}
}
