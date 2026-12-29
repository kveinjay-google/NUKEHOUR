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
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets
{
	// Constructed directly by lobby/browser logic, including on AOT clients.
	// Stroked device silhouettes avoid font glyph and sprite availability dependencies.
	public sealed class RoomInputModeBadgeWidget : Widget
	{
		public bool ShowLabel = true;
		public Func<string> GetMode = () => "any";
		public Func<string> GetFont = () => "Regular";
		public Func<Color> GetColor = () => Color.White;

		public RoomInputModeBadgeWidget()
		{
			IgnoreMouseOver = true;
		}

		RoomInputModeBadgeWidget(RoomInputModeBadgeWidget other)
			: base(other)
		{
			ShowLabel = other.ShowLabel;
			GetMode = other.GetMode;
			GetFont = other.GetFont;
			GetColor = other.GetColor;
		}

		public override Widget Clone() => new RoomInputModeBadgeWidget(this);

		string Mode => GetMode() switch { "touch" => "touch", "mouse" => "mouse", _ => "any" };
		public string Label => FluentProvider.GetMessage("room-input-" + Mode);
		public int PreferredWidth => ShowLabel ? 38 + Game.Renderer.Fonts[GetFont()].Measure(Label).X : 34;

		public void PlaceBeforeTitle(LabelWidget title)
		{
			var width = Math.Min(PreferredWidth, Math.Max(0, title.Bounds.Width * 2 / 5));
			Bounds = new WidgetBounds(title.Bounds.X, title.Bounds.Y, width, title.Bounds.Height);
			title.Bounds.X += width + 6;
			title.Bounds.Width = Math.Max(0, title.Bounds.Width - width - 6);
		}

		public override void Draw()
		{
			if (Bounds.Width <= 0 || Bounds.Height <= 0)
				return;

			var color = GetColor();
			var scale = Math.Min(1f, Math.Min(Bounds.Height / 26f, Bounds.Width / 34f));
			var origin = new float3(RenderOrigin.X, RenderOrigin.Y + (Bounds.Height - 24 * scale) / 2, 0);
			var renderer = Game.Renderer.RgbaColorRenderer;
			void Line(float x1, float y1, float x2, float y2) => renderer.DrawLine(
				origin + new float3(x1 * scale, y1 * scale, 0),
				origin + new float3(x2 * scale, y2 * scale, 0), Math.Max(1f, 1.5f * scale), color);
			void Box(float x, float y, float w, float h)
			{
				Line(x, y, x + w, y);
				Line(x + w, y, x + w, y + h);
				Line(x + w, y + h, x, y + h);
				Line(x, y + h, x, y);
			}

			void Touch(float x, float s)
			{
				Box(x, 2, 14 * s, 20);
				Line(x + 5 * s, 19, x + 9 * s, 19);
				// An extended index finger touching the screen, with a folded palm.
				Line(x + 8 * s, 15, x + 8 * s, 8);
				Line(x + 8 * s, 8, x + 11 * s, 8);
				Line(x + 11 * s, 8, x + 11 * s, 12);
				Line(x + 11 * s, 12, x + 18 * s, 15);
				Line(x + 18 * s, 15, x + 17 * s, 22);
				Line(x + 17 * s, 22, x + 11 * s, 22);
				Line(x + 11 * s, 22, x + 5 * s, 15);
				Line(x + 5 * s, 15, x + 8 * s, 15);
			}

			void Mouse(float x, float y, float s)
			{
				Box(x, y + 7, 20 * s, 12);
				for (var row = 0; row < 2; row++)
					for (var key = 0; key < 4; key++)
						Line(x + (3 + key * 4) * s, y + 10 + row * 3,
							x + (4 + key * 4) * s, y + 10 + row * 3);
				Line(x + 5 * s, y + 16, x + 15 * s, y + 16);
				Box(x + 24 * s, y + 2, 7 * s, 13);
				Line(x + 27.5f * s, y + 3, x + 27.5f * s, y + 7);
				Line(x + 24 * s, y + 8, x + 31 * s, y + 8);
			}

			switch (Mode)
			{
				case "touch": Touch(7, 1); break;
				case "mouse": Mouse(1, 2, 1); break;
				default:
					Touch(1, 0.65f);
					Mouse(15, 3, 0.55f);
					break;
			}

			if (!ShowLabel)
				return;

			var textX = (int)Math.Ceiling(34 * scale) + 4;
			var font = Game.Renderer.Fonts[GetFont()];
			var text = WidgetUtils.TruncateText(Label, Math.Max(0, Bounds.Width - textX), font);
			if (font.Measure(text).X > Bounds.Width - textX)
				return;
			font.DrawText(text, RenderOrigin + new int2(textX,
				(Bounds.Height - font.Measure(text).Y - font.TopOffset) / 2), color);
		}
	}
}
