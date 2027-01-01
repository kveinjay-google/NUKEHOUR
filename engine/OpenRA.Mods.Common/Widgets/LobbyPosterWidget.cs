using System;
using System.Linq;
using OpenRA.Graphics;
using OpenRA.Primitives;
using OpenRA.Widgets;
using OpenRA.Mods.Common.Widgets.Logic;

namespace OpenRA.Mods.Common.Widgets
{
 // Stretch each nine-slice independently: tiling the generated gradient repeats bands.
 public static class LobbyPosterArt
 {
  public static bool UsesSovietRooms(MenuThemeMode theme) =>
   theme is MenuThemeMode.SovietMetal or MenuThemeMode.ClassicSoviet;
  public static bool IsMobileSoviet => Platform.IsIOS && UsesSovietRooms(Game.Settings.Game.MenuTheme);
  public static bool SovietRooms => Game.ModData?.Manifest.Id == "ra2" &&
   Game.Settings != null && UsesSovietRooms(Game.Settings.Game.MenuTheme);

  // Opt in from room components only. Other windows also use LobbyPosterButton.
  public static bool SovietConsole => Game.Settings?.Game.MenuTheme == MenuThemeMode.SovietMetal &&
   Game.ModData?.Manifest.Id == "ra2";
  public static string RoomPanel => SovietRooms ? "soviet-console-panel" : "lobby-metal-panel";
  public static string RoomControl => SovietRooms ? "soviet-console-control" : "lobby-metal-control";
  public static string RoomPrimary => SovietRooms ? "soviet-console-primary" : "lobby-metal-primary";

  // Share responsive room geometry while retaining theme-specific chrome.
  public static bool UsePosterLobby(MenuThemeMode theme,bool mobile) => true;
  public static string ResolveCollection(string collection,MenuThemeMode theme,bool mobile)
  {
   // Both themes now share the responsive layout, with independent chrome collections.
   return collection;
  }

  public static void DrawSovietBackdrop(Rectangle r,string background="lobby-machined-outer-frame")
  {
   WidgetUtils.FillRectWithColor(r,Color.FromArgb(255,12,12,12));
   // Keep the outer rails at a fixed size instead of stretching decorative wallpaper.
   DrawPanel(background,r,36);
  }

  // These roles are resolved here before the normal panel lookup.
  public const string SectionTitle = "soviet-console-section";
  public const string Chassis = "soviet-console-chassis";
  public const string Inset = "soviet-console-inset";

  public const string Matte = "soviet-console-matte";
  public const string MatteInset = "soviet-console-matte-inset";
  public const string MatteBar = "soviet-console-matte-title";

  sealed class MatteBadge : Widget
  {
   public override void Draw()
   {
    var r = RenderBounds;
    var h = r.Height;
    if (h <= 0) return;
    WidgetUtils.DrawSprite(ChromeProvider.GetImage("soviet-matte", "badge"),
     new int2(r.X, r.Y), new int2(h * 6 / 5, h));
    WidgetUtils.FillRectWithColor(new Rectangle(r.Right - 2, r.Y + h / 8, 2, h * 3 / 4),
     Color.FromArgb(255, 228, 193, 120));
   }
  }

  // Call after restoring the full title bounds on each layout. The emblem and
  // the localized title are centered together, within the device safe area.
  internal static void ArrangeMatteTitle(BackgroundWidget bar, LabelWidget title)
  {
   if (title == null || Game.Renderer == null) return;
   var b = title.Bounds;
   title.Font = b.Height >= 46 ? "Title" : b.Height >= 38 ? "SettingsTitle" : "IosTouchLabel";
   title.CenterVerticallyOnGlyphs = true;
   title.Align = TextAlign.Center;
   title.TextColor = Color.FromArgb(255, 255, 241, 210);
   var text = title.GetText() ?? "";
   var width = Game.Renderer.Fonts[title.Font].Measure(text).X;
   var badge = bar.GetOrNull<MatteBadge>("MATTE_BADGE");
   if (badge == null)
   {
    badge = new MatteBadge { Id = "MATTE_BADGE", IgnoreMouseOver = true };
    bar.AddChild(badge);
   }

   var h = Math.Min(52, b.Height - 2);
   var pad = h / 3;
   var markerWidth = h * 6 / 5 + pad;
   var prefix = markerWidth + pad;
   if (h < 12 || width <= 0 || width + prefix > b.Width)
   {
    badge.Bounds = default;
    return;
   }

   badge.Bounds = new WidgetBounds(b.X - bar.Bounds.X + (b.Width - width - prefix) / 2,
    b.Y - bar.Bounds.Y + (b.Height - h) / 2, markerWidth, h);
   title.Bounds = new WidgetBounds(b.X + prefix, b.Y, b.Width - prefix, b.Height);
  }

