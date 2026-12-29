using System;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
 public sealed class LobbyMapDeploymentLayout
 {
  public WidgetBounds Title { get; }
  public WidgetBounds Count { get; }
  public WidgetBounds Map { get; }
  public WidgetBounds Random { get; }
  public WidgetBounds Back { get; }

  // Console: keep the map unobstructed between the header and the shared
  // action row, with enough room for the notch and the home indicator.
  public LobbyMapDeploymentLayout(IosScreenSnapshot screen)
  {
   var safe = screen.SafeBounds;
   var compact = screen.IsCompactPhone;
   var side = screen.LogicalPoints(compact ? 12 : 16);
   var inset = screen.LogicalPoints(compact ? 10 : 14);
   var gap = screen.LogicalPoints(compact ? 8 : 12);
   var width = Math.Max(1, safe.Width - 2 * side);
   var actionWidth = Math.Min(width / 5, screen.LogicalPoints(200));
   var actionHeight = screen.LogicalPoints(compact ? 48 : 54);
   Title = new WidgetBounds(safe.Left + side, safe.Top + inset, width, screen.LogicalPoints(compact ? 40 : 50));
   Back = new WidgetBounds(Title.Right - actionWidth, safe.Bottom - inset - actionHeight, actionWidth, actionHeight);
   Random = new WidgetBounds(Back.X - gap - actionWidth, Back.Y, actionWidth, actionHeight);
   Count = new WidgetBounds(Title.X, Back.Y, Math.Max(1, Random.X - gap - Title.X), actionHeight);
   Map = new WidgetBounds(Title.X, Title.Bottom + gap, width, Math.Max(1, Back.Y - Title.Bottom - 2 * gap));
  }

  public LobbyMapDeploymentLayout(Rectangle safeBounds, int count, int titleWidth = 156, int countWidth = 108)
  {
   var left = safeBounds.Left + 12;
   var top = safeBounds.Top + 8;
   var width = Math.Max(1, safeBounds.Width - 24);
   var bottom = safeBounds.Bottom - 12;
   var headerHeight = safeBounds.Height < 480 ? 28 : 36;
   var headerWidth = Math.Min(width, titleWidth + countWidth + 12);
   var headerLeft = left + (width - headerWidth) / 2;
   Title = new WidgetBounds(headerLeft, top, titleWidth, headerHeight);
   Count = new WidgetBounds(Title.Right + 12, top, countWidth, headerHeight);
   var actionWidth = Math.Clamp(width / 7, 92, 144);
   var actionHeight = safeBounds.Height < 480 ? 36 : 44;
   Map = new WidgetBounds(left, top + headerHeight + 8, width, Math.Max(1, bottom - top - headerHeight - 8 - actionHeight - 16));
   Back = new WidgetBounds(Map.Right - actionWidth - 8, bottom - actionHeight, actionWidth, actionHeight);
   Random = new WidgetBounds(Back.X - actionWidth - 8, Back.Y, actionWidth, actionHeight);
  }

  // Center the editor independently of the tapped point. Both sections remain side by side.
  public static int PointMenuColumns(Rectangle safe, int count) => 2;

  public static WidgetBounds PointMenu(Rectangle safe, int2 anchor, int count)
  {
   var width = Math.Min(safe.Width - 16, 820);
   var height = Math.Min(safe.Height - 16, count > 4 ? 352 : 292);
   return new WidgetBounds(safe.X + (safe.Width - width) / 2, safe.Y + (safe.Height - height) / 2, width, height);
  }

  public static WidgetBounds MenuPlayers(WidgetBounds box) =>
   new WidgetBounds(16, 66, (box.Width - 48) * 3 / 5, box.Height - 124);

  public static WidgetBounds MenuTeams(WidgetBounds box)
  {
   var players = MenuPlayers(box);
   return new WidgetBounds(players.Right + 16, players.Y, box.Width - players.Right - 32, players.Height);
  }

  public static WidgetBounds MenuCell(WidgetBounds area, int index, int count, int columns = 2)
  {
   var rows = (count + columns - 1) / columns;
   var width = (area.Width - (columns - 1) * 8) / columns;
   var height = (area.Height - (rows - 1) * 6) / rows;
   return new WidgetBounds(area.X + index % columns * (width + 8), area.Y + index / columns * (height + 6), width, height);
  }
 }
}
