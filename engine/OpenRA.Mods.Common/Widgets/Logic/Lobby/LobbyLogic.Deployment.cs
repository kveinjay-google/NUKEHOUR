using System;
using System.Linq;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
 public partial class LobbyLogic
 {
  void OpenPosterMapPreview(MapPreviewWidget source, int? initialClientId = null)
  {
   ClosePosterChoice();
   var size = Game.Renderer.Resolution;
   var origin = posterRoot.RenderOrigin;
   posterModal = new LobbyPosterModalWidget
   {
    Bounds = new WidgetBounds(-origin.X, -origin.Y, size.Width, size.Height),
    Close = ClosePosterChoice,
    CloseOnClickOutside = false
   };
   posterRoot.AddChild(posterModal);

   // Opaque, independent deployment page. The room artwork never shows through.
   var surface = new ColorBlockWidget(modData)
   {
    Id = "EXPANDED_MAP_FRAME",
    Color = LobbyPosterArt.SovietConsole ? Color.FromArgb(255, 18, 18, 19) : Color.FromArgb(255, 5, 15, 22),
    Bounds = new WidgetBounds(0, 0, size.Width, size.Height)
   };
   posterModal.AddChild(surface);

   var console = LobbyPosterArt.SovietConsole;
   if (console) SovietOnlineLayout.Plate(surface, "CONSOLE_BASE", surface.Bounds, LobbyPosterArt.Chassis);
   var screen = SovietOnlineLayout.Screen(size);
   var safe = screen.SafeBounds;
   var selectedClientId = initialClientId ?? orderManager.LocalClient?.Index;
   var slotKeys = orderManager.LobbyInfo.Slots.Keys.ToArray();
   Session.Client PlayerAt(int index) => orderManager.LobbyInfo.ClientInSlot(slotKeys[index]);
   bool Occupied(int index) => PlayerAt(index) is Session.Client client && !client.IsObserver;
   int PlayerCount() => Enumerable.Range(0, slotKeys.Length).Count(Occupied);
   LobbyMapDeploymentLayout CreateLayout() => new LobbyMapDeploymentLayout(safe, PlayerCount(),
    Game.Renderer.Fonts["SettingsBold"].Measure(FluentProvider.GetMessage("map-deployment-title")).X,
    Game.Renderer.Fonts["Bold"].Measure(FluentProvider.GetMessage("lobby-poster-player-count", "count", PlayerCount())).X);
   var layout = console ? new LobbyMapDeploymentLayout(screen) : CreateLayout();
   LobbyDeploymentPopupWidget pointMenu = null;
   var flashSpawn = 0;
   long flashUntil = 0;
   void ClosePointMenu()
   {
    if (pointMenu == null) return;
    surface.RemoveChild(pointMenu);
    pointMenu = null;
   }
   int[] EditableClients() => slotKeys.Select(key => orderManager.LobbyInfo.ClientInSlot(key))
    .Where(client => client != null && CanEditPosterDeploymentClient(client.Index)).Select(client => client.Index).ToArray();
   void Assign(int? clientId, int spawn)
   {
    if (!CanAssignPosterDeploymentSpawn(clientId, spawn)) return;
    selectedClientId = clientId;
    orderManager.IssueOrder(Order.Command($"spawn {clientId.Value} {spawn}"));
    flashSpawn = spawn;
    flashUntil = Environment.TickCount64 + 550;
   }
   void OpenPointMenu(int spawn, int2 position)
   {
    ClosePointMenu();
    var editable = EditableClients();
    if (editable.Length == 0 || orderManager.LobbyInfo.DisabledSpawnPoints.Contains(spawn)) return;
    var occupant = orderManager.LobbyInfo.Clients.FirstOrDefault(client => spawn > 0 && client.SpawnPoint == spawn);
    var pendingId = occupant != null && editable.Contains(occupant.Index) ? occupant.Index
     : selectedClientId.HasValue && editable.Contains(selectedClientId.Value) ? selectedClientId.Value : editable[0];
    var pendingTeam = orderManager.LobbyInfo.ClientWithIndex(pendingId).Team;
    var teamCount = LobbyConfigurationLayout.TeamChoiceCount(PlayerCount(),
     orderManager.LobbyInfo.Clients.Select(client => client.Team).DefaultIfEmpty(0).Max());
    pointMenu = new LobbyDeploymentPopupWidget { Id = "MAP_DEPLOYMENT_POINT_MENU", Bounds = surface.Bounds, Close = ClosePointMenu };
    surface.AddChild(pointMenu);
    var box = LobbyMapDeploymentLayout.PointMenu(safe, position, editable.Length);
    var panel = new LobbyDeploymentPanelWidget { Id = "MAP_DEPLOYMENT_EDITOR", Bounds = box };
    if (LobbyPosterArt.SovietConsole) panel.Collection = LobbyPosterArt.RoomPanel;
    pointMenu.AddChild(panel);
    void Label(Widget parent, WidgetBounds bounds, Func<string> text, string font = "Bold")
    {
     parent.AddChild(new LabelWidget(modData) { Bounds = bounds, Font = font, Align = TextAlign.Center,
      TextColor = Color.White, GetText = text });
    }
    Label(panel, new WidgetBounds(12, 6, box.Width - 24, 30), () => spawn == 0
     ? FluentProvider.GetMessage("map-deployment-random")
     : FluentProvider.GetMessage("map-deployment-position", "position", ((char)('A' + spawn - 1)).ToString()));
    var playerArea = LobbyMapDeploymentLayout.MenuPlayers(box);
    var teamArea = LobbyMapDeploymentLayout.MenuTeams(box);
    Label(panel, new WidgetBounds(playerArea.X, 38, playerArea.Width, 24), () => FluentProvider.GetMessage("map-deployment-player"));
    Label(panel, new WidgetBounds(teamArea.X, 38, teamArea.Width, 24), () => PosterText("team"));
    for (var i = 0; i < editable.Length; i++)
    {
     var id = editable[i];
     var client = orderManager.LobbyInfo.ClientWithIndex(id);
     var row = new LobbyDeploymentTokenWidget
     {
      Id = "MAP_DEPLOYMENT_ASSIGN_" + id,
      Bounds = LobbyMapDeploymentLayout.MenuCell(playerArea, i, editable.Length),
      Client = () => orderManager.LobbyInfo.ClientWithIndex(id),
      Number = () => Array.FindIndex(slotKeys, key => key == client.Slot) + 1,
      IsHighlighted = () => pendingId == id,
      IsDisabled = () => !CanAssignPosterDeploymentSpawn(id, spawn),
      OnClick = () => { pendingId = id; pendingTeam = orderManager.LobbyInfo.ClientWithIndex(id).Team; }
     };
     panel.AddChild(row);
     var textLeft = LobbyDeploymentTokenWidget.IconSize(row.Bounds.Height) + 18;
     Label(row, new WidgetBounds(textLeft, 0, Math.Max(1, row.Bounds.Width - textLeft - 6), row.Bounds.Height),
      () => WidgetUtils.TruncateText(orderManager.LobbyInfo.ClientWithIndex(id) is Session.Client current ? new SpawnOccupant(current).PlayerName : string.Empty,
       Math.Max(1, row.Bounds.Width - textLeft - 6), Game.Renderer.Fonts["Small"]), "Small");
    }
    var teamColumns = teamCount > 4 ? 4 : 2;
    for (var i = 1; i <= teamCount; i++)
    {
     var team = i;
     var button = PosterButton(panel, () => team.ToString(), () => pendingTeam = team);
     button.Id = "MAP_DEPLOYMENT_TEAM_" + team;
     button.Bounds = LobbyMapDeploymentLayout.MenuCell(teamArea, i - 1, teamCount + teamColumns, teamColumns);
     button.IsHighlighted = () => pendingTeam == team;
     button.IsDisabled = () => !CanEditPoster(2, pendingId);
     button.CornerRadius = 8;
    }
    var noTeam = PosterButton(panel, () => PosterText("no-team"), () => pendingTeam = 0);
    noTeam.Id = "MAP_DEPLOYMENT_TEAM_0";
    var lastTeam = LobbyMapDeploymentLayout.MenuCell(teamArea, teamCount, teamCount + teamColumns, teamColumns);
    noTeam.Bounds = new WidgetBounds(teamArea.X, lastTeam.Y, teamArea.Width, lastTeam.Height);
    noTeam.IsHighlighted = () => pendingTeam == 0;
    noTeam.IsDisabled = () => !CanEditPoster(2, pendingId);
    noTeam.CornerRadius = 8;
    var cancel = PosterButton(panel, () => PosterText("cancel"), ClosePointMenu);
    cancel.Id = "MAP_DEPLOYMENT_CANCEL";
    cancel.Bounds = new WidgetBounds(box.Width / 2 - 166, box.Height - 48, 156, 36);
    cancel.CornerRadius = 8;
    var confirm = PosterButton(panel, () => FluentProvider.GetMessage("map-deployment-confirm"), () =>
    {
     if (!CanAssignPosterDeploymentSpawn(pendingId, spawn)) return;
     var client = orderManager.LobbyInfo.ClientWithIndex(pendingId);
     if (pendingTeam != client.Team)
     {
      if (!CanEditPoster(2, pendingId)) return;
      orderManager.IssueOrder(Order.Command($"team {pendingId} {pendingTeam}"));
     }
     Assign(pendingId, spawn);
     ClosePointMenu();
    });
    confirm.Id = "MAP_DEPLOYMENT_CONFIRM";
    confirm.Bounds = new WidgetBounds(box.Width / 2 + 10, box.Height - 48, 156, 36);
    confirm.CornerRadius = 8;
    if (LobbyPosterArt.SovietConsole) confirm.Background = LobbyPosterArt.RoomPrimary;
    confirm.IsDisabled = () => !CanAssignPosterDeploymentSpawn(pendingId, spawn) ||
     (pendingTeam != orderManager.LobbyInfo.ClientWithIndex(pendingId)?.Team && !CanEditPoster(2, pendingId));
    pointMenu.Refresh = () =>
    {
     if (!editable.SequenceEqual(EditableClients()) || teamCount != LobbyConfigurationLayout.TeamChoiceCount(PlayerCount(),
      orderManager.LobbyInfo.Clients.Select(client => client.Team).DefaultIfEmpty(0).Max())) ClosePointMenu();
    };
   }

   surface.AddChild(new LobbyDeploymentPanelWidget
   {
    Id = "MAP_DEPLOYMENT_HEADER", Collection = console ? LobbyPosterArt.SectionTitle : "lobby-deployment-header",
    Border = LobbyPosterArt.SovietConsole ? 10 : 0,
    Bounds = console ? layout.Title : new WidgetBounds(0, 0, size.Width, layout.Title.Bottom + 3)
   });
   var title = new LabelWidget(modData)
   {
    Id = "MAP_DEPLOYMENT_TITLE", Bounds = layout.Title,
    Font = console ? (layout.Title.Height < 46 ? "BigBold" : "MapBrowserTitle") : "SettingsBold",
    Align = console ? TextAlign.Center : TextAlign.Left, CenterVerticallyOnGlyphs = console, TextColor = Color.White,
    GetText = () => FluentProvider.GetMessage("map-deployment-title")
   };
   surface.AddChild(title);
   var count = new LabelWidget(modData)
   {
    Id = "MAP_DEPLOYMENT_PLAYER_COUNT", Bounds = layout.Count,
    Font = console ? "SettingsBold" : "Bold", Align = TextAlign.Left, CenterVerticallyOnGlyphs = console,
    TextColor = console ? Color.FromArgb(255, 255, 222, 158) : Color.White,
    GetText = () => FluentProvider.GetMessage("lobby-poster-player-count", "count", PlayerCount())
   };
   surface.AddChild(count);

   var image = new MapPreviewWidget
   {
    Id = "EXPANDED_MAP_PREVIEW", Bounds = layout.Map,
    Preview = () => map,
    SpawnOccupants = source.SpawnOccupants,
    DisabledSpawnPoints = source.DisabledSpawnPoints,
    ShowUnoccupiedSpawnpoints = source.ShowUnoccupiedSpawnpoints,
    ShowSpawnNames = true, ShowSpawnTeams = true, PulseUnoccupiedSpawns = true, ShowTerrain = true, CornerRadius = 14
   };
   image.HighlightedSpawn = () => Environment.TickCount64 < flashUntil ? flashSpawn : 0;
   image.HighlightColor = () => Color.FromArgb(255, 100, 220, 175);
   image.OnMouseDown = mi =>
   {
    if (mi.Button != MouseButton.Left) return;
    var spawn = image.SpawnAt(mi.Location);
    if (spawn > 0) OpenPointMenu(spawn, mi.Location);
   };
   surface.AddChild(image);

   var random = PosterButton(surface, () => FluentProvider.GetMessage("map-deployment-random"), () =>
   {
    ClosePointMenu();
    OpenPointMenu(0, int2.Zero);
   });
   random.Id = "MAP_DEPLOYMENT_RANDOM";
   random.Font = console ? "SettingsBold" : "Bold";
   random.CornerRadius = 0;
   if (Game.Settings.Game.MenuTheme == MenuThemeMode.TacticalRounded) random.Background = "lobby-deployment-action";
   random.IsDisabled = () => EditableClients().Length == 0;
   var close = PosterButton(surface, () => PosterText("back"), ClosePosterChoice);
   close.Id = "CLOSE_EXPANDED_MAP";
   close.Font = random.Font;
   close.CornerRadius = 0;
   if (Game.Settings.Game.MenuTheme == MenuThemeMode.TacticalRounded) close.Background = "lobby-deployment-action";
   else close.Background = LobbyPosterArt.RoomPrimary;
   posterModal.Refresh = () =>
   {
    if (!console) layout = CreateLayout();
    title.Bounds = layout.Title;
    count.Bounds = layout.Count;
    image.Bounds = layout.Map;
    random.Bounds = layout.Random;
    close.Bounds = layout.Back;
   };
   posterModal.Refresh();
   var uid = map.Uid;
   posterChoiceValid = () => map.Uid == uid && Game.Renderer.Resolution == size && slotKeys.SequenceEqual(orderManager.LobbyInfo.Slots.Keys);
  }

  bool CanEditPosterDeploymentClient(int? clientId)
  {
   if (!clientId.HasValue || !CanEditPoster(3, clientId)) return false;
   var client = orderManager.LobbyInfo.ClientWithIndex(clientId.Value);
   return client != null && (client.Index == orderManager.LocalClient?.Index || (Game.IsHost && client.IsBot));
  }

  bool CanAssignPosterDeploymentSpawn(int? clientId, int spawn)
  {
   if (!CanEditPosterDeploymentClient(clientId) || spawn < 0 || spawn > map.SpawnPoints.Length) return false;
   return spawn == 0 || (!orderManager.LobbyInfo.DisabledSpawnPoints.Contains(spawn) &&
    !orderManager.LobbyInfo.Clients.Any(client => client.Index != clientId.Value && client.SpawnPoint == spawn));
  }
 }
}