  internal static int TitleRuleWidth(int width, int height) =>
   Math.Max(0, Math.Min(width / 4, (width - Math.Max(320, 9 * height)) / 2));

  // The title sits directly on the chassis. Keep the center free of artwork.
  static void DrawSectionTitle(Rectangle r)
  {
   var span = TitleRuleWidth(r.Width, r.Height);
   if (span < 12) return;
   var y = r.Top + (r.Height - 2) / 2;
   DrawPanel("soviet-console-fill", new Rectangle(r.Left, y, span, 2), 0);
   DrawPanel("soviet-console-fill", new Rectangle(r.Right - span, y, span, 2), 0);
  }

  // Resolve before looking up chrome, including any interaction-state suffix.
  internal static Color? SolidPanelColor(string collection) =>
   collection == SovietOnlineLayout.Header || collection?.StartsWith(SovietOnlineLayout.Header + "-", StringComparison.Ordinal) == true
    ? Color.FromArgb(255, 23, 27, 31) : (Color?)null;

  public static void DrawPanel(string collection,Rectangle r,int border=10)
  {
   if (SovietFrontEnd.Draw(collection, r)) return;
   var inset = collection == MatteInset;
   var matte = collection == Matte || inset;
   if (matte)
   {
    collection = inset ? "lobby-metal-panel" : "settings-command-soviet";
    border = inset ? 23 : 22;
   }

   if (collection == MatteBar)
   {
    WidgetUtils.FillRectWithColor(r, Color.FromArgb(255, 7, 26, 39));
    return;
   }

   if (collection == SectionTitle)
   {
    DrawSectionTitle(r);
    return;
   }

   // The button atlas has a 122px center. Use full-size brushed metal on
   // large surfaces, with independent rails for the outer and inner panels.
   if (collection == Chassis)
   {
    WidgetUtils.FillRectWithColor(r, Color.FromArgb(255, 14, 16, 18));
    collection = "settings-command-soviet";
    border = 22;
   }
   else if (collection == Inset)
   {
    collection = "lobby-metal-panel";
    border = 23;
   }

   if (SolidPanelColor(collection) is Color fill)
   {
    WidgetUtils.FillRectWithColor(r, fill);
    return;
   }
   // Transparent image-only controls intentionally have no chrome collection.
   if(ChromeProvider.IsTransparentPanel(collection)) return;
   collection=ResolveCollection(collection,Game.Settings.Game.MenuTheme,Platform.IsIOS);
   // The map image shares its enclosing panel: never add a second frame.
   if(collection=="lobby-metal-map-preview-surface") return;
   if(IsMobileSoviet && collection.StartsWith("cc-mp-",StringComparison.Ordinal))
   {
    WidgetUtils.DrawPanel(collection,r);
    return;
   }
   var sprites=ChromeProvider.TryGetPanelImages(collection);
   if(sprites==null || (sprites.Length!=0 && sprites.Length!=9))
   {
    ChromeProvider.ReportMissingArt(collection);
    WidgetUtils.FillRectWithColor(r,Color.Black);
    return;
   }
   if(sprites.Length==0) return;
   var edge=Math.Min(border,Math.Min(r.Width,r.Height)/3);
   var xs=new[]{r.X,r.X+edge,r.Right-edge,r.Right};
   var ys=new[]{r.Y,r.Y+edge,r.Bottom-edge,r.Bottom};
   for(var row=0;row<3;row++) for(var col=0;col<3;col++)
   {
    // The matte fill replaces the stretched sheet, leaving only the original metal rails.
    if (matte && row == 1 && col == 1) continue;
    var sprite=sprites[row*3+col];
    if(sprite!=null && xs[col+1]>xs[col] && ys[row+1]>ys[row])
     WidgetUtils.DrawSprite(sprite,new int2(xs[col],ys[row]),new int2(xs[col+1]-xs[col],ys[row+1]-ys[row]));
   }

   if (matte)
   {
    var rail = Math.Min(inset ? 6 : 8, Math.Min(r.Width, r.Height) / 2);
    var top = inset ? Color.FromArgb(255, 12, 34, 49) : Color.FromArgb(255, 16, 43, 61);
    var bottom = Color.FromArgb(255, 8, 28, 41);
    if (r.Width > rail * 2 && r.Height > rail * 2)
     WidgetUtils.FillRectWithColor(new Rectangle(r.X + rail, r.Y + rail, r.Width - 2 * rail, r.Height - 2 * rail),
      top, top, bottom, bottom);
   }
  }
 }
 public sealed class LobbyPosterBackdropWidget : Widget
 {
  public override void Draw()
  {
   var r=RenderBounds;
   if(LobbyPosterArt.UsesSovietRooms(Game.Settings.Game.MenuTheme)) LobbyPosterArt.DrawSovietBackdrop(r);
   else
   {
    WidgetUtils.FillRectWithColor(r,Color.FromArgb(255,8,15,20));
    LobbyPosterArt.DrawPanel("cc-mp-lobby-background",r,0);
   }
  }
  public override Widget Clone()=>throw new NotSupportedException("Lobby backdrop is constructed by LobbyLogic.");
 }
 public sealed class LobbyPosterPanelWidget : BackgroundWidget
 {
  public bool PlainSurface;
  public bool StraightFrame;
  public int BorderSize=10;
  public override void Draw()
  {
   LobbyPosterArt.DrawPanel(Background,RenderBounds,BorderSize);
  }
 }

