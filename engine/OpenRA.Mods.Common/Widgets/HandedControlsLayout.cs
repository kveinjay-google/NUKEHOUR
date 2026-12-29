using OpenRA.Primitives;

namespace OpenRA.Mods.Common.Widgets
{
 // Transform positions only. Artwork, captions and input coordinate systems stay upright.
 public static class HandedControlsLayout
 {
  public static Rectangle Reflect(Rectangle bounds, Rectangle area, bool leftHanded) =>
   !leftHanded || bounds.IsEmpty ? bounds : new Rectangle(area.Left + area.Right - bounds.Right, bounds.Y, bounds.Width, bounds.Height);

  // Persist one canonical layout so switching sides never destroys custom positions.
  public static int2 ReflectNormalized(int2 position, bool leftHanded) =>
   leftHanded ? new int2(10000 - position.X, position.Y) : position;

  public static int SidebarX(int screenWidth, int width, int safeLeft, bool leftHanded) =>
   leftHanded ? safeLeft : screenWidth - width;
 }
}
