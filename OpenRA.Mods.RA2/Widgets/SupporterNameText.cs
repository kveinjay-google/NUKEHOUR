using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Widgets
{
	// The game font is UTF-16/monochrome. Keep emoji clusters intact and draw
	// licensed color glyphs alongside normal text, without tinting the artwork.
	public static class SupporterNameText
	{
		public static string[] Elements(string text)
		{
			var result = new List<string>();
			var iterator = StringInfo.GetTextElementEnumerator(text);
			while (iterator.MoveNext()) result.Add(iterator.GetTextElement());
			return result.ToArray();
		}

		public static string EmojiKey(string element)
		{
			var runes = element.EnumerateRunes().ToArray();
			if (!runes.Any(r => r.Value >= 0x1f000 || r.Value == 0xfe0f || r.Value == 0x20e3 ||
				r.Value >= 0x2600 && r.Value <= 0x27bf)) return null;
			// Twemoji omits VS16 for non-ZWJ glyph names; modifiers remain part of
			// the cluster so snowboarder + light skin is one correctly colored glyph.
			return string.Join("-", runes.Where(r => r.Value != 0xfe0f || element.Contains('\u200d'))
				.Select(r => r.Value.ToString("x", CultureInfo.InvariantCulture)));
		}

		static Sprite Emoji(string element)
		{
			var key = EmojiKey(element);
			return key == null ? null : ChromeProvider.TryGetImage("supporter-emoji", key);
		}

		public static int Width(string element, SpriteFont font)
			=> Emoji(element) != null ? font.Measure("国").Y + 2 : font.Measure(element).X;

		public static void Draw(string text, SpriteFont font, Rectangle bounds, Color color)
		{
			var elements = Elements(text);
			var widths = elements.Select(e => Width(e, font)).ToArray();
			var lineHeight = font.Measure("国").Y;
			var lines = new List<(int Start, int End, int Width)>();
			var start = 0;
			var width = 0;
			for (var i = 0; i < elements.Length; i++)
			{
				if (width > 0 && width + widths[i] > bounds.Width)
				{
					lines.Add((start, i, width)); start = i; width = 0;
				}
				width += widths[i];
			}
			lines.Add((start, elements.Length, width));
			var y = bounds.Y + (bounds.Height - lines.Count * lineHeight) / 2;
			foreach (var line in lines)
			{
				var x = bounds.X + (bounds.Width - line.Width) / 2;
				for (var i = line.Start; i < line.End; i++)
				{
					var sprite = Emoji(elements[i]);
					if (sprite != null) WidgetUtils.DrawSprite(sprite, new int2(x + 1, y), new int2(lineHeight, lineHeight));
					else font.DrawText(elements[i], new int2(x, y), color);
					x += widths[i];
				}
				y += lineHeight;
			}
		}
	}
}