 // Transient light over the existing metal chrome. Interpolate across the rim in
 // screen space so thin highlights survive fractional UI scales on phones.
 readonly struct LobbySelectionLight
 {
  static readonly (float2 Corner, float2 Normal)[] Circle = MakeContour(16, false);
  static readonly (float2 Corner, float2 Normal)[] Card = MakeContour(5, true);
  readonly (float2 Corner, float2 Normal)[] contour;
  readonly float2 center;
  readonly float2 flat;

  static (float2, float2)[] MakeContour(int segments, bool roundedBox)
  {
   var count = segments + (roundedBox ? 1 : 0);
   var points = new (float2, float2)[4 * count];
   for (var q = 0; q < 4; q++)
   {
    var corner = new float2(q == 0 || q == 3 ? 1 : -1, q < 2 ? 1 : -1);
    for (var i = 0; i < count; i++)
    {
     var angle = (q + (double)i / segments) * Math.PI / 2;
     points[q * count + i] = (corner, new float2((float)Math.Cos(angle), (float)Math.Sin(angle)));
    }
   }

   return points;
  }

  public LobbySelectionLight(float2 origin, float2 halfFlat = default)
  {
   // RgbaColorRenderer already applies a half-pixel offset.
   center = origin - new float2(.5f, .5f);
   flat = halfFlat;
   contour = flat == float2.Zero ? Circle : Card;
  }

  public void Band(float from, float to, Color inner, Color outer)
  {
   from = Math.Max(0, from);
   if (to <= from) return;
   var renderer = Game.Renderer.RgbaColorRenderer;
   var last = contour[contour.Length - 1];
   var origin = center + last.Corner * flat;
   var a = origin + last.Normal * from;
   var b = origin + last.Normal * to;
   foreach (var point in contour)
   {
    origin = center + point.Corner * flat;
    var c = origin + point.Normal * to;
    var d = origin + point.Normal * from;
    renderer.FillRect(a, b, c, d, inner, outer, outer, inner);
    a = d;
    b = c;
   }
  }

  public static void DrawFaction(Rectangle rect)
  {
   var half = new float2(rect.Width * .5f, rect.Height * .5f);
   var rim = new LobbySelectionLight(new float2(rect.X, rect.Y) + half, half - new float2(5, 5));
   var red = Color.FromArgb(255, 18, 14);
   var core = Color.FromArgb(255, 244, 231);
   var halo = Color.FromArgb(122, red);
   rim.Band(0, 2.4f, Color.Transparent, red);
   rim.Band(2.4f, 3.2f, red, core);
   rim.Band(3.2f, 4.4f, core, core);
   rim.Band(4.4f, 5.2f, core, red);
   rim.Band(5.2f, 7.3f, red, halo);
   rim.Band(7.3f, 12, halo, Color.Transparent);
  }

  public void DrawHalo(float radius, float width, float spread, Color color, int intensity)
  {
   var hot = Color.FromArgb(222 + color.R / 8, 222 + color.G / 8, 222 + color.B / 8);
   var glow = Color.FromArgb(intensity, color);
   Band(radius - 1.7f * width, radius - width, color, hot);
   Band(radius - width, radius, hot, hot);
   Band(radius, radius + .75f * width, hot, color);
   Band(radius + .75f * width, radius + spread * .33f, color, glow);
   Band(radius + spread * .33f, radius + spread, glow, Color.Transparent);
  }
 }

 // Reusable live configuration chrome. Labels and values remain independent widgets.
 public sealed class LobbyConfigurationArtWidget : Widget
 {
  public string Kind = "panel";
  public Func<bool> Selected = () => false;
  public Func<bool> Disabled = () => false;

