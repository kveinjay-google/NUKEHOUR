using System;
using OpenRA.Primitives;

namespace OpenRA.Mods.Common.Widgets
{
 // Radar textures use unprojected cell-space, which can start above projected bounds.
 public readonly struct RadarMapProjection
 {
  public readonly Rectangle MapRect;
  public readonly Rectangle Source;
  public readonly float Scale;
  readonly int cellWidth;

  public RadarMapProjection(Rectangle area, Rectangle source, int cellWidth)
  {
   Source = source;
   this.cellWidth = cellWidth;
   Scale = Math.Min(area.Width / (float)Math.Max(1, source.Width), area.Height / (float)Math.Max(1, source.Height));
   var width = Math.Max(1, (int)(Scale * source.Width));
   var height = Math.Max(1, (int)(Scale * source.Height));
   MapRect = new Rectangle(area.X + (area.Width - width) / 2, area.Y + (area.Height - height) / 2, width, height);
  }

  public int2 PixelAt(MPos cell)
  {
   var shift = cellWidth == 2 ? cell.V & 1 : .5f;
   return new int2(MapRect.X + (int)((cellWidth * cell.U - Source.X + shift) * Scale),
    MapRect.Y + (int)((cell.V - Source.Y + .5f) * Scale));
  }

  public MPos CellAt(int2 pixel)
  {
   var v = (int)Math.Floor((pixel.Y - MapRect.Y) / Scale) + Source.Y;
   var shift = cellWidth == 2 ? (v & 1) - 1 : 0;
   var u = (int)Math.Floor(((pixel.X - MapRect.X) / Scale + Source.X - shift) / cellWidth);
   return new MPos(u, v);
  }
 }
}
