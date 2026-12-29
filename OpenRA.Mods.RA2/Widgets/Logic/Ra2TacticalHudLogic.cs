using System;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Mods.Common.Traits;
using OpenRA.Mods.Common.Widgets;
using OpenRA.Mods.RA2.Orders;
using OpenRA.Mods.RA2.Widgets;
using OpenRA.Primitives;
using OpenRA.Traits;
using OpenRA.Widgets;

namespace OpenRA.Mods.RA2.Widgets.Logic
{
 public sealed class Ra2TacticalHudLogic : ChromeLogic
 {
  bool open;
  int selectedGroup = -1;

  public static bool CanCommand(bool replay, bool paused, bool gameOver, bool hasPlayer, bool hasSelection) =>
   !replay && !paused && !gameOver && hasPlayer && hasSelection;

  [ObjectCreator.UseCtor]
  public Ra2TacticalHudLogic(Widget widget, World world, WorldRenderer worldRenderer)
  {
   var production = widget.Get("SIDEBAR_PRODUCTION");
   var sidebarTop = widget.Get("SIDEBAR_BACKGROUND_TOP");
   var expand = widget.Get<ButtonWidget>("RADAR_EXPAND");
   var mini = widget.Get<RadarWidget>("RADAR_MINIMAP");
   var overlay = widget.Get("TACTICAL_MAP");
   var radar = overlay.Get<RadarWidget>("TACTICAL_RADAR");
   var frame = overlay.Get("TACTICAL_FRAME");
   var radarFrame = overlay.Get("TACTICAL_RADAR_FRAME");
   var groups = world.WorldActor.TraitOrDefault<IControlGroups>();
   var close = overlay.Get<ButtonWidget>("TACTICAL_CLOSE");
   var offline = overlay.Get<LabelWidget>("TACTICAL_OFFLINE");
   overlay.IsVisible = () => open;
   expand.IsVisible = () => !open;
   expand.OnClick = () => { world.CancelInputMode(); selectedGroup = -1; radar.HighlightedControlGroup = -1; open = true; };
   close.OnClick = () => { radar.YieldMouseFocus(default); open = false; };
   radar.IsEnabled = mini.IsEnabled;
   radar.ShowControlGroups = true;
   offline.IsVisible = () => !mini.IsEnabled();
   bool OwnLive(Actor a) => a.Owner == world.LocalPlayer && a.IsInWorld && !a.IsDead && !a.Disposed;
   bool CanIssue() => CanCommand(world.IsReplay, world.Paused || world.PredictedPaused, world.IsGameOver, world.LocalPlayer != null,
    world.Selection.Actors.Any(OwnLive));
   for (var i = 0; i < 10; i++)
   {
    var group = i;
    var button = overlay.Get<ButtonWidget>("TACTICAL_GROUP_" + (group + 1));
    button.IsDisabled = () => groups == null || group >= groups.Groups.Length || !groups.GetActorsInControlGroup(group).Any(OwnLive);
    button.IsHighlighted = () => selectedGroup == group;
    var icon = button.Get<ImageWidget>("ICON");
    icon.GetImageCollection = () => TouchFactionSkin.CommandGlyphCollection(TouchFactionSkin.Active);
    WidgetUtils.BindButtonIcon(button);
    button.OnClick = () =>
    {
     world.CancelInputMode();
     groups.SelectControlGroup(group);
     selectedGroup = group;
     radar.HighlightedControlGroup = group;
    };
   }

   radar.OnMapClick = (cell, input) =>
   {
    if (!open || !mini.IsEnabled() || !CanIssue()) return;
    // UI only: all actions still pass through the standard validated network orders.
    var mi = new MouseInput { Button = Game.Settings.Game.MouseButtonPreference.Action,
     Event = MouseInputEvent.Down, Modifiers = input.Modifiers, IsTouch = input.IsTouch };
    var generator = new Ra2UnitOrderGenerator();
    var target = Target.FromCell(world, cell);
    // Resolve visible enemies directly from the radar tap; terrain taps retain normal movement.
    var enemy = world.Actors.Where(a => a.IsInWorld && !a.IsDead && !a.Disposed &&
      a.Owner.RelationshipWith(world.LocalPlayer) == PlayerRelationship.Enemy &&
      a.Info.HasTraitInfo<ITargetableInfo>() && !world.FogObscures(a))
     .Select(a => (Actor: a, Distance: (radar.CellToMinimapPixel(world.Map.CellContaining(a.CenterPosition)) - input.Location).LengthSquared))
     .Where(a => a.Distance <= 144).OrderBy(a => a.Distance).ThenBy(a => a.Actor.ActorID).FirstOrDefault().Actor;
    if (enemy != null) target = Target.FromActor(enemy);
    var orders = generator.OrderTarget(world, target, cell, mi).Where(o => o != null).ToArray();
    orders.PlayVoiceForOrders();
    // Mixed groups may include transports: prefer attack feedback whenever a combat unit attacks.
    var feedback = orders.FirstOrDefault(o => o.OrderString == "Attack" || o.OrderString == "ForceAttack")
     ?? orders.FirstOrDefault(o => o.OrderString == "Move");
    if (feedback != null) radar.ShowOrderFeedback(feedback);
    var flashed = false;
    foreach (var order in orders)
    {
     if (!flashed && !order.SuppressVisualFeedback)
     {
      var visualTarget = order.VisualFeedbackTarget.Type != TargetType.Invalid ? order.VisualFeedbackTarget : order.Target;
      foreach (var notify in world.WorldActor.TraitsImplementing<INotifyOrderIssued>())
       flashed |= notify.OrderIssued(world, order.OrderString, visualTarget);
     }
     world.IssueOrder(order);
    }
   };

   Action updateLayout = () =>
   {
    var size = Game.Renderer.Resolution;
    var metrics = IosScreenMetrics.SnapshotFor(size);
    var touch = Platform.IsIOS;
    var scale = touch ? (float)metrics.LogicalPerPoint : 1f;
    int Safe(double value) => touch ? metrics.LogicalPoints(value) : 0;
    var layout = TacticalHudLayout.Create(size, Safe(metrics.SafeAreaInsets.Left), Safe(metrics.SafeAreaInsets.Right),
     Safe(metrics.SafeAreaInsets.Top), Safe(metrics.SafeAreaInsets.Bottom), scale);
    void Place(Widget w, Rectangle r)
    {
     w.Bounds = new WidgetBounds(r.X, r.Y, r.Width, r.Height);
     // YAML parent-size expressions are evaluated only when widgets initialize.
     foreach (var image in w.Children.OfType<ImageWidget>())
      image.Bounds = new WidgetBounds(0, 0, r.Width, r.Height);
    }
    var leftHanded = Game.Settings.Game.LeftHandedMode;
    var safeLeft = Safe(metrics.SafeAreaInsets.Left);
    production.Bounds.X = HandedControlsLayout.SidebarX(size.Width, production.Bounds.Width, safeLeft, leftHanded);
    sidebarTop.Bounds.X = HandedControlsLayout.SidebarX(size.Width, sidebarTop.Bounds.Width, safeLeft, leftHanded);
    var sidebarBounds = production.RenderBounds;
    worldRenderer.Viewport.SetObscuredHorizontalMargins(
     leftHanded ? Math.Max(0, sidebarBounds.Right) : 0,
     leftHanded ? 0 : Math.Max(0, size.Width - sidebarBounds.Left));
    Place(expand, TacticalHudLayout.MinimapExpandButton(mini.RenderBounds, expand.Parent.RenderOrigin, scale));
    overlay.Bounds = new WidgetBounds(0, 0, size.Width, size.Height);
    var inset = Math.Max(8, (int)(14 * scale));
    Place(frame, new Rectangle(0, 0, size.Width, size.Height));
    Place(radarFrame, layout.Map);
    var radarBounds = new Rectangle(layout.Map.X + inset, layout.Map.Y + inset,
     Math.Max(1, layout.Map.Width - 2 * inset), Math.Max(1, layout.Map.Height - 2 * inset));
    Place(radar, radarBounds);
    Place(offline, radarBounds);
    for (var i = 0; i < 10; i++)
     Place(overlay.Get("TACTICAL_GROUP_" + (i + 1)), layout.Button(i, scale));
    Place(close, layout.Button(10, scale));

   };
   widget.Get<LogicTickerWidget>("TACTICAL_TICKER").OnTick = updateLayout;
   // Snapshot camera restoration runs before the first UI tick. Establish the
   // sidebar's visible viewport now so the saved edge position is not clamped
   // against an incorrectly unobscured screen.
   updateLayout();
  }
 }
}
