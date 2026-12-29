using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Widgets
{
 // Children handle tactical controls first. Consume remaining keys to prevent
 // shortcuts from issuing orders through the opaque map to the game below.
 public sealed class TacticalMapWidget : ContainerWidget
 {
  public override bool HandleKeyPress(KeyInput e) => true;
 }
}
