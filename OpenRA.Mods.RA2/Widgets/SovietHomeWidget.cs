#region Copyright & License Information
/*
 * This file is part of OpenRA, which is free software. It is made
 * available under the terms of the GNU General Public License, version 3
 * or any later version. For more information, see COPYING.
 */
#endregion

using System;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Widgets
{
	// The background fills the entire viewport. Only the controls and the
	// wordmark follow the safe rectangle, including asymmetric landscape insets.
	public sealed class SovietHomeLayout
	{
		public readonly WidgetBounds Brand, Commander, Language, Audio, Exit;
		public readonly WidgetBounds Previous, Next, SceneTitle;
		public readonly WidgetBounds[] Routes = new WidgetBounds[4];
		public readonly WidgetBounds[] Footer = new WidgetBounds[4];

		public SovietHomeLayout(IosScreenSnapshot screen, bool touch)
		{
			var safe = screen.SafeBounds;
			var w = safe.Width;
			var h = safe.Height;
			var compact = touch && screen.IsCompactPhone;
			var target = touch ? screen.LogicalPoints(48) : 40;
			var edge = Math.Max(2, Math.Min(w * 43 / 1000, h / 14));
			if (compact && safe.X > 0)
				edge = Math.Max(2, edge / 3);

			var left = safe.Left + edge;
			var right = safe.Right - edge;
			var span = right - left;
			var footerHeight = Math.Min(h / 6, Math.Max(target, h * 85 / 1000));
			var footerTop = safe.Bottom - footerHeight - (compact ? 0 : h / 32);
			for (var i = 0; i < Footer.Length; i++)
			{
				var x = left + i * span / Footer.Length;
				var end = left + (i + 1) * span / Footer.Length;
				Footer[i] = new WidgetBounds(x, footerTop, end - x, footerHeight);
			}

			var headerHeight = Math.Min(h / 6, Math.Max(target, h * 61 / 1000));
			var headerTop = safe.Top + (compact ? 0 : h * 31 / 1000);
			var headerWidth = Math.Min(span / 7, headerHeight);
			var exitWidth = touch ? 0 : headerWidth * 3 / 2;
			Exit = new WidgetBounds(right - exitWidth, headerTop, exitWidth, headerHeight);
			Audio = new WidgetBounds(Exit.Left - headerWidth, headerTop, headerWidth, headerHeight);
			Language = new WidgetBounds(Audio.Left - headerWidth, headerTop, headerWidth, headerHeight);

			var column = Math.Min(span / 2, Math.Max(w * 345 / 1000, Math.Min(h * 5 / 8, w * 42 / 100)));
			if (!compact)
				column = Math.Min(w * 35 / 100, h * 63 / 100);

			var brandHeight = compact ? headerHeight : h * 11 / 100;
			Brand = new WidgetBounds(left + column / 16, safe.Top + (compact ? 0 : h * 71 / 1000),
				column * 7 / 8, brandHeight);
			Commander = new WidgetBounds(Brand.Right, headerTop, Math.Max(0, Language.Left - Brand.Right), headerHeight);

			// Reserve room for four separate buttons even on short phones. Prefer
			// 48 pt, reducing evenly only when header + footer leave less than that.
			var preferredTop = safe.Top + h * 26 / 100;
			var preferredBottom = safe.Top + h * 72 / 100;
			var bottom = Math.Min(footerTop, Math.Max(preferredBottom,
				Math.Min(footerTop - h / 90, preferredTop + Routes.Length * target)));
			var top = Math.Max(Brand.Bottom, Math.Min(preferredTop, bottom - Routes.Length * target));
			for (var i = 0; i < Routes.Length; i++)
			{
				var y = top + i * (bottom - top) / Routes.Length;
				var end = top + (i + 1) * (bottom - top) / Routes.Length;
				Routes[i] = new WidgetBounds(left, y, column, end - y);
			}

			var arrow = Math.Min(span / 9, Math.Max(target, h / 20));
			var markerWidth = Math.Min(span / 10, h / 9);
			var arrowY = footerTop - arrow - (compact ? 0 : h * 45 / 1000);
			Next = new WidgetBounds(right - arrow, arrowY, arrow, arrow);
			Previous = new WidgetBounds(Next.Left - markerWidth - arrow, arrowY, arrow, arrow);
			var titleWidth = Math.Max(0, Math.Min(Previous.Left - Routes[0].Right - edge, h * 235 / 1000));
			SceneTitle = new WidgetBounds(Previous.Left - titleWidth, arrowY, titleWidth, arrow);
		}
	}

	public sealed class SovietHomeWidget : ContainerWidget
	{
		[FluentReference] const string Commander = "label-front-commander";
		[FluentReference] const string Steel = "label-front-steel";
		[FluentReference] const string Fleet = "label-front-fleet";
		[FluentReference] const string Storm = "label-front-storm";

		static readonly string[] HomeIds = { "FRONT_SINGLEPLAYER", "FRONT_MULTIPLAYER", "FRONT_REPLAYS", "FRONT_SETTINGS" };
		static readonly string[] SingleIds = { "FRONT_SKIRMISH", "FRONT_CAMPAIGN", "FRONT_LOAD", "FRONT_BACK" };
		static readonly string[] Footer = { "FRONT_CONTENT", "FRONT_THANKS", "FRONT_ABOUT", "FRONT_RECOMMENDATIONS" };
		static readonly string[] Scenes = { "nh-front-steel", "nh-front-fleet", "nh-front-storm" };
		static readonly string[] Titles = { Steel, Fleet, Storm };
		static readonly string[] Counts = { "01 / 03", "02 / 03", "03 / 03" };

		readonly SovietHomeButtonWidget[] home = new SovietHomeButtonWidget[HomeIds.Length];
		readonly SovietHomeButtonWidget[] single = new SovietHomeButtonWidget[SingleIds.Length];
		SovietHomeLayout layout;
		IosScreenSnapshot lastScreen;
		string sceneTitle, commander;
		int scene;
		int selected;
		bool inSingleplayer;

		public SovietHomeWidget() { }

		SovietHomeWidget(SovietHomeWidget other)
			: base(other)
		{
			scene = other.scene;
			selected = other.selected;
			inSingleplayer = other.inSingleplayer;
		}

		public override Widget Clone() => new SovietHomeWidget(this);

		public static int StepScene(int current, bool next) =>
			(current + (next ? 1 : Scenes.Length - 1)) % Scenes.Length;

		void SwitchScene(bool next)
		{
			scene = StepScene(scene, next);
			sceneTitle = FluentProvider.GetMessage(Titles[scene]);
		}

		void EnsureLayout()
		{
			var screen = IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution, forTouchControls: true);
			var size = screen.EffectiveSize;
			var origin = Parent.ChildOrigin;
			if (layout != null && lastScreen.EffectiveSize == size && lastScreen.NativePointSize == screen.NativePointSize &&
				lastScreen.SafeBounds == screen.SafeBounds && Bounds.X == -origin.X && Bounds.Y == -origin.Y &&
				Bounds.Width == size.Width && Bounds.Height == size.Height && home[0].Bounds.Width == layout.Routes[0].Width)
				return;

			lastScreen = screen;
			layout = new SovietHomeLayout(screen, Platform.IsTouchFirst);
			Bounds = new WidgetBounds(-origin.X, -origin.Y, size.Width, size.Height);
			var actions = Get("FRONT_ACTIONS");
			actions.Bounds = new WidgetBounds(0, 0, size.Width, size.Height);
			actions.Get("FRONT_SLIDE").Bounds = actions.Bounds;
			for (var i = 0; i < layout.Routes.Length; i++)
			{
				home[i] = actions.Get<SovietHomeButtonWidget>(HomeIds[i]);
				single[i] = actions.Get<SovietHomeButtonWidget>(SingleIds[i]);
				home[i].Bounds = single[i].Bounds = layout.Routes[i];
			}

			for (var i = 0; i < Footer.Length; i++)
				actions.Get(Footer[i]).Bounds = layout.Footer[i];

			Get("FRONT_AUDIO").Bounds = layout.Audio;
			Get("FRONT_LANGUAGE").Bounds = layout.Language;
			Get("FRONT_EXIT").Bounds = layout.Exit;
			var previous = Get<ButtonWidget>("FRONT_PREVIOUS");
			var next = Get<ButtonWidget>("FRONT_NEXT");
			previous.Bounds = layout.Previous;
			next.Bounds = layout.Next;
			previous.OnClick = () => SwitchScene(false);
			next.OnClick = () => SwitchScene(true);
			sceneTitle = FluentProvider.GetMessage(Titles[scene]);
			commander = FluentProvider.GetMessage(Commander);
		}

		public override void Tick() => EnsureLayout();

		public override void Draw()
		{
			EnsureLayout();
			// Only one of the two groups can receive input. Reset focus on
			// level changes, but keep the last action on return from a dialog.
			if (inSingleplayer != single[0].IsVisible())
			{
				inSingleplayer = single[0].IsVisible();
				selected = 0;
			}

			var routes = inSingleplayer ? single : home;
			for (var i = 0; i < routes.Length; i++)
			{
				var button = routes[i];
				if (button.IsDisabled())
					continue;

				if (routes[selected].IsDisabled() || button.IsVisuallyPressed || button.IsHighlighted() ||
					(!Platform.IsTouchFirst && Ui.MouseOverWidget == button))
					selected = i;
			}

			for (var i = 0; i < routes.Length; i++)
				routes[i].Selected = i == selected && !routes[i].IsDisabled();

			var viewport = RenderBounds;
			var art = ChromeProvider.GetImage(Scenes[scene], "background");
			var scale = Math.Max(viewport.Width / art.Size.X, viewport.Height / art.Size.Y);
			var width = (int)Math.Ceiling(scale * art.Size.X);
			var height = (int)Math.Ceiling(scale * art.Size.Y);
			WidgetUtils.DrawSprite(art, new float2((viewport.Width - width) / 2, (viewport.Height - height) / 2), new Size(width, height));

			// Preserve the tank on the right while keeping the labels legible on
			// narrower displays that crop away some of the source's dark margin.
			var shade = Color.FromArgb(95, 3, 7, 11);
			var fade = Color.Transparent;
			WidgetUtils.FillRectWithColor(new Rectangle(0, 0, layout.Routes[0].Right * 5 / 4, viewport.Height),
				shade, fade, fade, shade);
			var footer = layout.Footer;
			var rail = footer[0].Top;
			var bottom = Color.FromArgb(226, 3, 7, 11);
			WidgetUtils.FillRectWithColor(Rectangle.FromLTRB(0, rail - footer[0].Height, viewport.Right, rail),
				fade, fade, bottom, bottom);
			WidgetUtils.FillRectWithColor(Rectangle.FromLTRB(0, rail, viewport.Right, viewport.Bottom), bottom);
			var line = Color.FromArgb(104, 225, 207, 173);
			WidgetUtils.FillRectWithColor(new Rectangle(footer[0].Left, rail, footer[3].Right - footer[0].Left, 1), line);
			for (var i = 1; i < footer.Length; i++)
				WidgetUtils.FillRectWithColor(new Rectangle(footer[i].Left, rail + footer[i].Height / 3, 1, footer[i].Height / 3), line);

			SovietFrontEnd.DrawBrand(ChromeProvider.GetImage("nh-front-logo", "brand"), layout.Brand.ToRectangle(), centered: true);
			DrawCommander();
			DrawSceneNavigation();
		}

		void DrawCommander()
		{
			var box = layout.Commander;
			var name = Game.Settings.Player.Name;
			if (string.IsNullOrWhiteSpace(name) || name == "NUKE HOUR")
				name = commander;
			var width = Math.Min(box.Width, box.Height * 4);
			if (width < box.Height * 2)
				return;

			var font = SovietHomeButtonWidget.TextFont(box.Height * 37 / 100);
			var text = WidgetUtils.TruncateText(name, width - box.Height, font);
			var x = box.Right - box.Height / 5 - font.Measure(text).X;
			var y = box.Y + box.Height / 2;
			SovietHomeButtonWidget.Write(font, text, x, y, SovietHomeButtonWidget.Ivory);
			SovietHomeButtonWidget.Write(font, "★", x - box.Height * 3 / 5, y, SovietHomeButtonWidget.Gold);
		}

		void DrawSceneNavigation()
		{
			var box = layout.SceneTitle;
			var centerY = box.Y + box.Height / 2;
			var title = SovietHomeButtonWidget.TextFont(Math.Min(box.Width / 8, box.Height * 48 / 100));
			var counter = SovietHomeButtonWidget.TextFont(Math.Min(box.Width / 12, box.Height * 39 / 100));
			var space = box.Height / 4;
			var x = box.Right - title.Measure(sceneTitle).X;
			var countX = x - space - counter.Measure(Counts[scene]).X;
			if (countX >= box.Left)
				SovietHomeButtonWidget.Write(counter, Counts[scene], countX, centerY, SovietHomeButtonWidget.Gold);
			if (x >= box.Left)
				SovietHomeButtonWidget.Write(title, sceneTitle, x, centerY, SovietHomeButtonWidget.Ivory);

			var step = (layout.Next.Left - layout.Previous.Right) / Scenes.Length;
			var thickness = Math.Max(2, box.Height / 13);
			for (var i = 0; i < Scenes.Length; i++)
			{
				var color = i == scene ? Color.FromArgb(255, 225, 48, 17) : Color.FromArgb(135, 177, 173, 166);
				WidgetUtils.FillRectWithColor(new Rectangle(layout.Previous.Right + i * step + step / 10,
					centerY - thickness / 2, step * 4 / 5, thickness), color);
			}
		}
	}
}