  public override void Draw()
  {
   var r = RenderBounds;
   if (Kind == "dice")
   {
    var size = Math.Max(1, Math.Min(r.Width, r.Height) - 6);
    var b = new Rectangle(r.X + (r.Width - size) / 2, r.Y + (r.Height - size) / 2, size, size);
    WidgetUtils.FillRectWithColor(b, Color.FromArgb(230, 231, 227));
    var dot = Math.Max(2, size / 7);
    foreach (var pt in new[] { new int2(1, 1), new int2(3, 1), new int2(2, 2), new int2(1, 3), new int2(3, 3) })
     WidgetUtils.FillRectWithColor(new Rectangle(b.X + pt.X * size / 4 - dot / 2,
      b.Y + pt.Y * size / 4 - dot / 2, dot, dot), Color.FromArgb(28, 28, 28));
    return;
   }

   var allied = Game.Settings.Game.MenuTheme == MenuThemeMode.TacticalRounded;
   if (Kind == "outer")
   {
    WidgetUtils.FillRectWithColor(r, Color.FromArgb(8, 12, 16));
    if (allied) WidgetUtils.DrawPanel("tactical-theme-cc-mp-surface", r);
    else LobbyPosterArt.DrawPanel("lobby-machined-outer-frame", r, 10);
    return;
   }

   if (!allied)
   {
    // Generated nine-slices include the convex corners, selection rim and bevel.
    // Do not clip them with a second rounded mask or draw a neon outline.
    var material = Kind switch
    {
     "panel" => "soviet-console-panel",
     "header" => "soviet-console-header",
     _ when Parent?.Id == "CONFIG_DONE" => "soviet-console-primary",
     _ when Selected() => "soviet-console-selected",
     _ when Parent is ButtonWidget button && button.Depressed => "soviet-console-card-pressed",
     _ when Disabled() => "soviet-console-card-disabled",
     _ => "soviet-console-card"
    };
    LobbyPosterArt.DrawPanel(material, r, Math.Clamp(r.Height / 6, 7, 14));
    return;
   }

   var collection = Kind == "panel" ? "tactical-theme-cc-mp-surface" :
    Disabled() ? "tactical-theme-cc-mp-control-disabled" :
    Selected() ? "tactical-theme-cc-mp-control-highlighted" : "tactical-theme-cc-mp-control";
   WidgetUtils.DrawPanel(collection, r);

   // Draw outside the chrome clip, but still inside the scroll viewport.
   if (Kind == "cell" && Parent?.Id?.StartsWith("CONFIG_FACTION_", StringComparison.Ordinal) == true && Selected())
    LobbySelectionLight.DrawFaction(r);
  }

  public override Widget Clone() => throw new NotSupportedException("Configuration artwork is constructed by LobbyLogic.");
 }

 public sealed class LobbyPosterButtonWidget : ButtonWidget
 {
  public bool StraightFrame;
  public int CornerRadius;
  public bool RestrainedChrome;
  public bool ConfigurationChrome;
  public Action DisabledClick=()=>{};
  static int traceCount;
  static readonly bool Trace=Environment.GetEnvironmentVariable("NH_LOBBY_INPUT_TRACE")=="1";
  [ObjectCreator.UseCtor]
  public LobbyPosterButtonWidget(ModData modData):base(modData) { }
  public override bool HandleMouseInput(MouseInput mi)
  {
   if(ConfigurationChrome && IsDisabled() && RenderBounds.Contains(mi.Location) && mi.Event==MouseInputEvent.Up && mi.Button==MouseButton.Left) { DisabledClick();return true; }
   if(Trace && mi.Event!=MouseInputEvent.Move && traceCount++<100)
    Log.Write("debug",$"LOBBY_INPUT {GetText()} {mi.Event} {mi.Location} bounds={RenderBounds} disabled={IsDisabled()} focus={HasMouseFocus} pressed={Depressed}");
   return base.HandleMouseInput(mi);
  }
  public override void Draw()
  {
   if(!LobbyPosterArt.IsMobileSoviet) { base.Draw();return; }
   // Restored narrow controls must also fit longer translated captions on tablets.
   var originalFont=Font;
   var text=GetText();
   var maximumHeight=Game.Renderer.Fonts[originalFont].Measure("M").Y;
   var width=Math.Max(1,UsableWidth-LeftMargin-RightMargin-24);
   try
   {
    foreach(var candidate in new[]{originalFont,"SettingsBold","Bold","TinyBold"})
    {
     var font=Game.Renderer.Fonts[candidate];
     if(font.Measure("M").Y>maximumHeight) continue;
     Font=candidate;
     if(font.Measure(text).X<=width) break;
    }
    base.Draw();
   }
   finally { Font=originalFont; }
  }
  public override void DrawBackground(Rectangle rect,bool disabled,bool pressed,bool hover,bool highlighted)
  {
   if(string.IsNullOrEmpty(Background)) return;
   if(ConfigurationChrome)
   {
    // Child artwork owns the straight-edged surface; ButtonWidget still owns hit testing.
    return;
   }
   var suffix=disabled?"-disabled":pressed?"-pressed":highlighted?"-highlighted":hover?"-hover":"";
   var collection=Background+suffix;
   if (SovietFrontEnd.Draw(collection, rect)) return;
   // Skins without dedicated states retain their normal artwork.
   if(ChromeProvider.TryGetPanelImages(collection)==null) collection=Background;
   RoundedWidgetClip.Draw(rect,CornerRadius,()=>LobbyPosterArt.DrawPanel(collection,rect,10));
  }
 }

