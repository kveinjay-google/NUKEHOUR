using System;
using OpenRA.Network;
using OpenRA.Graphics;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets
{
 // Capture only token gestures. Terrain panning continues through MapPreviewWidget.
 public sealed class LobbyDeploymentTokenWidget : Widget
 {
  public Func<Session.Client> Client;
  public Func<int> Number = () => 1;
  public Func<bool> IsDisabled = () => false;
  public Func<bool> IsHighlighted = () => false;
  public Action OnClick = () => { };
  public Action<int2?> DragChanged = _ => { };
  public Action<int2> Drop = _ => { };
  int2 origin;
  bool dragging;
  int? capturedClientId;

  public override bool HandleMouseInput(MouseInput mi)
  {
   if (mi.Event == MouseInputEvent.Down && mi.Button == MouseButton.Left)
   {
    if (IsDisabled() || !TakeMouseFocus(mi)) return true;
    capturedClientId = Client()?.Index;
    origin = mi.Location;
    dragging = false;
    OnClick();
    return true;
   }
   if (!HasMouseFocus) return false;
   if (mi.Event == MouseInputEvent.Move)
   {
    dragging |= (mi.Location - origin).LengthSquared > 64;
    if (dragging) DragChanged(mi.Location);
    return true;
   }
   if (mi.Event == MouseInputEvent.Up || mi.Event == MouseInputEvent.Cancel)
   {
    var submit = dragging && mi.Event == MouseInputEvent.Up && mi.Button == MouseButton.Left && !IsDisabled() && Client()?.Index == capturedClientId;
    var location = mi.Location;
    YieldMouseFocus(mi);
    if (submit) Drop(location);
    return true;
   }
   return true;
  }

  public override bool YieldMouseFocus(MouseInput mi)
  {
   dragging = false;
   DragChanged(null);
   return base.YieldMouseFocus(mi);
  }

  public override void TickOuter()
  {
   if (HasMouseFocus && (!IsVisible() || IsDisabled() || Client()?.Index != capturedClientId)) YieldMouseFocus(default);
   base.TickOuter();
  }

  public override void Draw()
  {
   var client = Client();
   if (client == null) return;
   var r = RenderBounds;
   var allied = Game.Settings.Game.MenuTheme == MenuThemeMode.TacticalRounded;
   var collection = allied ? IsHighlighted() ? "lobby-deployment-selected" : "lobby-deployment-card"
    : IsHighlighted() ? "lobby-metal-primary" : "lobby-metal-control";
   if (allied) LobbyPosterArt.DrawPanel(collection, r, 12);
   else RoundedWidgetClip.Draw(r, 10, () => LobbyPosterArt.DrawPanel(collection, r, 10));
   var dividerX = r.X + IconSize(r.Height) + 12;
   WidgetUtils.FillRectWithColor(new Rectangle(dividerX, r.Y + 10, 1, r.Height - 20), Color.FromArgb(100, 138, 171, 188));
   var iconSize = IconSize(r.Height);
   DrawToken(client, Number(), new Rectangle(r.X + 6, r.Y + (r.Height - iconSize) / 2, iconSize, iconSize), IsHighlighted(), IsDisabled());
  }

  public static int IconSize(int height) => Math.Min(36, height - 20);

  public static void DrawToken(Session.Client client, int number, Rectangle box, bool highlighted, bool disabled)
  {
   var ring = new Rectangle(box.X + 2, box.Y + 2, box.Width - 4, box.Height - 4);
   if (highlighted) WidgetUtils.FillEllipseWithColor(ring, Color.White);
   WidgetUtils.FillEllipseWithColor(new Rectangle(ring.X + 2, ring.Y + 2, ring.Width - 4, ring.Height - 4), client.Color);
   WidgetUtils.DrawSprite(ChromeProvider.GetImage("lobby-deployment-numbers",
    "group-" + Math.Clamp(number, 1, 8)), box.Location, box.Size);
   if (disabled)
   {
    WidgetUtils.FillEllipseWithColor(ring, Color.FromArgb(130, 8, 12, 16));
    WidgetUtils.DrawSprite(ChromeProvider.GetImage("campaign-lock-silver", "icon"), new int2(box.Right - 20, box.Bottom - 20), new int2(20, 20));
   }
  }

  public override Widget Clone() => throw new NotSupportedException("Deployment tokens bind to the live lobby.");
 }

 // A single stretched raster panel encloses the deployment controls.
 public sealed class LobbyDeploymentPanelWidget : Widget
 {
  public string Collection = "lobby-deployment-dock";
  public int Border = 16;
  public override void Draw()
  {
   if (Collection == "lobby-deployment-header")
    WidgetUtils.DrawSprite(ChromeProvider.GetImage(Collection, "panel"), RenderBounds.Location, RenderBounds.Size);
   else LobbyPosterArt.DrawPanel(Collection, RenderBounds, Border);
  }
  public override Widget Clone() => throw new NotSupportedException("Deployment panels are constructed by LobbyLogic.");
 }

 public sealed class LobbyDeploymentDragWidget : Widget
 {
  public Func<Session.Client> Client;
  public Func<int> Number = () => 1;
  public Func<int2> Position;
  public override Rectangle EventBounds => Rectangle.Empty;
  public override void Draw()
  {
   var client = Client();
   if (client == null) return;
   var position = Position();
   LobbyDeploymentTokenWidget.DrawToken(client, Number(), new Rectangle(position.X - 28, position.Y - 50, 56, 56), true, false);
  }
  public override Widget Clone() => throw new NotSupportedException("Deployment overlay is constructed by LobbyLogic.");
 }

 public sealed class LobbyDeploymentPopupWidget : ContainerWidget
 {
  public Action Close;
  public Action Refresh;
  bool outsidePressed;
  public override void TickOuter() => Refresh?.Invoke();
  public override void Draw() => WidgetUtils.FillRectWithColor(RenderBounds, Color.FromArgb(155, 0, 0, 0));
  public override bool HandleMouseInput(MouseInput mi)
  {
   if (mi.Button != MouseButton.Left) return true;
   if (mi.Event == MouseInputEvent.Down) outsidePressed = true;
   if (mi.Event == MouseInputEvent.Up && outsidePressed) Close();
   return true;
  }
  public override bool HandleKeyPress(KeyInput e)
  {
   if (e.Key == Keycode.ESCAPE) Close();
   return true;
  }
 }
}
