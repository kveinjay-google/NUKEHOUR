using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
 // Shared presentation geometry; no lobby orders or simulation state are changed.
 public sealed class LobbyPlayerBadgeLayout
 {
  public WidgetBounds Portrait { get; }
  public WidgetBounds Identity { get; }
  public WidgetBounds Faction { get; }
  public WidgetBounds Team { get; }
  public WidgetBounds Spawn { get; }
  public WidgetBounds Color { get; }
  public LobbyPlayerBadgeLayout(int width,int height,bool vertical=false)
  {
   if(vertical)
   {
    var inset=6;
    var photoWidth=Math.Max(1,width-2*inset);
    var photoHeight=Math.Max(1,height-2*inset);
    Portrait=new WidgetBounds(inset,inset,photoWidth,photoHeight);
    var spacing=4;
    // Metadata is passive, not a row of configuration buttons.
    var icon=Math.Max(12,Math.Min(26,(photoWidth-12-3*spacing)/4));
    var rowWidth=4*icon+3*spacing;
    var x=(width-rowWidth)/2;
    var y=Portrait.Bottom-6-icon;
    var nameHeight=24;
    Identity=new WidgetBounds(Portrait.X+4,y-spacing-nameHeight,Math.Max(1,photoWidth-8),nameHeight);
    Faction=new WidgetBounds(x,y,icon,icon);
    Team=new WidgetBounds(x+icon+spacing,y,icon,icon);
    Spawn=new WidgetBounds(x+2*(icon+spacing),y,icon,icon);
    Color=new WidgetBounds(x+3*(icon+spacing),y,icon,icon);
    return;
   }
   var pad=Math.Max(6,width/20);
   var gap=Math.Max(3,Math.Min(10,width/65));
   var size=Math.Max(12,Math.Min(30,Math.Min(height*3/5,width/11)));
   var face=Math.Max(12,Math.Min(64,Math.Min(height*2/3,width/7)));
   var name=Math.Max(1,width-2*pad-face-4*size-5*gap);
   WidgetBounds Box(int x,int w,int h)=>new WidgetBounds(x,(height-h)/2,w,h);
   Portrait=Box(pad,face,face);
   Identity=Box(Portrait.Right+gap,name,Math.Min(30,height-12));
   Faction=Box(Identity.Right+gap,size,size);
   Team=Box(Faction.Right+gap,size,size);
   Spawn=Box(Team.Right+gap,size,size);
   Color=Box(Spawn.Right+gap,size,size);
  }
 }
 // All coordinates are relative to the existing safe-area content surface.
 public sealed class LobbyPosterLayout
 {
  public int Gap { get; }
  public int OuterInset { get; }
  public WidgetBounds Header { get; }
  public WidgetBounds Map { get; }
  public WidgetBounds Footer { get; }
  public WidgetBounds Modal { get; }
  public int ChoiceHeight { get; }
  public int VisibleCapacity { get; }
  readonly int leftWidth, cardHeight, cardWidth, columns, cardY, roomActionWidth;
  public LobbyPosterLayout(int width, int height, float scale, bool compactCards = true, int playerCount = 8, int legalCapacity = 8, bool sovietConsole = false)
  {
   width=Math.Max(1,width); height=Math.Max(1,height);
   Gap=Math.Max(8,(int)(10*scale));
   // Reserve the outer frame plus an independent dark gutter on every side.
   OuterInset=Math.Max(24,(int)(28*scale));
   var header=Math.Max(44,(int)(44*scale));
   var footer=Math.Max(52,(int)(52*scale));
   Header=new WidgetBounds(OuterInset,OuterInset,Math.Max(1,width-2*OuterInset),header);
   Footer=new WidgetBounds(OuterInset,height-footer-OuterInset,Math.Max(1,width-2*OuterInset),footer);
   // A taller viewport can show more of the map next to the same four portraits.
   var rosterPercent = sovietConsole ? (width * 10 < height * 18 ? 67 : 72) : 75;
   leftWidth=(width-2*OuterInset-Gap)*rosterPercent/100;
   roomActionWidth=sovietConsole ? Math.Clamp((leftWidth-3*Gap)/5,44,152) : Math.Min(96,Math.Max(44,leftWidth/7));
   VisibleCapacity=Math.Min(Math.Clamp(legalCapacity,1,8),LobbyPosterPolicy.PlayerCapacity(playerCount));
   columns=VisibleCapacity<=4?VisibleCapacity:2;
   var rows=(VisibleCapacity+columns-1)/columns;
   cardWidth=Math.Max(1,(leftWidth-(columns-1)*Gap)/columns);
   leftWidth=cardWidth*columns+(columns-1)*Gap;
   cardHeight=Math.Max(1,(Footer.Y-Header.Bottom-(rows+1)*Gap)/rows);
   cardY=Header.Bottom+Gap;
   Map=new WidgetBounds(OuterInset+leftWidth+Gap,cardY,Math.Max(1,width-2*OuterInset-leftWidth-Gap),Math.Max(1,Footer.Y-Header.Bottom-2*Gap));
   var mw=Math.Min(width-4*Gap,Math.Max(300,(int)(570*scale)));
   var mh=Math.Min(height-4*Gap,Math.Max(220,(int)(570*scale)));
   Modal=new WidgetBounds((width-mw)/2,(height-mh)/2,mw,mh);
   ChoiceHeight=Math.Max(48,Math.Min((int)(100*scale),(mh-90)/3));
  }
  public WidgetBounds ModLibrary(int count)
  {
   var row=Math.Max(44,Header.Height);
   var columns=Modal.Width>=540?2:1;
   var rows=((long)Math.Max(0,count)+columns-1)/columns;
   var height=(int)Math.Min(Modal.Height,rows*(Math.Max(90,row*2)+Gap)+2*row+5*Gap);
   return new WidgetBounds(Modal.X,Modal.Y+(Modal.Height-height)/2,Modal.Width,height);
  }
  public WidgetBounds Card(int index) => new WidgetBounds(OuterInset+(index%columns)*(cardWidth+Gap),cardY+(index/columns)*(cardHeight+Gap),cardWidth,cardHeight);
  public WidgetBounds Setting(int index,int count=4)
  {
   var x=OuterInset+index*(leftWidth+Gap)/count;
   var right=OuterInset+(index+1)*(leftWidth+Gap)/count-Gap;
   return new WidgetBounds(x,Footer.Y,right-x,Footer.Height);
  }
  public WidgetBounds RoomAction(int index)
  {
   var w=roomActionWidth;
   return new WidgetBounds(OuterInset+index*(w+Gap),Footer.Y,w,Footer.Height);
  }
  public WidgetBounds RoomInformation => new WidgetBounds(RoomAction(2).Right+Gap,Footer.Y,
   Math.Max(1,Map.X-Gap-RoomAction(2).Right-Gap),Footer.Height);
  public WidgetBounds AiCountControl
  {
   get { var first=Setting(0);return new WidgetBounds(first.X,first.Y,Setting(2).Right-first.X,first.Height); }
  }
  // The metal rim is continuous. Only the button faces are inset, preserving
  // a full-height hit area at each end and a separate center for the caption.
  public static (WidgetBounds Face, WidgetBounds Hit) ConsoleStepper(int width, int height, bool increment, int textWidth)
  {
   var desired = Math.Clamp(width / 4, height, 2 * height);
   var side = Math.Max(1, Math.Min(width / 3, Math.Min(desired, Math.Max(height, (width - textWidth - 24) / 2))));
   var inset = Math.Min(Math.Max(6, height / 9), Math.Min(side, height) / 3);
   var hit = new WidgetBounds(increment ? width - side : 0, 0, side, height);
   var face = new WidgetBounds(hit.X + inset, inset, side - 2 * inset, height - 2 * inset);
   return (face, hit);
  }
  public static WidgetBounds StepperHitArea(int width,int height,bool increment,int textWidth=0)
  {
   var side=Math.Min(width/3,Math.Max(56,height));
   var middle=Math.Min(width-2*side,textWidth>0?textWidth+24:Math.Max(120,height*2));
   var left=(width-middle-2*side)/2;
   return new WidgetBounds(increment?left+side+middle:left,0,side,height);
  }
  public WidgetBounds Start => new WidgetBounds(Map.X,Footer.Y,Map.Width,Footer.Height);
  // Choice coordinates are local to the scroll body; last row never stretches.
  public WidgetBounds Choice(int index) => new WidgetBounds(Gap+(index%3)*(Modal.Width-3*Gap)/3,Gap+(index/3)*(ChoiceHeight+Gap),Math.Max(1,(Modal.Width-6*Gap)/3),ChoiceHeight);
 }
 public sealed class LobbyConfigurationLayout
 {
  public WidgetBounds Box { get; }
  public int Gap { get; }
  public int OuterInset { get; }
  public int TitleHeight { get; }
  public int FooterHeight { get; }
  public int ContentTop { get; }
  public int ContentHeight => FooterTop - Gap - ContentTop;
  public int FooterTop => Box.Height - FooterHeight - OuterInset;
  public bool ExpandedPhone { get; }
  public bool SovietConsole { get; }
  readonly int minimumCell;
  public int CountryColumns => 4;
  public int CountryColumnsFor(string[] regular, bool customMod) =>
   customMod ? Math.Clamp(regular.Length, 1, CountryColumns) : CountryColumns;

  readonly WidgetBounds[] panels;

  // An unfolded phone has a tablet-like aspect ratio but less than a tablet's
  // usable width. Use native points so changing the render scale can't switch layouts.
  public static bool IsExpandedPhone(IosScreenSnapshot screen, bool mobile) =>
   mobile && !screen.IsCompactPhone && screen.NativePointSize.Width < 1024 &&
   screen.NativePointSize.Width >= screen.NativePointSize.Height;

  // A one-sided camera inset leaves the opposite top corner exposed to the
  // display curve. Move the headers inside the curve without narrowing the grid.
  public static int HeaderClearance(IosScreenSnapshot screen, bool touch)
  {
   var insets = screen.SafeAreaInsets;
   if (!touch || !screen.IsCompactPhone || (insets.Left > 0) == (insets.Right > 0))
    return 0;

   return screen.LogicalPoints(Math.Min(32, insets.Bottom));
  }

  public LobbyConfigurationLayout(int width, int height, bool fullScreen = false, bool expandedPhone = false,
   int headerClearance = 0, bool sovietConsole = false, bool manageSlot = false, int touchTarget = 44)
  {
   SovietConsole = sovietConsole;
   minimumCell = sovietConsole ? Math.Clamp(touchTarget, 44, 176) : 44;
   ExpandedPhone = expandedPhone;
   fullScreen |= expandedPhone;
   var w = fullScreen ? width : Math.Min(width, height * 5 / 2);
   var h = height;
   Box = new WidgetBounds((width - w) / 2, 0, w, h);
   Gap = Math.Clamp(h / 82, 5, 14);
   OuterInset = 2 * Gap + 2;
   ContentTop = Math.Max(OuterInset, Math.Min(headerClearance, h / 12));
   TitleHeight = Math.Clamp(h / 16, 28, 64);
   FooterHeight = Math.Clamp(h * 105 / 1000, 44, 106);

   if (sovietConsole)
   {
    // Only the bot editor needs actions below the country grid. For a player
    // the random choices occupy that space, opposite the Done button.
    FooterHeight = Math.Clamp(h * 12 / 100, 44, 100);
    var heightLeft = manageSlot ? ContentHeight : h - OuterInset - ContentTop;
    var span = w - 2 * OuterInset;
    // Four team choices, three column gaps and both edge insets.
    var teamWidth = 4 * minimumCell + 5 * Gap;
    if (expandedPhone || (!fullScreen && w * 10 < h * 18))
    {
     // Foldable and taller tablet/desktop viewports: map over two controls.
     var flagsWidth = Math.Min((span - Gap) * 54 / 100,
      Math.Max((span - Gap) / 2, span - 2 * Gap - 2 * teamWidth));
     var mapLeft = OuterInset + flagsWidth + Gap;
     var mapWidth = span - flagsWidth - Gap;
     var colorWidth = (mapWidth - Gap) / 2;
     var controlHeight = (ContentHeight - Gap) * 42 / 100;
     var controlTop = FooterTop - Gap - controlHeight;
     panels = new[]
     {
      new WidgetBounds(OuterInset, ContentTop, flagsWidth, heightLeft),
      new WidgetBounds(mapLeft, controlTop, colorWidth, controlHeight),
      new WidgetBounds(mapLeft + colorWidth + Gap, controlTop, mapWidth - colorWidth - Gap, controlHeight),
      new WidgetBounds(mapLeft, ContentTop, mapWidth, controlTop - Gap - ContentTop)
     };
    }
    else
    {
     // Landscape phone: keep all nine swatches and both team rows in the middle.
     var flagsWidth = (span - 2 * Gap) * 41 / 100;
     var controlWidth = Math.Clamp(teamWidth, (span - 2 * Gap) * 21 / 100, (span - 2 * Gap) * 29 / 100);
     var controlLeft = OuterInset + flagsWidth + Gap;
     var colorHeight = (heightLeft - Gap) * 56 / 100;
     var mapLeft = controlLeft + controlWidth + Gap;
     panels = new[]
     {
      new WidgetBounds(OuterInset, ContentTop, flagsWidth, heightLeft),
      new WidgetBounds(controlLeft, ContentTop, controlWidth, colorHeight),
      new WidgetBounds(controlLeft, ContentTop + colorHeight + Gap, controlWidth, heightLeft - colorHeight - Gap),
      new WidgetBounds(mapLeft, ContentTop, w - OuterInset - mapLeft, ContentHeight)
     };
    }

    return;
   }

   // Preserve a full-height flag grid and spawn preview. The middle column
   // shares one axis for swatches and teams, including on an unfolded phone.
   var inner = w - 2 * OuterInset - 2 * Gap;
   var narrow = w < 17 * h / 10;
   var country = inner * (narrow ? 430 : 405) / 1000;
   var middle = inner * (narrow ? 220 : 205) / 1000;
   var x = OuterInset + country + Gap;
   var upper = (ContentHeight - Gap) * 59 / 100;
   panels = new[]
   {
    new WidgetBounds(OuterInset, ContentTop, country, ContentHeight),
    new WidgetBounds(x, ContentTop, middle, upper),
    new WidgetBounds(x, ContentTop + upper + Gap, middle, ContentHeight - Gap - upper),
    new WidgetBounds(x + middle + Gap, ContentTop, inner - country - middle, ContentHeight)
   };
  }

  // Ordinary factions use four columns. Reserve a separate shallower row for
  // the three random emblems and scroll only when the roster cannot fit.
  public int RandomRowHeight => SovietConsole ? Math.Clamp(Body(0).Height * 14 / 100, minimumCell, Math.Max(96, minimumCell))
   : Math.Clamp(Body(0).Height * 11 / 100, 32, 84);
  public int CountryGridHeight(int rows, bool hasRandom) =>
   rows == 0 ? 0 : Math.Max(rows * minimumCell + (rows - 1) * Gap,
    Body(0).Height - (hasRandom ? RandomRowHeight + Gap : 0));

  public WidgetBounds CountryCell(int index, int columns, int rows, int randomIndex, int randomCount)
  {
   var random = randomIndex >= 0;
   var grid = CountryGridHeight(rows, randomCount > 0);
   var width = Body(0).Width + Gap;
   var count = random ? randomCount : columns;
   var col = random ? randomIndex : index % columns;
   var row = random ? rows : index / columns;
   var left = col * width / count;
   var right = (col + 1) * width / count - Gap;
   var y = random ? (rows == 0 ? 0 : grid + Gap) : row * (grid + Gap) / rows;
   var bottom = random ? y + RandomRowHeight : (row + 1) * (grid + Gap) / rows - Gap;
   return new WidgetBounds(left, y, right - left, bottom - y);
  }

  public WidgetBounds Panel(int index) => panels[index];
  public WidgetBounds Body(int index) => new WidgetBounds(Gap, TitleHeight + Gap,
   panels[index].Width - 2 * Gap, panels[index].Height - TitleHeight - 2 * Gap);

  // Split the complete interior, including integer remainders, into equal cells.
  public WidgetBounds Cell(int panel, int index, int columns, int rows)
  {
   var body = Body(panel);
   var width = body.Width;
   var height = body.Height;
   var column = index % columns;
   var row = index / columns;
   var x = Gap + column * (width + Gap) / columns;
   var y = TitleHeight + Gap + row * (height + Gap) / rows;
   var right = Gap + (column + 1) * (width + Gap) / columns - Gap;
   var bottom = TitleHeight + Gap + (row + 1) * (height + Gap) / rows - Gap;
   return new WidgetBounds(x, y, right - x, bottom - y);
  }

  public WidgetBounds TeamCell(int index, int count) => Cell(2, index % count, count / 2, 2);

  public WidgetBounds FooterAction(int index)
  {
   var space = Box.Width - 2 * OuterInset;
   var done = SovietConsole ? Panel(3).Width : space * 35 / 100;
   var first = (space - done - 2 * Gap) / 2;
   var right = Box.Width - OuterInset;
   return index switch
   {
    0 => new WidgetBounds(OuterInset, FooterTop, first, FooterHeight),
    1 => new WidgetBounds(OuterInset + first + Gap, FooterTop, space - first - done - 2 * Gap, FooterHeight),
    _ => new WidgetBounds(right - done, FooterTop, done, FooterHeight)
   };
  }

  // A roster may shrink after assigning team 5–8. Keep those teams visible until
  // players explicitly change them, without changing any synchronized settings.
  public static int TeamChoiceCount(int occupiedPlayers, int highestAssignedTeam) =>
   occupiedPlayers > 4 || highestAssignedTeam > 4 ? 8 : 4;

  public static int ToggleTeam(int current, int selected) => current == selected ? 0 : selected;
 }
 // Transfer states reserve separate image, message, progress and action bands.
 public sealed class LobbyMapTransferLayout
 {
  public WidgetBounds Image { get; }
  public WidgetBounds Status { get; }
  public WidgetBounds Progress { get; }
  public WidgetBounds Action { get; }
  public LobbyMapTransferLayout(int width,int height,int gap)
  {
   width=Math.Max(1,width);height=Math.Max(1,height);gap=Math.Max(2,gap);
   var pad=Math.Min(gap,Math.Max(0,(width-1)/2));
   var inner=Math.Max(1,width-2*pad);
   // Change-map is outside this preview root; transfers need no empty action row.
   var actionHeight=0;
   Action=new WidgetBounds(pad,Math.Max(0,height-actionHeight),inner,actionHeight);
   var progressHeight=Math.Min(14,Math.Max(1,Action.Y-gap));
   Progress=new WidgetBounds(pad,Math.Max(0,Action.Y-gap-progressHeight),inner,progressHeight);
   var statusHeight=Math.Min(32,Math.Max(1,height/4));
   Status=new WidgetBounds(pad,Math.Max(0,Progress.Y-gap-statusHeight),inner,statusHeight);
   Image=new WidgetBounds(pad,pad,inner,Math.Max(1,Status.Y-2*pad));
  }
 }
 public sealed class RoomMapDownloadLayout
 {
  public WidgetBounds Title {get;}
  public WidgetBounds Info {get;}
  public WidgetBounds Hint {get;}
  public WidgetBounds Cancel {get;}
  public WidgetBounds Back {get;}
  readonly int gap,rowHeight,rowsY,width,pad;
  public RoomMapDownloadLayout(int width,int height)
  {
   this.width=Math.Max(1,width);height=Math.Max(1,height);
   pad=width<1000?10:20;gap=width<1000?6:10;
   var header=height<500?38:56;
   var footer=height<500?44:60;
   var hint=height<500?20:30;
   Title=new WidgetBounds(pad,pad,this.width-2*pad,header);
   Cancel=new WidgetBounds(pad,height-pad-footer,(this.width-3*pad)/2,footer);
   Back=new WidgetBounds(Cancel.Right+pad,Cancel.Y,this.width-pad-Cancel.Right-pad,footer);
   Hint=new WidgetBounds(pad,Cancel.Y-gap-hint,this.width-2*pad,hint);
   var available=Hint.Y-Title.Bottom-5*gap;
   rowHeight=Math.Max(26,Math.Min(height<500?36:76,available/5));
   Info=new WidgetBounds(pad,Title.Bottom+gap,this.width-2*pad,Math.Max(1,available-3*rowHeight));
   rowsY=Info.Bottom+gap;
  }
  public WidgetBounds Row(int index)=>new WidgetBounds(pad,rowsY+index*(rowHeight+gap),width-2*pad,rowHeight);
 }
 public static class LobbyPosterPolicy
 {
  // Keep the value legible on compact cards; the adjacent icon supplies the field identity.
  public static string CardMetadata(string label,string value,int available,Func<string,int> measure)
  {
   var full=label+" "+value;
   return measure(full)<=available?full:value;
  }
  public static string Portrait(string side) => side=="Soviets" ? "soviet" : side=="Yuri" ? "yuri" : "allies";
  public static string Portrait(string faction,string side,string mode,string icon)
  {
   var country=LobbyFactionCatalog.FlagImage(faction,mode,icon);
   return country switch
   {
    "america" or "england" or "france" or "germany" or "korea" or "russia" or "cuba" or "libya" or "iraq" or "china" => "country-"+country,
    _ when (country == "japan" || EastAsiaChrome.IsFrontier(country)) &&
     EastAsiaChrome.Has("lobby-poster-country-" + country, "portrait") => "country-" + country,
    "yuri" => "yuri",
    _ => Portrait(side)
   };
  }
  public static (string Collection,string Image) Flag(string faction,string mode,string icon)
  {
   var image=LobbyFactionCatalog.FlagImage(faction,mode,icon);
   return LobbyFactionCatalog.ResolveFlag(faction,mode,image is "Random" or "random-allies" or "random-soviets",icon);
  }
  // Glyph bearings differ from logical font line height (notably digits and dashes).
  public static int CountryColumns(int availableHeight) => availableHeight<220?7:5;
  public static (string Collection,string Image) SelectionFlag(string faction,string mode,string icon) => Flag(faction,mode,icon);
  public static string[] SelectionCountries(IEnumerable<string> available,bool customMod)
  {
   var ids = available.ToArray();
   var first = Countries(ids, customMod);
   var rest = ids.Except(first);
   if (!customMod)
    rest = rest.Where(id => !EastAsiaChrome.IsFrontier(id)).Concat(EastAsiaChrome.Frontiers.Intersect(ids));

   return first.Concat(rest)
    .OrderBy(id => id == "random-allies" ? 1 : id == "random-soviets" ? 2 : id == "Random" ? 3 : 0).ToArray();
  }
  public static string[] FooterActions(bool skirmish) => skirmish?new[]{"ai-count","back"}:new[]{"back","chat","mods"};
  public static int PlayerCapacity(int playerCount) => playerCount<=4?4:8;
  public static int[] VisibleSeats(bool[] occupied,bool[] closed)
  {
   var count=Math.Min(8,Math.Min(occupied.Length,closed.Length));
   var capacity=PlayerCapacity(occupied.Take(count).Count(x=>x));
   return Enumerable.Range(0,count).OrderBy(i=>occupied[i]?0:closed[i]?2:1).ThenBy(i=>i).Take(capacity).ToArray();
  }
  public static WidgetBounds TeamNumberArea(WidgetBounds box) =>
   new WidgetBounds(box.X+box.Width/4,box.Y+box.Height/8,box.Width/2,box.Height*3/4);
  public static int2 BadgeTextOrigin(WidgetBounds area,OpenRA.Primitives.Rectangle glyphs) =>
   new int2(area.X+(area.Width-glyphs.Width)/2-glyphs.X,area.Y+(area.Height-glyphs.Height)/2-glyphs.Y);
  public static WidgetBounds Fit(int sourceWidth,int sourceHeight,WidgetBounds box)
  {
   var scale=Math.Min((double)box.Width/Math.Max(1,sourceWidth),(double)box.Height/Math.Max(1,sourceHeight));
   var width=Math.Max(1,(int)(sourceWidth*scale));var height=Math.Max(1,(int)(sourceHeight*scale));
   return new WidgetBounds(box.X+(box.Width-width)/2,box.Y+(box.Height-height)/2,width,height);
  }
  static readonly string[] Original={"america","korea","france","germany","england","russia","cuba","libya","iraq","yuri"};
  public static string[] Countries(IEnumerable<string> available,bool customMod)
  {
   var set=new HashSet<string>(available,StringComparer.Ordinal);
   return customMod ? available.ToArray() : Original.Where(set.Contains).ToArray();
  }
 }
}