 // A native, cached-chrome card. Only its presentation reads Session; all edits remain orders.
 public sealed class LobbyPosterWidget : Widget
 {
  public Func<OpenRA.Network.Session.Client> Client;
  public Func<string> Country;
  public Func<string> Side;
  public Func<string> PortraitKey;
  public Func<(string Collection,string Image)> Flag;
  public Func<string,string,Sprite> ResolveFlag=ChromeProvider.GetImage;
  public Func<bool> Current;
  public Func<bool> Closed;
  public Action Click = () => { };
  public int Seat;
  public bool CompactCard;
  public bool VerticalCard;
  public string Font = "Regular";
  readonly CachedTransform<string,Sprite> portrait = new(key => ChromeProvider.GetImage("lobby-poster-"+key,"portrait"));
  (string,string) flagKey;
  Sprite cachedFlag;
  public override Widget Clone() => throw new NotSupportedException("Session cards are constructed by LobbyLogic.");
  public override void Draw() => DrawCompactCard();
  void DrawCompactCard()
  {
   var r=RenderBounds;
   var console = LobbyPosterArt.SovietRooms;
   var frame = console ? Current() ? "soviet-console-selected" : "soviet-console-card"
    : Current() ? "lobby-metal-primary" : "lobby-metal-panel";
   LobbyPosterArt.DrawPanel(frame,r,10);
   var c=Client();
   var layout=new LobbyPlayerBadgeLayout(r.Width,r.Height,VerticalCard);
   if(c==null)
   {
    var emptyFont=Game.Renderer.Fonts[Font];
    var label=WidgetUtils.TruncateText(FluentProvider.GetMessage(Closed()?"lobby-poster-closed":"lobby-poster-empty"),Math.Max(1,r.Width-24),emptyFont);
    var labelHeight = Math.Min(28, r.Height / 2);
    var labelTop = console && Closed() ? (r.Height - labelHeight) / 2 : r.Height / 2;
    var labelArea=new WidgetBounds(r.X+8,r.Y+labelTop,r.Width-16,labelHeight);
    emptyFont.DrawText(label,LobbyPosterPolicy.BadgeTextOrigin(labelArea,emptyFont.MeasureGlyphBounds(label)),Color.Gray);
    if(!Closed())
    {
     var plusFont=Game.Renderer.Fonts[console && r.Height < 72 ? "SettingsBold" : "Title"];
     var plusHeight = console ? Math.Min(32, r.Height / 2) : 32;
     var plusArea=new WidgetBounds(r.X+8,r.Y+Math.Max(0,r.Height/2-plusHeight-4),r.Width-16,plusHeight);
     plusFont.DrawText("+",LobbyPosterPolicy.BadgeTextOrigin(plusArea,plusFont.MeasureGlyphBounds("+")),Color.Gray);
    }
   }
   else
   {
    var face=new Rectangle(r.X+layout.Portrait.X,r.Y+layout.Portrait.Y,layout.Portrait.Width,layout.Portrait.Height);
    var portraitSprite=portrait.Update(PortraitKey?.Invoke()??LobbyPosterPolicy.Portrait(Side()));
    var source=portraitSprite.Bounds;
    if (console)
    {
     // The portrait, particularly a player's face, must survive short and wide slots.
     var fit = LobbyPosterPolicy.Fit(source.Width, source.Height, new WidgetBounds(face.X, face.Y, face.Width, face.Height));
     WidgetUtils.DrawSprite(portraitSprite, new int2(fit.X, fit.Y), new int2(fit.Width, fit.Height));
    }
    else
    {
     var scale=Math.Max(face.Width/(double)source.Width,face.Height/(double)source.Height);
     var sw=Math.Clamp((int)Math.Round(face.Width/scale),1,source.Width);
     var sh=Math.Clamp((int)Math.Round(face.Height/scale),1,source.Height);
     var crop=new Rectangle(source.X+(source.Width-sw)/2,source.Y+(source.Height-sh)/12,sw,sh);
     var filled=new Sprite(portraitSprite.Sheet,crop,portraitSprite.ZRamp,portraitSprite.Offset,portraitSprite.Channel,portraitSprite.BlendMode,portraitSprite.Size.X/source.Width);
     WidgetUtils.DrawSprite(filled,new int2(face.X,face.Y),new int2(face.Width,face.Height));
    }
    var font=Game.Renderer.Fonts[Font];
    var name=c.IsBot?FluentProvider.GetMessage(c.Name):c.Name;
    foreach(var candidate in new[]{Font,"Regular","Small","TinyBold"})
    {
     font=Game.Renderer.Fonts[candidate];
     if(font.Measure(name).X<=layout.Identity.Width && font.MeasureGlyphBounds(name).Height<=layout.Identity.Height-4) break;
    }
    name=WidgetUtils.TruncateText(name,layout.Identity.Width,font);
    var nameArea=new WidgetBounds(r.X+layout.Identity.X,r.Y+layout.Identity.Y,layout.Identity.Width,layout.Identity.Height);
    font.DrawTextWithContrast(name,LobbyPosterPolicy.BadgeTextOrigin(nameArea,font.MeasureGlyphBounds(name)),Color.White,Color.Black,1);
    WidgetBounds Chip(WidgetBounds bounds)
    {
     var box=new Rectangle(r.X+bounds.X,r.Y+bounds.Y,bounds.Width,bounds.Height);
     // All four fields use the same chrome, dimensions and inner padding.
     LobbyPosterArt.DrawPanel(LobbyPosterArt.RoomControl,box,3);
     // Metadata is passive; the surrounding player card opens configuration.
     var size=Math.Max(1,Math.Min(30,Math.Min(box.Width-10,box.Height-10)));
     return new WidgetBounds(box.X+(box.Width-size)/2,box.Y+(box.Height-size)/2,size,size);
    }
    var factionArea=Chip(layout.Faction);
    var f=Flag();
    if(cachedFlag==null || flagKey!=f) { flagKey=f;cachedFlag=ResolveFlag(f.Collection,f.Image); }
    if(cachedFlag!=null)
    {
     var box=LobbyPosterPolicy.Fit(cachedFlag.Bounds.Width,cachedFlag.Bounds.Height,factionArea);
     WidgetUtils.DrawSprite(cachedFlag,new int2(box.X,box.Y),new int2(box.Width,box.Height));
    }
    void Badge(WidgetBounds bounds,string value)
    {
     var inkArea=Chip(bounds);
     var badgeFont=Game.Renderer.Fonts["TinyBold"];
     foreach(var candidate in new[]{"SettingsBold","Bold","Small","TinyBold"})
     {
      badgeFont=Game.Renderer.Fonts[candidate];
      var ink=badgeFont.MeasureGlyphBounds(value);
      if(ink.Width<=inkArea.Width && ink.Height<=inkArea.Height) break;
     }
     badgeFont.DrawTextWithContrast(value,LobbyPosterPolicy.BadgeTextOrigin(inkArea,badgeFont.MeasureGlyphBounds(value)),Color.White,Color.Black,1);
    }
    Badge(layout.Team,c.Team==0?"–":c.Team.ToString());
    Badge(layout.Spawn,c.SpawnPoint==0?"?":((char)('A'+c.SpawnPoint-1)).ToString());
    var colorArea=Chip(layout.Color);
    WidgetUtils.FillRectWithColor(colorArea.ToRectangle(),c.Color);

   }

  }
  public override bool HandleMouseInput(MouseInput mi)
  {
   var inside=RenderBounds.Contains(mi.Location);
   if(!inside && !HasMouseFocus) return false;
   if(mi.Button!=MouseButton.Left) return false;
   if(mi.Event==MouseInputEvent.Down) return TakeMouseFocus(mi);
   if(mi.Event==MouseInputEvent.Up && HasMouseFocus)
   {
    YieldMouseFocus(mi);
    if(inside) Click();
   }
   return true;
  }
 }

