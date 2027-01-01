// Copyright (c) NUKE HOUR contributors. Licensed under GPL-3.0-or-later.
using System;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
 public sealed class ConfirmationPromptWidget : Widget
 {
  public bool SaveArchiveStyle;
  readonly Widget backdrop;
  [ObjectCreator.UseCtor]
  public ConfirmationPromptWidget() { backdrop=Ui.CurrentWindow(); }
  public override Rectangle EventBounds => new Rectangle(0,0,Game.Renderer.Resolution.Width,Game.Renderer.Resolution.Height);
  public override bool HandleMouseInput(MouseInput mi) => true;
  public override void Draw()
  {
   backdrop?.DrawOuter();
   WidgetUtils.FillRectWithColor(EventBounds,Color.FromArgb(150,0,0,0));
   if (LobbyPosterArt.SovietConsole)
   {
    SovietFrontEnd.Draw(SovietOnlineLayout.Panel, RenderBounds);
    WidgetUtils.FillRectWithColor(new Rectangle(RenderBounds.X, RenderBounds.Y, RenderBounds.Width, 2), Color.FromArgb(255,205,65,36));
    return;
   }
   if (SaveArchiveStyle)
   {
    new SaveGalleryFrameWidget { Background = "cc-save-chassis", Bounds = new WidgetBounds(RenderBounds.X, RenderBounds.Y, RenderBounds.Width, RenderBounds.Height) }.Draw();
    return;
   }
   if (Game.Settings.Game.MenuTheme==MenuThemeMode.TacticalRounded)
   {
    LobbyPosterArt.DrawPanel("lobby-metal-panel",RenderBounds,4);
    return;
   }
   var r=RenderBounds;
   var soviet=Game.Settings.Game.MenuTheme==MenuThemeMode.SovietMetal;
   WidgetUtils.FillRectWithColor(r,Color.FromArgb(255,29,33,38));
   WidgetUtils.FillRectWithColor(new Rectangle(r.X+2,r.Y+2,r.Width-4,3),Color.FromArgb(255,158,165,172));
   WidgetUtils.FillRectWithColor(new Rectangle(r.X+2,r.Bottom-4,r.Width-4,2),Color.FromArgb(255,8,11,15));
   WidgetUtils.FillRectWithColor(new Rectangle(r.X+2,r.Y+5,2,r.Height-9),Color.FromArgb(255,105,113,122));
   WidgetUtils.FillRectWithColor(new Rectangle(r.Right-4,r.Y+5,2,r.Height-9),Color.FromArgb(255,105,113,122));
   WidgetUtils.FillRectWithColor(new Rectangle(r.X+18,r.Y+12,36,2),soviet?Color.FromArgb(255,188,61,45):Color.FromArgb(255,64,158,199));
  }
 }

 public sealed class RoomPasswordPromptWidget : Widget
 {
  readonly Widget backdrop;
  [ObjectCreator.UseCtor]
  public RoomPasswordPromptWidget() { backdrop=Ui.CurrentWindow(); }
  public override Rectangle EventBounds => new Rectangle(0,0,Game.Renderer.Resolution.Width,Game.Renderer.Resolution.Height);
  public override bool HandleMouseInput(MouseInput mi) => true;
  public override void Draw()
  {
   backdrop?.DrawOuter();
   WidgetUtils.FillRectWithColor(EventBounds,Color.FromArgb(150,0,0,0));
   LobbyPosterArt.DrawPanel("lobby-metal-panel",RenderBounds,4);
  }
 }

 public sealed class RoomPasswordPromptLayout
 {
  public WidgetBounds Panel { get; }
  public WidgetBounds Title { get; }
  public WidgetBounds Room { get; }
  public WidgetBounds Password { get; }
  public WidgetBounds Error { get; }
  public WidgetBounds Cancel { get; }
  public WidgetBounds Join { get; }
  public int LabelWidth { get; }

  public RoomPasswordPromptLayout(IosScreenSnapshot screen)
  {
   var safe=screen.SafeBounds;
   var phone=screen.IsCompactPhone;
   var margin=screen.LogicalPoints(phone?16:32);
   var w=Math.Max(1,Math.Min(screen.LogicalPoints(760),safe.Width-2*margin));
   var h=Math.Max(1,Math.Min(screen.LogicalPoints(420),safe.Height-2*margin));
   Panel=new WidgetBounds(safe.X+(safe.Width-w)/2,safe.Y+(safe.Height-h)/2,w,h);
   var pad=screen.LogicalPoints(phone?16:32);
   var gap=screen.LogicalPoints(phone?8:12);
   var inner=Math.Max(1,w-2*pad);
   var titleHeight=screen.LogicalPoints(36);
   var rowHeight=screen.LogicalPoints(48);
   var errorHeight=screen.LogicalPoints(32);
   var actionHeight=screen.LogicalPoints(48);
   Title=new WidgetBounds(pad,pad,inner,titleHeight);
   var buttonWidth=(inner-gap)/2;
   Cancel=new WidgetBounds(pad,h-pad-actionHeight,buttonWidth,actionHeight);
   Join=new WidgetBounds(pad+buttonWidth+gap,Cancel.Y,buttonWidth,actionHeight);
   var contentHeight=2*rowHeight+errorHeight+2*gap;
   var top=Title.Bottom+gap+Math.Max(0,(Cancel.Y-Title.Bottom-2*gap-contentHeight)/2);
   Room=new WidgetBounds(pad,top,inner,rowHeight);
   Password=new WidgetBounds(pad,Room.Bottom+gap,inner,rowHeight);
   Error=new WidgetBounds(pad,Password.Bottom+gap,inner,errorHeight);
   LabelWidth=Math.Min(screen.LogicalPoints(phone?160:190),inner/3);
  }
 }

 public sealed class RoomPasswordPromptLayoutLogic : ChromeLogic
 {
  readonly Widget root;
  string previous;
  [ObjectCreator.UseCtor]
  public RoomPasswordPromptLayoutLogic(Widget widget) { root=widget; Tick(); }
  public override void Tick()
  {
   var screen=SovietOnlineLayout.Screen(Game.Renderer.Resolution);
   var state=screen.EffectiveSize+"/"+screen.NativePointSize+"/"+screen.SafeBounds;
   if(state==previous)return;
   previous=state;
   var l=new RoomPasswordPromptLayout(screen);
   root.Bounds=l.Panel;
   root.Get("PROMPT_TITLE").Bounds=l.Title;
   root.Get("ROOM_LABEL").Bounds=new WidgetBounds(l.Room.X,l.Room.Y,l.LabelWidth,l.Room.Height);
   var room=root.Get<LabelWidget>("ROOM_NAME");
   var field=new WidgetBounds(l.Room.X+l.LabelWidth,l.Room.Y,l.Room.Width-l.LabelWidth,l.Room.Height);
   root.Get("ROOM_FIELD").Bounds=field;
   room.Bounds=new WidgetBounds(field.X+8,field.Y,Math.Max(1,field.Width-16),field.Height);
   root.Get("PROMPT_TEXT").Bounds=new WidgetBounds(l.Password.X,l.Password.Y,l.LabelWidth,l.Password.Height);
   root.Get("INPUT_TEXT").Bounds=new WidgetBounds(l.Password.X+l.LabelWidth,l.Password.Y,l.Password.Width-l.LabelWidth,l.Password.Height);
   root.Get("PASSWORD_ERROR").Bounds=l.Error;
   root.Get("CANCEL_BUTTON").Bounds=l.Cancel;
   root.Get("ACCEPT_BUTTON").Bounds=l.Join;
   if (SovietOnlineLayout.Enabled)
   {
    SovietOnlineLayout.Skin(root);
    SovietOnlineLayout.Chassis(root);
    SovietOnlineLayout.Title(root,root.Get<LabelWidget>("PROMPT_TITLE"));
   }
  }
 }
}
