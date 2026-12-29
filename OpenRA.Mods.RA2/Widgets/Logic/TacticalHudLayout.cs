using System;
using OpenRA.Primitives;

namespace OpenRA.Mods.RA2.Widgets.Logic
{
 public readonly struct TacticalHudLayout
 {
  public readonly Rectangle Header, Map, Footer;
  TacticalHudLayout(Rectangle header, Rectangle map, Rectangle footer)
  { Header = header; Map = map; Footer = footer; }

  public static Rectangle MinimapExpandButton(Rectangle preview, int2 parentOrigin, float scale)
  {
   var available = Math.Max(1, Math.Min(preview.Width, preview.Height));
   var padding = Math.Min(Math.Max(0, (int)Math.Round(4 * scale)), (available - 1) / 2);
   var edge = Math.Min(Math.Max(1, (int)Math.Round(44 * scale)), available - 2 * padding);
   return new Rectangle(preview.Right - padding - edge - parentOrigin.X,
    preview.Bottom - padding - edge - parentOrigin.Y, edge, edge);
  }

  public Rectangle Button(int index, float scale)
  {
   var gap = Math.Max(1, (int)Math.Round(8 * scale));
   if (index == 10)
    return new Rectangle(Header.Right - Header.Height, Header.Y, Header.Height, Header.Height);
   var columns = Footer.Width < Math.Max(1, (int)Math.Round(600 * scale)) ? 5 : 10;
   var rows = columns == 5 ? 2 : 1;
   var width = Math.Min(Math.Max(1, (int)Math.Round(64 * scale)), (Footer.Width - (columns - 1) * gap) / columns);
   var height = Math.Min(Math.Max(44, (int)Math.Round(48 * scale)), (Footer.Height - (rows - 1) * gap) / rows);
   width = height = Math.Min(width, height);
   var y = Footer.Y + (Footer.Height - rows * height - (rows - 1) * gap) / 2;
   var x = Footer.X + (Footer.Width - columns * width - (columns - 1) * gap) / 2;
   return new Rectangle(x + index % columns * (width + gap),
    y + index / columns * (height + gap), width, height);
  }

  public static TacticalHudLayout Create(Size size, int left, int right, int top, int bottom, float scale)
  {
   int P(int value) => Math.Max(1, (int)Math.Round(value * scale));
   var gap = P(24);
   var height = Math.Min(P(48), Math.Max(32, (size.Height - top - bottom) / 5));
   var x = left + gap;
   var width = Math.Max(1, size.Width - left - right - 2 * gap);
   var header = new Rectangle(x, top + gap, width, height);
   var footerHeight = (width < P(600) ? height * 2 + P(8) : height) + 2 * P(16);
   var footer = new Rectangle(x, size.Height - bottom - gap - footerHeight, width, footerHeight);
   var map = new Rectangle(x, header.Bottom + gap, width, Math.Max(1, footer.Top - header.Bottom - 2 * gap));
   return new TacticalHudLayout(header, map, footer);
  }
 }
}