 public sealed class LobbyPosterFlagWidget : Widget
 {
  public Func<(string Collection,string Image)> Flag;
  public Func<string,string,Sprite> ResolveFlag=ChromeProvider.GetImage;
  (string,string) flagKey;
  Sprite cachedFlag;
  public override void Draw()
  {
   var f=Flag();
   if(cachedFlag==null || flagKey!=f) { flagKey=f;cachedFlag=ResolveFlag(f.Collection,f.Image); }
   var sprite=cachedFlag;
   var r=LobbyPosterPolicy.Fit(sprite.Bounds.Width,sprite.Bounds.Height,new WidgetBounds(RenderBounds.X,RenderBounds.Y,RenderBounds.Width,RenderBounds.Height));
   WidgetUtils.DrawSprite(sprite,new int2(r.X,r.Y),new int2(r.Width,r.Height));
  }
  public override Widget Clone()=>throw new NotSupportedException("Session flags are constructed by LobbyLogic.");
 }

 // A shared overlay keeps disabled choices visibly disabled, including child flags/swatches.
 public sealed class LobbyPosterChoiceOverlayWidget : Widget
 {
  public bool Selected;
  public Func<bool> Disabled;
  public override void Draw()
  {
   var r=RenderBounds;
   if(Disabled()) WidgetUtils.FillRectWithColor(r,Color.FromArgb(155,0,0,0));
   if(Selected) Game.Renderer.RgbaColorRenderer.DrawRect(new float3(r.X,r.Y,0),new float3(r.Right,r.Bottom,0),3,Color.Yellow);
  }
  public override Widget Clone()=>throw new NotSupportedException("Session choices are constructed by LobbyLogic.");
 }

