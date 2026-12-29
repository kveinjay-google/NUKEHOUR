using System;
using OpenRA.Primitives;

namespace OpenRA.Platforms.Default
{
 // Round shared edges once so adjacent clips never overlap or leave gaps.
 internal static class ScissorBounds
 {
  public static Rectangle Scale(int x, int y, int width, int height, float scale)
  {
   var left = (int)Math.Round(scale * (double)x);
   var top = (int)Math.Round(scale * (double)y);
   var right = (int)Math.Round(scale * ((double)x + Math.Max(0, width)));
   var bottom = (int)Math.Round(scale * ((double)y + Math.Max(0, height)));
   return Rectangle.FromLTRB(left, top, right, bottom);
  }
 }
}
