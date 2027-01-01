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
	// Keep ButtonWidget's standard mouse, touch, keyboard and disabled handling.
	// A route, a footer item and a utility have the same input and feedback path.
	public sealed class SovietHomeButtonWidget : ButtonWidget
	{
		public string Icon;
		public bool Route;
		internal bool Selected;
		internal static readonly Color Ivory = Color.FromArgb(255, 249, 239, 217);
		internal static readonly Color Gold = Color.FromArgb(255, 255, 200, 110);
		static readonly Color DisabledInk = Color.FromArgb(255, 150, 147, 139);

		[ObjectCreator.UseCtor]
		public SovietHomeButtonWidget(ModData modData)
			: base(modData)
		{
			VisualHeight = 0;
		}

		SovietHomeButtonWidget(SovietHomeButtonWidget other)
			: base(other)
		{
			Icon = other.Icon;
			Route = other.Route;
		}

		public override Widget Clone() => new SovietHomeButtonWidget(this);

		internal static SpriteFont TextFont(int size)
		{
			var key = size switch
			{
				>= 33 => "IosTitle",
				>= 30 => "Title",
				>= 27 => "MapBrowserTitle",
				>= 25 => "SettingsTitle",
				>= 22 => "BigBold",
				>= 19 => "IosTouchLabel",
				>= 16 => "SettingsBold",
				>= 13 => "Bold",
				>= 11 => "Small",
				_ => "TinyBold"
			};

			return Game.Renderer.Fonts[key];
		}

		internal static void DrawArt(Sprite image, Rectangle box, bool disabled = false)
		{
			if (box.Width <= 0 || box.Height <= 0 || image.Size.X <= 0 || image.Size.Y <= 0)
				return;

			var scale = Math.Min(box.Width / image.Size.X, box.Height / image.Size.Y);
			var x = box.X + (box.Width - image.Size.X * scale) / 2;
			var y = box.Y + (box.Height - image.Size.Y * scale) / 2;
			Game.Renderer.RgbaSpriteRenderer.DrawSprite(image, new float3(x, y, 0),
				scale, new float3(1, 1, 1), disabled ? .48f : 1f);
		}

		internal static void Write(SpriteFont font, string text, int left, int centerY, Color color)
		{
			var ink = font.MeasureGlyphBounds(text);
			var at = new float2(left - ink.X, centerY - ink.Y - ink.Height / 2);
			font.DrawTextWithShadow(text, at, color, Color.Black, 1);
		}

		static void Center(SpriteFont font, string text, Rectangle box, Color color)
		{
			var width = font.MeasureGlyphBounds(text).Width;
			if (width > box.Width)
				font.DrawFittedLabel(text, new float2(box.X + box.Width / 2, box.Y + box.Height / 2),
					box.Width, box.Height, color, Color.Transparent);
			else
				Write(font, text, box.X + (box.Width - width) / 2, box.Y + box.Height / 2, color);
		}

		public override void Draw()
		{
			var box = RenderBounds;
			var disabled = IsDisabled();
			var pressed = !disabled && IsVisuallyPressed;
			var active = !disabled && (pressed || IsHighlighted() || !Platform.IsTouchFirst && Ui.MouseOverWidget == this);
			if (Route)
			{
				DrawRoute(box, disabled, pressed, Selected || active);
				return;
			}

			if (active)
				WidgetUtils.FillRectWithColor(box, Color.FromArgb(pressed ? 148 : 88, 139, 33, 18));
			var color = disabled ? DisabledInk : active ? Gold : Ivory;
			if (!string.IsNullOrEmpty(Icon))
			{
				DrawFooter(box, color, disabled);
				return;
			}

			switch (Id)
			{
				case "FRONT_PREVIOUS":
				case "FRONT_NEXT":
					Center(TextFont(box.Height * 72 / 100), Id == "FRONT_PREVIOUS" ? "‹" : "›", box, Gold);
					break;
				case "FRONT_AUDIO":
					var size = box.Height * 47 / 100;
					var image = ChromeProvider.GetImage("nh-front-icons", Game.Settings.Sound.Mute ? "mute" : "sound");
					DrawArt(image, new Rectangle(box.X + (box.Width - size) / 2, box.Y + (box.Height - size) / 2, size, size));
					break;
				default:
					Center(TextFont(box.Height * 36 / 100), GetText(), box, color);
					break;
			}
		}

		void DrawRoute(Rectangle box, bool disabled, bool pressed, bool selected)
		{
			var width = box.Width;
			var height = box.Height;
			var cy = box.Y + height / 2;
			var line = Color.FromArgb(76, 203, 192, 174);
			var clear = Color.Transparent;
			if (selected)
			{
				var red = pressed ? Color.FromArgb(255, 226, 54, 21) : Color.FromArgb(235, 191, 39, 16);
				var inset = Math.Max(1, height / 12);
				var field = new Rectangle(box.X, box.Y + inset, width, height - 2 * inset);
				WidgetUtils.FillRectWithColor(field, red, clear, clear, red);
				WidgetUtils.FillRectWithColor(new Rectangle(field.X, field.Y, Math.Max(3, width / 78), field.Height), Gold);
				if (Id != "FRONT_BACK")
				{
					var arrow = Rectangle.FromLTRB(box.Right - width / 9, box.Top, box.Right - width / 35, box.Bottom);
					Center(TextFont(height * 42 / 100), "»", arrow, Gold);
				}
			}
			else
			{
				var rule = new Rectangle(box.X + width / 21, box.Bottom - 1, width * 9 / 10, 1);
				WidgetUtils.FillRectWithColor(rule, line, clear, clear, line);
			}

			var iconWidth = Math.Min(width / 10, height * 63 / 100);
			var iconBox = new Rectangle(box.X + width * 12 / 100 - iconWidth / 2, cy - iconWidth / 2,
				iconWidth, iconWidth);
			if (Id == "FRONT_BACK")
				Center(TextFont(height * 55 / 100), "‹", iconBox, Gold);
			else
				DrawArt(ChromeProvider.GetImage("nh-front-icons", Icon), iconBox, disabled);

			var title = GetText();
			var x = box.X + width * 22 / 100;
			var end = box.X + width * 88 / 100;
			var font = TextFont(Math.Min(height * 34 / 100, width * 82 / 1000));
			var color = disabled ? DisabledInk : Ivory;
			var textWidth = font.Measure(title).X;
			if (textWidth > end - x)
				Center(font, title, Rectangle.FromLTRB(x, box.Top, end, box.Bottom), color);
			else
				Write(font, title, x, cy, color);
		}

		void DrawFooter(Rectangle box, Color color, bool disabled)
		{
			var text = GetText();
			var size = Math.Min(box.Height * 35 / 100, box.Width / 6);
			var gap = size * 2 / 3;
			var font = TextFont(Math.Min(box.Height * 28 / 100, box.Width * 9 / 100));
			var maxWidth = box.Width * 9 / 10 - size - gap;
			var textWidth = Math.Min(maxWidth, font.Measure(text).X);
			var x = box.X + (box.Width - size - gap - textWidth) / 2;
			DrawArt(ChromeProvider.GetImage("nh-front-icons", Icon),
				new Rectangle(x, box.Y + (box.Height - size) / 2, size, size), disabled);
			Center(font, text, new Rectangle(x + size + gap, box.Y, textWidth, box.Height), color);
		}
	}
}