 // Blocks underlying actions; dismissing the backdrop never submits a selection.
 public sealed class LobbyPosterModalWidget : ContainerWidget
 {
  public Action Close = () => { };
  public bool CloseOnClickOutside = true;
  public Action Refresh = () => { };
  public override void Tick() => Refresh();
  public override bool HandleMouseInputOuter(MouseInput mi) =>
   HasMouseFocus ? HandleMouseInput(mi) : base.HandleMouseInputOuter(mi);
  public override bool HandleMouseInput(MouseInput mi)
  {
   // A release can reach the new editor after the opening click. Dismiss only
   // on a complete backdrop click, never on an unpaired release or a panel gap.
   if (!CloseOnClickOutside || mi.Button != MouseButton.Left)
    return true;
   var outside = !Children.Any(child => child.IsVisible() && child.RenderBounds.Contains(mi.Location));
   if (mi.Event == MouseInputEvent.Down && outside)
    TakeMouseFocus(mi);
   else if (mi.Event == MouseInputEvent.Up && HasMouseFocus)
   {
    YieldMouseFocus(mi);
    if (outside)
     Close();
   }
   return true;
  }
  public override bool HandleKeyPress(KeyInput e)
  {
   if(e.Key==Keycode.ESCAPE) { Close(); return true; }
   return true;
  }
  public override void Draw() => WidgetUtils.FillRectWithColor(RenderBounds,Color.FromArgb(190,0,0,0));
 }
 // Full-page room map transfer presentation; transport remains owned by OrderManager.
 public sealed class RoomMapDownloadWidget : Widget
 {
  public Func<MapPreview> GetMap=()=>MapCache.UnknownMap;
  public Func<string> GetHost=()=>"";
  public Action CancelDownload=()=>{};
  public Action RetryDownload=()=>{};
  readonly LobbyPosterButtonWidget cancel,back;
  readonly ReplayMapTitleCatalog mapTitles;
  string dismissedUid;
  bool opened;
  MapStatus previousStatus;
  public RoomMapDownloadWidget(ModData modData)
  {
   mapTitles=modData.Manifest.Get<ReplayMapTitleCatalog>();
   cancel=new LobbyPosterButtonWidget(modData) { Background=LobbyPosterArt.RoomControl,Font="Bold",TextColor=Color.White,ConsumeDisabledInput=true };
   back=new LobbyPosterButtonWidget(modData) { Background=LobbyPosterArt.RoomPrimary,Font="Bold",TextColor=Color.White,ConsumeDisabledInput=true };
   cancel.GetText=()=>FluentProvider.GetMessage(GetMap().Status==MapStatus.DownloadError?"map-transfer-retry":"map-transfer-cancel");
   back.GetText=()=>FluentProvider.GetMessage("map-transfer-back");
   cancel.OnClick=()=> { if(GetMap().Status==MapStatus.DownloadError) RetryDownload();else { CancelDownload();Dismiss(); } };
   back.OnClick=Dismiss;
   AddChild(cancel);AddChild(back);
   IsVisible=()=>
   {
    var map=GetMap();
    if(map.Status==MapStatus.Downloading && previousStatus!=MapStatus.Downloading) dismissedUid=null;
    previousStatus=map.Status;
    if(map.Status==MapStatus.Downloading && map.Uid!=dismissedUid) opened=true;
    if(map.Status==MapStatus.Available || (map.Status!=MapStatus.Downloading && map.Status!=MapStatus.DownloadError)) opened=false;
    return opened;
   };
  }
  void Dismiss() { dismissedUid=GetMap().Uid;opened=false; }
  public override bool HandleMouseInput(MouseInput mi)=>true;
  public override void Tick()
  {
   var screen=SovietOnlineLayout.Screen(Game.Renderer.Resolution);
   var safe=screen.SafeBounds;
   var origin=Parent?.RenderOrigin??int2.Zero;
   Bounds=new WidgetBounds(safe.X-origin.X,safe.Y-origin.Y,safe.Width,safe.Height);
   var layout=new RoomMapDownloadLayout(safe.Width,safe.Height);
   cancel.Bounds=layout.Cancel;back.Bounds=layout.Back;
  }
  public override void Draw()
  {
   var map=GetMap();var r=RenderBounds;
   var layout=new RoomMapDownloadLayout(r.Width,r.Height);
   var allied=Game.Settings.Game.MenuTheme==MenuThemeMode.TacticalRounded;
   var accent=allied?Color.FromArgb(255,50,195,255):Color.FromArgb(255,230,60,35);
   if(allied) LobbyPosterArt.DrawPanel("cc-mp-lobby-background",r,0);
   else LobbyPosterArt.DrawSovietBackdrop(r);
   if(allied)
   {
    WidgetUtils.FillRectWithColor(r,Color.FromArgb(155,1,18,36));
    Game.Renderer.RgbaColorRenderer.DrawRect(new float3(r.X+1,r.Y+1,0),new float3(r.Right-1,r.Bottom-1,0),2,accent);
   }
   else LobbyPosterArt.DrawPanel(LobbyPosterArt.RoomPanel,r,12);
   Rectangle At(WidgetBounds b)=>new Rectangle(r.X+b.X,r.Y+b.Y,b.Width,b.Height);
   void Text(string value,WidgetBounds box,string preferred,Color color)
   {
    foreach(var name in new[]{preferred,"Bold","Regular","Tiny"})
    {
     var font=Game.Renderer.Fonts[name];
     var wrapped=WidgetUtils.WrapText(value??"",Math.Max(1,box.Width),font);
     var size=font.Measure(wrapped);
     if((size.X>box.Width || size.Y>box.Height) && name!="Tiny")continue;
     font.DrawText(wrapped,new int2(r.X+box.X,r.Y+box.Y+(box.Height-size.Y)/2),color);break;
    }
   }
   if (LobbyPosterArt.SovietRooms) LobbyPosterArt.DrawPanel(SovietOnlineLayout.Header,At(layout.Title));
   Text(FluentProvider.GetMessage("map-transfer-title"),layout.Title,"SettingsTitle",Color.White);
   LobbyPosterArt.DrawPanel(LobbyPosterArt.RoomControl,At(layout.Info),allied ? 3 : 10);
   var g=8;var imageWidth=Math.Min(layout.Info.Width/3,layout.Info.Height);
   var icon=map.GetMinimap()??ChromeProvider.GetImage("cc-connection-steps","step-0");
   if(icon!=null)
   {
    var fit=LobbyPosterPolicy.Fit(icon.Bounds.Width,icon.Bounds.Height,new WidgetBounds(layout.Info.X+g,layout.Info.Y+g,Math.Max(1,imageWidth-2*g),Math.Max(1,layout.Info.Height-2*g)));
    WidgetUtils.DrawSprite(icon,new int2(r.X+fit.X,r.Y+fit.Y),new int2(fit.Width,fit.Height));
   }
   var x=layout.Info.X+imageWidth+g;var w=layout.Info.Right-x-g;
   var h=Math.Min(layout.Info.Height/3,r.Height>=600?52:32);
   var textY=layout.Info.Y+(layout.Info.Height-3*h)/2;
   var mapTitle=mapTitles.DisplayTitle(map);
   Text(string.IsNullOrWhiteSpace(mapTitle)?FluentProvider.GetMessage("map-transfer-unknown"):mapTitle,new WidgetBounds(x,textY,w,h),r.Height>=600?"Title":"SettingsBold",Color.White);
   Text(FluentProvider.GetMessage("map-transfer-source","host",GetHost()),new WidgetBounds(x,textY+h,w,h),r.Height>=600?"SettingsBold":"Regular",accent);
   Text(FluentProvider.GetMessage(map.Status==MapStatus.DownloadError?"map-transfer-failed":"map-transfer-description"),new WidgetBounds(x,textY+2*h,w,h),r.Height>=600?"SettingsRegular":"Regular",Color.White);
   for(var i=0;i<3;i++)
   {
    var row=layout.Row(i);LobbyPosterArt.DrawPanel(LobbyPosterArt.RoomControl,At(row),allied ? 2 : 7);
    var labelWidth=row.Width*30/100;var statusWidth=row.Width*22/100;
    Text(FluentProvider.GetMessage("map-transfer-step-"+i),new WidgetBounds(row.X+g,row.Y,labelWidth-g,row.Height),r.Height>=600?"SettingsBold":"Bold",Color.White);
    var bar=new Rectangle(r.X+row.X+labelWidth,r.Y+row.Y+row.Height/2-4,Math.Max(1,row.Width-labelWidth-statusWidth-g),8);
    WidgetUtils.FillRectWithColor(bar,Color.FromArgb(255,30,46,60));
    if(i==0 && map.DownloadPercentage>0) WidgetUtils.FillRectWithColor(new Rectangle(bar.X,bar.Y,bar.Width*Math.Clamp(map.DownloadPercentage,0,100)/100,bar.Height),accent);
    var status=i==0?(map.Status==MapStatus.DownloadError?FluentProvider.GetMessage("map-transfer-error"):map.DownloadPercentage+"% · "+map.DownloadBytes/1024+" kB"):FluentProvider.GetMessage("map-transfer-waiting");
    Text(status,new WidgetBounds(row.Right-statusWidth,row.Y,statusWidth-g,row.Height),r.Height>=600?"SettingsRegular":"Regular",Color.White);
   }
   Text(FluentProvider.GetMessage("map-transfer-connected"),layout.Hint,"Regular",accent);
  }
 }
}
