using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Network;
using OpenRA.Primitives;
using OpenRA.Traits;
using OpenRA.Widgets;

namespace OpenRA.Mods.Common.Widgets.Logic
{
 public partial class LobbyLogic
 {
  Func<bool> posterConfigurationDisabled = () => true;
  int posterPendingBotCount = -1;
  long posterPendingBotUntil;
  int PosterBotCount => orderManager.LobbyInfo.Slots.Count(s => orderManager.LobbyInfo.ClientInSlot(s.Key)?.Bot != null);

  string PosterBotCommand(bool add)
  {
   if (!skirmishMode || posterConfigurationDisabled() || posterPendingBotCount >= 0) return null;
   if (!add)
   {
    var bots = orderManager.LobbyInfo.Slots.Where(s => orderManager.LobbyInfo.ClientInSlot(s.Key)?.Bot != null).ToArray();
    return bots.Length == 0 ? null : "slot_open " + bots[bots.Length - 1].Value.PlayerReference;
   }
   var controller = orderManager.LobbyInfo.Clients.FirstOrDefault(c => c.IsAdmin);
   if (controller == null) return null;
   var types = map.PlayerActorInfo.TraitInfos<IBotInfo>().Select(t => t.Type);
   foreach (var slot in orderManager.LobbyInfo.Slots.OrderBy(s => s.Value.Closed))
    if (slot.Value.AllowBots && orderManager.LobbyInfo.ClientInSlot(slot.Key) == null)
     return LobbyUtils.DefaultBotCommand(slot.Key, controller.Index, types);
   return null;
  }

  void ChangePosterBotCount(bool add)
  {
   var command = PosterBotCommand(add);
   if (command == null) return;
   posterPendingBotCount = PosterBotCount;
   posterPendingBotUntil = Game.RunTime + 3000;
   orderManager.IssueOrder(Order.Command(command));
  }

  ContainerWidget posterRoot;
  LobbyPosterBackdropWidget posterBackdrop;
  LobbyPosterPanelWidget posterMapPanel,posterAiControl;
  LobbyPosterButtonWidget posterAiMinus,posterAiPlus;
  LabelWidget posterAiCount;
  LobbyCountryFlags posterCountryFlags;
  LobbyModPreviews posterModPreviews;
  LobbyPosterLayout posterLayout;
  readonly List<LobbyPosterWidget> posterCards=new();
  readonly List<ButtonWidget> posterSettings=new();
  ButtonWidget posterRoomInformation;
  ButtonWidget posterBack,posterOptions,posterManage,posterChat,posterStart,posterMusic;
  LobbyPosterFlagWidget posterSelectedFlag;
  LobbyPosterSwatchWidget posterSelectedColor;
  LabelWidget posterNotice,posterMapSize;
  string posterNoticeText="";
  long posterNoticeUntil;
  LabelWidget posterTitle,posterSubtitle,posterCount,posterPing;
  ImageWidget posterBrand,posterMark;
  LobbyPosterModalWidget posterModal;
  readonly Dictionary<Widget,Func<bool>> posterVisibility=new();
  bool posterLegacy;
  int2 posterSize;
  bool posterLayoutWasScene;
  int posterVisibleSeatMask=-1;
  string posterSeatOrder="";
  readonly string[] posterSeatKeys=new string[8];
  Func<bool> posterChoiceValid;
  Action posterChatRestore;
  readonly Session.Client[] posterSeatClients=new Session.Client[8];
  readonly bool[] posterSeatClosed=new bool[8];
  bool PosterScene => posterRoot!=null && !posterLegacy && panel==PanelType.Players && orderManager.LobbyInfo.Slots.Count<=8;
  string PosterText(string key) => FluentProvider.GetMessage("lobby-poster-"+key);
  string PosterCountry(Session.Client client) => client!=null && factions.TryGetValue(client.Faction,out var faction)
   ? FluentProvider.GetMessage(faction.Name) : client?.Faction??"";
  (string Collection,string Image) PosterFlag(Session.Client client)
  {
   var id=client?.Faction??"Random";
   var icon=factions.TryGetValue(id,out var faction)?faction.Icon:null;
   return LobbyPosterPolicy.Flag(id,modData.RuntimeMapOverlay?.ModeId,icon);
  }
  LobbyPosterButtonWidget PosterButton(Widget parent,Func<string> text,Action click)
  {
   var button=new LobbyPosterButtonWidget(modData) { Background=LobbyPosterArt.RoomControl,GetText=text,OnClick=click,Font=Platform.IsIOS?"IosBold":"Bold",ConsumeDisabledInput=true,TextColor=Color.White };
   parent?.AddChild(button); return button;
  }
  void InitializePosterLobby(Dictionary<string,MiniYaml> args)
  {
   if(!LobbyPosterArt.UsePosterLobby(Game.Settings.Game.MenuTheme,Platform.IsIOS) ||
    !args.TryGetValue("PosterLobby",out var enabled) || enabled.Value!="true") return;
   var content=lobby.GetOrNull("LOBBY_CONTENT");
   if(content==null) return;
   // Old widgets and their callbacks stay alive for advanced slot/admin/chat/options work.
   foreach(var child in content.Children.ToArray())
   {
    if(child.Id=="MAP_PREVIEW_ROOT" || child.Id=="CHANGEMAP_BUTTON") continue;
    var visible=child.IsVisible;posterVisibility[child]=visible;
    child.IsVisible=()=>!PosterScene && visible();
   }
   var brand=lobby.GetOrNull("MAC_BRAND_TITLE");
   // The full-width navigation already identifies this room on every panel.
   if(brand!=null) { posterVisibility[brand]=()=>false; brand.IsVisible=()=>false; }
   posterBackdrop=new LobbyPosterBackdropWidget();
   lobby.AddChild(posterBackdrop);lobby.Children.Remove(posterBackdrop);lobby.Children.Insert(0,posterBackdrop);
   posterMapPanel=new LobbyPosterPanelWidget { Background=LobbyPosterArt.RoomPanel,PlainSurface=true,StraightFrame=true,IsVisible=()=>PosterScene };
   content.AddChild(posterMapPanel);content.Children.Remove(posterMapPanel);content.Children.Insert(0,posterMapPanel);
   posterCountryFlags=new LobbyCountryFlags(modData);
   posterRoot=new ContainerWidget { Id="POSTER_LOBBY" }; content.AddChild(posterRoot);
   for(var i=0;i<8;i++)
   {
    var seat=i;
    Session.Client Client() => posterSeatClients[seat];
    var card=new LobbyPosterWidget { CompactCard=true,ResolveFlag=posterCountryFlags.Resolve,Seat=seat,Client=Client,Country=()=>PosterCountry(Client()),Flag=()=>PosterFlag(Client()),
     PortraitKey=()=>Client()!=null && factions.TryGetValue(Client().Faction,out var portraitFaction)?LobbyPosterPolicy.Portrait(Client().Faction,portraitFaction.Side,modData.RuntimeMapOverlay?.ModeId,portraitFaction.Icon):"allies",
     Side=()=>Client()!=null && factions.TryGetValue(Client().Faction,out var f)?f.Side:null,
     Current=()=>Client()!=null && Client().Index==orderManager.LocalClient?.Index,
     Closed=()=>posterSeatClosed[seat],
     IsVisible=()=>PosterScene,
     Click=()=>
     {
      var slots=orderManager.LobbyInfo.Slots.ToArray();
      var boundSeat=Array.FindIndex(slots,s=>s.Key==posterSeatKeys[seat]);
      if(boundSeat<0 || orderManager.LobbyInfo.ClientInSlot(posterSeatKeys[seat])?.Index!=Client()?.Index) return;
      if(Game.Settings.Game.MenuTheme==MenuThemeMode.SovietMetal || Game.IsHost) { OpenPosterSeat(boundSeat); return; }
      if(Client()==null && !slots[boundSeat].Value.Closed && orderManager.LocalClient!=null && !orderManager.LocalClient.IsReady)
       orderManager.IssueOrder(Order.Command("slot "+slots[boundSeat].Key));
      else if(Client()?.Index==orderManager.LocalClient?.Index || (Game.IsHost && Client()?.IsBot==true)) OpenPosterSeat(boundSeat);
      else if(Game.IsHost) ShowPosterLegacy(PanelType.Players);
     } };
    posterCards.Add(card);posterRoot.AddChild(card);
   }
   posterBack=PosterButton(posterRoot,()=>PosterScene?PosterText("back"):PosterText("room"),()=>
   {
    if(PosterScene) lobby.Get<ButtonWidget>("DISCONNECT_BUTTON").OnClick();
    else { foreach(var entry in posterVisibility) entry.Key.IsVisible=entry.Value;posterLegacy=false;panel=PanelType.Players;ApplyIosLobbyLayout(); }
   });
   posterOptions=PosterButton(posterRoot,()=>PosterText("settings"),()=>ShowPosterLegacy(PanelType.Options));
   posterMusic=PosterButton(posterRoot,()=>FluentProvider.GetMessage("map-deployment-title"),()=> {
    var source = lobby.Get("MAP_PREVIEW_ROOT").Get("MAP_PREVIEW").Get("MAP_SMALL").Get<MapPreviewWidget>("MAP_PREVIEW");
    if (source != null) OpenPosterMapPreview(source);
   });
   posterMusic.IsVisible=()=>PosterScene;
   posterManage=PosterButton(posterRoot,()=>PosterText("manage"),()=>ShowPosterLegacy(PanelType.Players));
   posterChat=PosterButton(posterRoot,()=>PosterText("chat"),OpenPosterChat);
   foreach(var button in new[]{posterOptions,posterManage,posterChat}) button.IsVisible=()=>PosterScene;
   posterTitle=new LabelWidget(modData) { Font="SettingsBold",TextColor=Color.White,Align=TextAlign.Center,GetText=()=>WidgetUtils.TruncateText(orderManager.LobbyInfo.GlobalSettings.ServerName,Math.Max(1,posterTitle.Bounds.Width),Game.Renderer.Fonts[posterTitle.Font]),IsVisible=()=>PosterScene };
   posterCount=new LabelWidget(modData) { Font="SettingsBold",TextColor=Color.White,Align=TextAlign.Center,GetText=()=>orderManager.LobbyInfo.Clients.Count(c=>c.Slot!=null)+"/"+orderManager.LobbyInfo.Slots.Count,IsVisible=()=>PosterScene };
   posterPing=new LabelWidget(modData) { Font="SettingsBold",TextColor=Color.FromArgb(255,31,224,113),Align=TextAlign.Center,GetText=()=>
   {
    var reading=orderManager.NetworkLatency.Read(true,Game.RunTime);
    return reading.State==LatencyState.Available?reading.Milliseconds+" ms":"";
   },IsVisible=()=>PosterScene };
   posterBrand=new ImageWidget { ImageCollection="lobby-wordmark",ImageName="brand",StretchToFit=true,IsVisible=()=>PosterScene };
   posterMark=new ImageWidget { ImageCollection="cc-soviet-brand-mark",ImageName="brand",StretchToFit=true,IsVisible=()=>PosterScene };
   posterSubtitle=new LabelWidget(modData) { Font="Bold",TextColor=Color.White,Align=TextAlign.Center,GetText=()=>PosterText("multiplayer"),IsVisible=()=>PosterScene };
   posterRoot.AddChild(posterTitle);posterRoot.AddChild(posterBrand);posterRoot.AddChild(posterMark);posterRoot.AddChild(posterSubtitle);posterRoot.AddChild(posterCount);posterRoot.AddChild(posterPing);
   for(var i=0;i<4;i++)
   {
    var choice=i;
    var button=PosterButton(posterRoot,()=>PosterSelectedValue(choice)+"  ›",()=>OpenPosterChoice(choice));
    button.IsDisabled=()=>!CanEditPoster(choice); button.IsVisible=()=>PosterScene;
    button.Background=LobbyPosterArt.SovietConsole ? LobbyPosterArt.RoomControl : "lobby-metal-setting";posterSettings.Add(button);
   }
   posterAiControl=new LobbyPosterPanelWidget { Background=LobbyPosterArt.SovietConsole ? SovietOnlineLayout.Card : LobbyPosterArt.RoomControl,IsVisible=()=>PosterScene && skirmishMode };
   posterRoot.AddChild(posterAiControl);
   posterAiMinus=(LobbyPosterButtonWidget)PosterButton(posterAiControl,()=>"−",()=>ChangePosterBotCount(false));
   posterAiPlus=(LobbyPosterButtonWidget)PosterButton(posterAiControl,()=>"+",()=>ChangePosterBotCount(true));
   foreach(var step in new[]{posterAiMinus,posterAiPlus})
   {
    step.ConfigurationChrome=!LobbyPosterArt.SovietConsole;
    if(!LobbyPosterArt.SovietConsole) continue;
    step.LeftMargin=step.RightMargin=0;
    step.TextColor=Color.FromArgb(255,255,222,158);
    step.TextColorDisabled=Color.FromArgb(255,151,150,146);
   }
   posterAiMinus.IsDisabled=()=>PosterBotCommand(false)==null;
   posterAiPlus.IsDisabled=()=>PosterBotCommand(true)==null;
   posterAiCount=new LabelWidget(modData) { Align=TextAlign.Center,CenterVerticallyOnGlyphs=LobbyPosterArt.SovietConsole,TextColor=Color.White,GetText=()=>FluentProvider.GetMessage("lobby-poster-ai-count","count",PosterBotCount) };
   posterAiControl.AddChild(posterAiCount);
   posterSelectedFlag=new LobbyPosterFlagWidget { ResolveFlag=posterCountryFlags.Resolve,Flag=()=>PosterFlag(orderManager.LocalClient),IsVisible=()=>orderManager.LocalClient!=null };
   posterSettings[0].AddChild(posterSelectedFlag);
   posterSelectedColor=new LobbyPosterSwatchWidget { GetColor=()=>orderManager.LocalClient?.Color??Color.Transparent };
   posterSettings[1].AddChild(posterSelectedColor);
   posterNotice=new LabelWidget(modData) { Font="Regular",GetText=()=>WidgetUtils.TruncateText(posterNoticeText,Math.Max(1,posterNotice.Bounds.Width),Game.Renderer.Fonts[posterNotice.Font]),TextColor=Color.Yellow,IsVisible=()=>PosterScene && Game.RunTime<posterNoticeUntil };
   posterRoot.AddChild(posterNotice);
   posterMapSize=new LabelWidget(modData) { Font="Regular",Align=TextAlign.Center,GetText=()=>map.Bounds.Width+" × "+map.Bounds.Height+" · "+FluentProvider.GetMessage("lobby-poster-player-count","count",map.PlayerCount),IsVisible=()=>PosterScene };
   posterRoot.AddChild(posterMapSize);
   posterRoomInformation=PosterButton(posterRoot,()=>WidgetUtils.TruncateText(PosterRoomInformation(),
    Math.Max(1,posterRoomInformation.Bounds.Width-12),Game.Renderer.Fonts[posterRoomInformation.Font]),OpenPosterRoomInformation);
   posterRoomInformation.IsVisible=()=>PosterScene && !skirmishMode;
   posterStart=PosterButton(posterRoot,()=>Game.IsHost?PosterStartText():PosterText(orderManager.LocalClient?.IsReady==true?"unready":"ready"),()=>
   {
    if(Game.IsHost) lobby.Get<ButtonWidget>("START_GAME_BUTTON").OnClick();
    else if(orderManager.LocalClient!=null) orderManager.IssueOrder(Order.Command("state "+(orderManager.LocalClient.IsReady?"NotReady":"Ready")));
   });
   posterStart.IsDisabled=()=>orderManager.RoomMods.Busy || (Game.IsHost ? !CurrentStartAvailability().CanStart || safeStartState.IsPending : orderManager.LocalClient==null || orderManager.LocalClient.IsObserver || !MapIsPlayable);
   posterStart.IsVisible=()=>PosterScene;
   posterStart.Background=LobbyPosterArt.RoomPrimary;posterStart.StretchBackground=false;
   var mapDownloadPage=new RoomMapDownloadWidget(modData) { Id="ROOM_MAP_DOWNLOAD_PAGE",GetMap=()=>map,
    GetHost=()=>orderManager.LobbyInfo.Clients.FirstOrDefault(c=>c.IsAdmin)?.Name??"—",
    CancelDownload=()=>orderManager.RoomMapTransfer.PauseDownload(),
    RetryDownload=()=>orderManager.RoomMapTransfer.Retry(map.Uid) };
   lobby.AddChild(mapDownloadPage);
   UpdatePosterLobbyLayout();
  }
  string PosterRoomInformation()
  {
   if(Game.RunTime<posterNoticeUntil) return posterNoticeText;
   var reason=IosLobbyStartStatus.Format(CurrentStartAvailability(),int.MaxValue,Game.Renderer.Fonts["Regular"],
    id=>orderManager.LobbyInfo.ClientWithIndex(id)?.Name??"?",(key,args)=>FluentProvider.GetMessage(key,args));
   return reason.Length==0?orderManager.LobbyInfo.GlobalSettings.ServerName:reason;
  }
  static void AddPosterHeading(Widget surface, LabelWidget label)
  {
   if (LobbyPosterArt.SovietConsole)
   {
    SovietOnlineLayout.Plate(surface, "CONSOLE_TITLE_PLATE", label.Bounds, SovietOnlineLayout.Header);
    label.CenterVerticallyOnGlyphs = true;
   }
   surface.AddChild(label);
  }

  void OpenPosterChat()
  {
   ClosePosterChoice();
   var chat=lobby.Get("LOBBYCHAT");
   var originalParent=chat.Parent;
   var originalIndex=originalParent.Children.IndexOf(chat);
   var originalBounds=chat.Bounds;
   var originalVisible=chat.IsVisible;
   var childBounds=chat.Children.ToDictionary(w=>w,w=>w.Bounds);
   posterModal=new LobbyPosterModalWidget { Bounds=posterRoot.Bounds,Close=ClosePosterChoice,CloseOnClickOutside=false };
   posterRoot.AddChild(posterModal);
   var header=posterLayout.Header;
   var box=new WidgetBounds(header.X,header.Y,header.Width,posterLayout.Footer.Bottom-header.Y);
   var surface=new LobbyPosterPanelWidget { Background=LobbyPosterArt.RoomPanel,Bounds=box };
   posterModal.AddChild(surface);
   AddPosterHeading(surface, new LabelWidget(modData) { Font="Bold",Align=TextAlign.Center,TextColor=Color.White,
    Bounds=new WidgetBounds(60,10,box.Width-120,40),GetText=()=>PosterText("chat") });
   var close=PosterButton(surface,()=>"×",ClosePosterChoice);
   close.Bounds=new WidgetBounds(box.Width-54,10,44,40);
   originalParent.Children.Remove(chat);
   surface.AddChild(chat);
   chat.IsVisible=()=>true;
   chat.Bounds=new WidgetBounds(16,60,box.Width-32,box.Height-76);
   var composerY=chat.Bounds.Height-48;
   lobbyChatPanel.Bounds=new WidgetBounds(0,0,chat.Bounds.Width,composerY-10);
   chat.Get<ButtonWidget>("CHAT_MODE").Bounds=new WidgetBounds(0,composerY,88,48);
   chatTextField.Bounds=new WidgetBounds(98,composerY,chat.Bounds.Width-196,48);
   var send=PosterButton(chat,()=>PosterText("send"),()=>chatTextField.OnEnterKey(new KeyInput()));
   send.Bounds=new WidgetBounds(chat.Bounds.Width-88,composerY,88,48);
   send.IsDisabled=()=>!chatEnabled || string.IsNullOrWhiteSpace(chatTextField.Text);
   lobbyChatPanel.ScrollToBottom();
   posterChatRestore=()=>
   {
    chatTextField.YieldKeyboardFocus();
    chat.RemoveChild(send);
    surface.Children.Remove(chat);
    chat.Parent=originalParent;
    originalParent.Children.Insert(originalIndex,chat);
    chat.Bounds=originalBounds;chat.IsVisible=originalVisible;
    foreach(var entry in childBounds) entry.Key.Bounds=entry.Value;
   };
  }
  void OpenPosterRoomInformation()
  {
   ClosePosterChoice();
   posterModal=new LobbyPosterModalWidget { Bounds=posterRoot.Bounds,Close=ClosePosterChoice };
   posterRoot.AddChild(posterModal);
   var box=posterLayout.Modal;
   var surface=new LobbyPosterPanelWidget { Background=LobbyPosterArt.RoomPanel,Bounds=box };
   posterModal.AddChild(surface);
   surface.AddChild(new LabelWidget(modData) { Font="Regular",TextColor=Color.White,WordWrap=true,
    Bounds=new WidgetBounds(16,16,box.Width-32,box.Height-84),GetText=PosterRoomInformation });
   var close=PosterButton(surface,()=>FluentProvider.GetMessage("lobby-config-done"),ClosePosterChoice);
   close.Bounds=new WidgetBounds(16,box.Height-60,box.Width-32,44);
  }
  string PosterStartText()
  {
   var reason=IosLobbyStartStatus.Format(CurrentStartAvailability(),Math.Max(1,posterStart.Bounds.Width-12),Game.Renderer.Fonts[posterStart.Font],id=>orderManager.LobbyInfo.ClientWithIndex(id)?.Name??"?",(key,args)=>FluentProvider.GetMessage(key,args));
   return WidgetUtils.TruncateText(reason.Length==0?FluentProvider.GetMessage("button-server-lobby-start-game"):reason,Math.Max(1,posterStart.Bounds.Width-12),Game.Renderer.Fonts[posterStart.Font]);
  }
  void ShowPosterLegacy(PanelType target)
  {
   ClosePosterChoice();foreach(var entry in posterVisibility) entry.Key.IsVisible=entry.Value;posterLegacy=true;panel=target;ApplyIosLobbyLayout();
  }
  string PosterSelectedValue(int choice)
  {
   var c=orderManager.LocalClient;
   if(c==null) return "—";
   return choice switch { 0=>PosterCountry(c),1=>"",2=>c.Team==0?PosterText("no-team"):c.Team.ToString(),_=>c.SpawnPoint==0?PosterText("random"):((char)('A'+c.SpawnPoint-1)).ToString() };
  }
  bool CanEditPoster(int choice, int? clientId=null)
  {
   var c=clientId.HasValue?orderManager.LobbyInfo.ClientWithIndex(clientId.Value):orderManager.LocalClient;
   if(c==null || c.IsObserver || c.IsReady || orderManager.LocalClient?.IsReady==true || !MapIsPlayable || !orderManager.LobbyInfo.Slots.TryGetValue(c.Slot,out var slot)) return false;
   if(c.Index!=orderManager.LocalClient?.Index && (!Game.IsHost || (choice<2 && !c.IsBot))) return false;
   return choice switch { 0=>!slot.LockFaction,1=>!slot.LockColor,2=>!slot.LockTeam,_=>!slot.LockSpawn };
  }
  void UpdatePosterLobbyLayout()
  {
   if(posterRoot==null) return;
   if(posterChoiceValid!=null && !posterChoiceValid()) ClosePosterChoice();
   // Preserve both the geometry and its client binding while an interaction is active.
   if(posterModal!=null || Ui.MouseFocusWidget!=null) return;
   var seat=0;
   foreach(var slot in orderManager.LobbyInfo.Slots)
   {
    if(seat==8) break;
    posterSeatKeys[seat]=slot.Key;
    posterSeatClients[seat]=orderManager.LobbyInfo.ClientInSlot(slot.Key);
    posterSeatClosed[seat++]=slot.Value.Closed;
   }
   for(;seat<8;seat++) { posterSeatClients[seat]=null;posterSeatClosed[seat]=true; }
   if(posterChoiceValid!=null && !posterChoiceValid()) ClosePosterChoice();
   if (posterPendingBotCount >= 0 && (posterPendingBotCount != PosterBotCount || Game.RunTime >= posterPendingBotUntil)) posterPendingBotCount = -1;
   var content=posterRoot.Parent;
   if(PosterScene)
   {
    var snapshot = SovietOnlineLayout.Screen(Game.Renderer.Resolution);
    if (iosLayoutPolicy.IsPhone)
     content.Bounds = MultiplayerScreenLayout.PhoneSurfaceBounds(snapshot,
      Math.Max(24, (int)(28 * Math.Max(1, iosLayoutPolicy.MinimumTarget / 44f))));
    else
    {
     var safe = snapshot.SafeBounds;
     content.Bounds = new WidgetBounds(safe.X + 10, safe.Y + 10,
      Math.Max(1, safe.Width - 20), Math.Max(1, safe.Height - 20));
    }
   }
   posterBackdrop.Bounds=new WidgetBounds(0,0,lobby.Bounds.Width,lobby.Bounds.Height);
   var size=new int2(content.Bounds.Width,content.Bounds.Height);
   var visibleSeats=LobbyPosterPolicy.VisibleSeats(posterSeatClients.Select(c=>c!=null).ToArray(),posterSeatClosed.Take(Math.Min(8,orderManager.LobbyInfo.Slots.Count)).ToArray());
   var seatOrder=string.Join(",",visibleSeats.Select(i=>posterSeatKeys[i]));
   var visibleMask=visibleSeats.Aggregate(0,(mask,index)=>mask|(1<<index));
   if(posterSize==size && posterLayoutWasScene==PosterScene && posterVisibleSeatMask==visibleMask && posterSeatOrder==seatOrder) return;
   // Keep the pressed/editor target in place until the interaction ends.
   if(posterModal!=null || Ui.MouseFocusWidget!=null) return;
   posterVisibleSeatMask=visibleMask;posterSeatOrder=seatOrder;
   ClosePosterChoice();posterSize=size;posterLayoutWasScene=PosterScene;
   posterRoot.Bounds=new WidgetBounds(0,0,size.X,size.Y);
   var console = LobbyPosterArt.SovietConsole;
   posterLayout=new LobbyPosterLayout(size.X,size.Y,Math.Max(1,iosLayoutPolicy?.MinimumTarget/44f??1),true,
    posterSeatClients.Count(c=>c!=null),orderManager.LobbyInfo.Slots.Count,console);
   var l=posterLayout;var h=l.Header;var gap=l.Gap;
   posterBack.Bounds=new WidgetBounds(h.X,h.Y,Math.Max(54,h.Width*9/100),h.Height);
   if(!PosterScene)
   {
    // Return to the card room in the existing first tab, without covering its label.
    var tabs=lobby.Get(skirmishMode?"SKIRMISH_TABS":"MULTIPLAYER_TABS");
    var players=tabs.Get<ButtonWidget>("PLAYERS_TAB");
    var tabBounds=players.RenderBounds;
    var origin=content.RenderBounds;
    posterBack.Bounds=new WidgetBounds(tabBounds.X-origin.X,tabBounds.Y-origin.Y,tabBounds.Width,tabBounds.Height);
    posterBack.Font=players.Font;
    players.IsVisible=()=>false;
    return;
   }
   foreach(var entry in posterVisibility) entry.Key.IsVisible=()=>false;
   for(var i=0;i<8;i++)
   {
    var seatIndex=i;
    var displayIndex=Array.IndexOf(visibleSeats,i);
    posterCards[i].IsVisible=()=>PosterScene && (posterVisibleSeatMask&(1<<seatIndex))!=0;
    if(displayIndex<0) continue;
    var cardBounds=l.Card(displayIndex);
    posterCards[i].Bounds=cardBounds;
    posterCards[i].VerticalCard=l.VisibleCapacity<=4;
    posterCards[i].Font=cardBounds.Height>=72?"SettingsRegular":"Regular";
   }
   var buttonFont=console || l.Footer.Height>=64 ? "SettingsBold" : "Bold";
   foreach(var button in posterSettings) button.Font=buttonFont;
   foreach(var button in new[]{posterBack,posterOptions,posterManage,posterChat,posterStart}) button.Font=console ? (h.Height >= 58 ? "BigBold" : "SettingsBold") : l.Header.Height>=50?"SettingsBold":"Small";
   // Navigation lives in the header; the footer contains distinct room actions only.
   posterSelectedFlag.IsVisible=()=>false;posterSelectedColor.IsVisible=()=>false;
   var footerActions=LobbyPosterPolicy.FooterActions(skirmishMode);
   for(var i=0;i<posterSettings.Count;i++)
   {
    var button=posterSettings[i];
    var visible=i<footerActions.Length;
    var aiPlaceholder=skirmishMode && i==0;
    button.IsVisible=()=>PosterScene && visible && !aiPlaceholder;
    if(!visible) continue;
    var action=footerActions[i];
    button.Bounds=skirmishMode?l.Setting(3):l.RoomAction(i);
    button.GetText=()=>action=="ai-count" ? "AI  " + PosterBotCount : action=="ai-remove" ? "−" : action=="ai-add" ? "+" : PosterText(action);
    button.OnClick=()=>
    {
     if(action=="ai-remove" || action=="ai-add") ChangePosterBotCount(action=="ai-add");
     else if(action=="mods") modLibraryButton?.OnClick();
     else if(action=="chat") OpenPosterChat();
     else lobby.Get<ButtonWidget>("DISCONNECT_BUTTON").OnClick();
    };
    button.IsDisabled=()=>action=="ai-count" || ((action=="ai-remove" || action=="ai-add") ? PosterBotCommand(action=="ai-add")==null : action=="mods" && (modLibraryButton==null || modLibraryButton.IsDisabled()));
    button.LeftMargin=0;button.Align=TextAlign.Center;
   }
   posterAiControl.Bounds=l.AiCountControl;
   posterAiCount.Font=buttonFont;
   var aiTextWidth=Game.Renderer.Fonts[buttonFont].Measure(posterAiCount.GetText()).X;
   if(console)
   {
    var minus=LobbyPosterLayout.ConsoleStepper(posterAiControl.Bounds.Width,l.Footer.Height,false,aiTextWidth);
    var plus=LobbyPosterLayout.ConsoleStepper(posterAiControl.Bounds.Width,l.Footer.Height,true,aiTextWidth);
    posterAiMinus.Bounds=minus.Face;
    posterAiPlus.Bounds=plus.Face;
    posterAiMinus.ParentEventBounds=minus.Hit.ToRectangle();
    posterAiPlus.ParentEventBounds=plus.Hit.ToRectangle();
    posterAiMinus.Font=posterAiPlus.Font=minus.Face.Height>=50?"Title":"SettingsTitle";
    posterAiCount.Bounds=new WidgetBounds(minus.Hit.Right,0,plus.Hit.X-minus.Hit.Right,l.Footer.Height);
   }
   else
   {
    posterAiMinus.Bounds=LobbyPosterLayout.StepperHitArea(posterAiControl.Bounds.Width,l.Footer.Height,false,aiTextWidth);
    posterAiPlus.Bounds=LobbyPosterLayout.StepperHitArea(posterAiControl.Bounds.Width,l.Footer.Height,true,aiTextWidth);
    posterAiMinus.Font=posterAiPlus.Font=l.Footer.Height>=44?"Title":"SettingsTitle";
    posterAiCount.Bounds=new WidgetBounds(posterAiMinus.Bounds.Right,0,posterAiPlus.Bounds.X-posterAiMinus.Bounds.Right,l.Footer.Height);
   }
   posterRoomInformation.Bounds=l.RoomInformation;
   posterRoomInformation.Font=console ? "Bold" : "Small";
   posterNotice.IsVisible=()=>false;
   posterMapSize.IsVisible=()=>false;
   // Reserve an explicit central brand region instead of squeezing it between admin controls.
   var b=h.Width/100;
   posterManage.IsVisible=()=>false; // Chat opens the retained player/admin surface too.
   posterChat.Bounds=new WidgetBounds(h.X+h.Width*69/100,h.Y,b*8-gap,h.Height);
   posterOptions.Bounds=new WidgetBounds(h.X+h.Width*77/100,h.Y,b*14-gap,h.Height);
   posterPing.Bounds=new WidgetBounds(h.X+h.Width*91/100,h.Y,h.Width*9/100,h.Height/2);
   posterCount.Bounds=new WidgetBounds(h.X+h.Width*91/100,h.Y+h.Height/2,h.Width*9/100,h.Height/2);
   var titleLeft=posterBack.Bounds.Right+gap;
   posterTitle.Font=h.Height>=50?"SettingsBold":"Regular";
   posterTitle.Align=TextAlign.Left;
   posterTitle.Bounds=new WidgetBounds(titleLeft,h.Y,Math.Max(1,h.X+h.Width*39/100-titleLeft-gap),h.Height);
   var brandWidth=h.Width*29/100;
   var markSize=Math.Max(1,h.Height-4);
   var brandHeight=Math.Max(1,Math.Min(h.Height-19,(brandWidth-markSize-gap)*122/562));
   var wordWidth=Math.Max(1,brandHeight*562/122);
   var brandLeft=h.X+h.Width*39/100+(brandWidth-markSize-gap-wordWidth)/2;
   posterMark.Bounds=new WidgetBounds(brandLeft,h.Y+2,markSize,markSize);
   posterBrand.Bounds=new WidgetBounds(brandLeft+markSize+gap,h.Y,wordWidth,brandHeight);
   posterSubtitle.Bounds=new WidgetBounds(posterBrand.Bounds.X,h.Bottom-19,wordWidth,19);
   posterCount.Font=posterPing.Font=h.Height>=50?"SettingsBold":"Small";
   // Both themes share navigation and room actions; artwork stays theme-specific.
   {
    posterBack.IsVisible=()=>!PosterScene;
    posterBrand.Bounds=new WidgetBounds(h.X+h.Height,h.Y+h.Height/8,h.Width/4-h.Height,h.Height*3/4);
    posterMark.Bounds=new WidgetBounds(h.X,h.Y,h.Height,h.Height);
    posterSubtitle.IsVisible=()=>false;
    posterBrand.IsVisible=()=>false;posterMark.IsVisible=()=>false;posterTitle.IsVisible=()=>false;
    var tabsX=h.X;var tabWidth=(h.Width-2*gap)/3;
    var middleWidth=tabWidth;
    if(console)
    {
     tabWidth=(h.Width-2*gap+1)/3;
     middleWidth=h.Width-2*gap-2*tabWidth;
    }
    posterManage.IsVisible=()=>PosterScene;
    posterManage.OnClick=OpenPosterLocalConfiguration;
    posterManage.Background=LobbyPosterArt.RoomPrimary;
    posterManage.Bounds=new WidgetBounds(tabsX,h.Y,tabWidth,h.Height);
    posterOptions.Bounds=new WidgetBounds(tabsX+tabWidth+gap,h.Y,middleWidth,h.Height);
    var musicX=tabsX+tabWidth+middleWidth+2*gap;
    posterMusic.Bounds=new WidgetBounds(musicX,h.Y,h.Right-musicX,h.Height);
    posterMusic.Font=posterOptions.Font;
    posterTitle.Bounds=new WidgetBounds(tabsX+3*(tabWidth+gap),h.Y,Math.Max(1,h.Right-tabsX-3*(tabWidth+gap)),h.Height);
    posterChat.IsVisible=()=>false;posterCount.IsVisible=()=>false;posterPing.IsVisible=()=>false;
   }
   posterStart.Bounds=l.Start;
   posterStart.Font=console || l.Footer.Height>=64?"BigBold":"Bold";
   posterStart.Background=LobbyPosterArt.RoomPrimary;posterStart.StretchBackground=false;
   posterMapPanel.Bounds=l.Map;
   var mapRoot=lobby.Get("MAP_PREVIEW_ROOT");
   var mapBounds=l.Map;mapBounds.X+=gap;mapBounds.Y+=gap;mapBounds.Width-=2*gap;mapBounds.Height-=skirmishMode ? 2*gap : Math.Max(44,h.Height)+gap*3;
   mapRoot.Bounds=mapBounds;
   IosMapPreviewLayout.Apply(mapRoot,iosLayoutPolicy);
   LayoutPosterMap(mapRoot);
   if (skirmishMode) lobby.Get<ButtonWidget>("CHANGEMAP_BUTTON").IsVisible=()=>!PosterScene;
   lobby.Get<ButtonWidget>("CHANGEMAP_BUTTON").Background=LobbyPosterArt.RoomControl;
   if(lobby.Get<ButtonWidget>("CHANGEMAP_BUTTON") is LobbyPosterButtonWidget changeMap) changeMap.StraightFrame=true;
   lobby.Get("CHANGEMAP_BUTTON").Bounds=new WidgetBounds(l.Map.X+gap,l.Map.Bottom-Math.Max(44,h.Height)-gap,l.Map.Width-2*gap,Math.Max(44,h.Height));
  }
  void LayoutPosterMap(Widget root)
  {
   // This narrow column remains vertical even when the older phone preview uses two columns.
   var preview=root.GetOrNull("MAP_PREVIEW");
   if(preview==null) return;
   var width=root.Bounds.Width;var height=root.Bounds.Height;
   var padding=Math.Max(6,posterLayout.Gap);
   var imageHeight=Math.Max(1,height-2*padding);
   var transfer=new LobbyMapTransferLayout(width,height,posterLayout.Gap);
   foreach(var id in new[]{"MAP_LARGE","MAP_SMALL"})
   {
    var section=preview.Children.FirstOrDefault(c=>c.Id==id);
    if(section==null) continue;
    var background=section.GetOrNull("MAP_BG");
    if(background!=null)
    {
     // The inherited dialog3 canvas tiles control artwork; use a quiet fill here.
     if(background is BackgroundWidget mapBackground)
      mapBackground.Background="lobby-metal-map-preview-surface";
     background.Bounds=id=="MAP_SMALL"?transfer.Image:new WidgetBounds(padding,padding,Math.Max(1,width-2*padding),imageHeight);
     var image=background.GetOrNull("MAP_PREVIEW");
     if(image!=null) image.Bounds=new WidgetBounds(0,0,background.Bounds.Width,background.Bounds.Height);
     if(image is MapPreviewWidget mapImage) mapImage.OnMouseDown=mi=> { if(mi.Button!=MouseButton.Left) return;
      if(skirmishMode) { var change=lobby.Get<ButtonWidget>("CHANGEMAP_BUTTON"); if(!change.IsDisabled()) change.OnClick(); }
      else OpenPosterMapPreview(mapImage); };
    }
    var title=section.GetOrNull<LabelWidget>("MAP_TITLE");
    if(title!=null) title.IsVisible=()=>false;
   }
   foreach(var id in new[]{"MAP_DOWNLOADING","MAP_VALIDATING"})
   {
    var state=preview.Children.FirstOrDefault(c=>c.Id==id);
    if(state==null) continue;
    foreach(var child in state.Children)
    {
     if(child is LabelWidget label)
     {
      label.Bounds=transfer.Status;label.WordWrap=true;label.Align=TextAlign.Center;
      label.Font="Small";
     }
     else if(child is ProgressBarWidget) child.Bounds=transfer.Progress;
    }
   }
   var available=preview.Children.FirstOrDefault(c=>c.Id=="MAP_AVAILABLE");
   foreach(var id in new[]{"MAP_TYPE","MAP_AUTHOR"})
   {
    var label=available?.GetOrNull<LabelWidget>(id);
    if(label!=null) label.IsVisible=()=>false;
   }
  }

  void ClosePosterChoice()
  {
   if(posterModal==null) return;
   posterChatRestore?.Invoke();posterChatRestore=null;
   posterRoot.RemoveChild(posterModal);posterModal=null;posterChoiceValid=null;
   posterModPreviews?.Dispose();posterModPreviews=null;
  }
  void ShowPosterModLibrary(List<DropDownOption> choices, int selectableCount)
  {
   ClosePosterChoice();
   var l=posterLayout;var g=l.Gap;var bounds=l.ModLibrary(choices.Count);var header=Math.Max(44,l.Header.Height);
   posterModal=new LobbyPosterModalWidget { Bounds=posterRoot.Bounds,Close=ClosePosterChoice };
   posterRoot.AddChild(posterModal);
   var surface=new LobbyPosterPanelWidget { Background=LobbyPosterArt.RoomPanel,Bounds=bounds };
   posterModal.AddChild(surface);
   AddPosterHeading(surface, new LabelWidget(modData) { Bounds=new WidgetBounds(g,g,bounds.Width-header-3*g,header),Font="SettingsBold",TextColor=Color.White,Align=TextAlign.Center,GetText=()=>PosterText("mods") });
   var close=PosterButton(surface,()=>"×",ClosePosterChoice);
   close.Bounds=new WidgetBounds(bounds.Width-header-g,g,header,header);
   var bodyHeight=bounds.Height-2*header-4*g;
   var columns=bounds.Width>=540?2:1;
   var cardHeight=Math.Max(90,header*2);
   var rowCount=(choices.Count+columns-1)/columns;
   var scrollbar=rowCount*(long)(cardHeight+g)+g>bodyHeight?24:0;
   var scroll=new ScrollPanelWidget(modData) { Bounds=new WidgetBounds(g,header+2*g,bounds.Width-2*g,bodyHeight),Background="cc-mp-surface",ScrollBarBackground="cc-mp-surface",Button="cc-mp-control",ScrollBar=scrollbar==0?ScrollBar.Hidden:ScrollBar.Right,ScrollbarWidth=scrollbar,ItemSpacing=g,TopBottomSpacing=g,EnableContentDragging=true };
   surface.AddChild(scroll);
   posterModPreviews=new LobbyModPreviews();
   var pending=choices.Take(selectableCount).FirstOrDefault(c=>c.IsSelected());
   var cardWidth=Math.Max(1,(scroll.Bounds.Width-scrollbar-(columns+1)*g)/columns);
   for(var offset=0;offset<choices.Count;offset+=columns)
   {
    var strip=new ContainerWidget { Bounds=new WidgetBounds(0,0,scroll.Bounds.Width-scrollbar,cardHeight) };
    scroll.AddChild(strip);
    for(var col=0;col<columns && offset+col<choices.Count;col++)
    {
     var index=offset+col;var selected=choices[index];var selectable=index<selectableCount;
     var card=PosterButton(strip,()=>"",()=>
     {
      if(disposed || modLibraryButton.IsDisabled()) return;
      if(selectable) { pending=selected; return; }
      ClosePosterChoice();selected.OnClick();
     });
     card.Bounds=new WidgetBounds(g+col*(cardWidth+g),0,cardWidth,cardHeight);
     card.IsHighlighted=()=>ReferenceEquals(pending,selected);
     card.IsDisabled=()=>modLibraryButton.IsDisabled();
     var preview=posterModPreviews.Load(selected.PreviewPath);
     var textLeft=2*g;
     if(preview!=null)
     {
      var side=Math.Min(cardHeight-2*g,cardWidth/3);
      var scale=Math.Min((float)side/preview.Size.X,(float)side/preview.Size.Y);
      var imageWidth=Math.Max(1,(int)(preview.Size.X*scale));var imageHeight=Math.Max(1,(int)(preview.Size.Y*scale));
      card.AddChild(new ImageWidget { Bounds=new WidgetBounds(g+(side-imageWidth)/2,(cardHeight-imageHeight)/2,imageWidth,imageHeight),StretchToFit=true,GetSprite=()=>preview });
      textLeft=side+2*g;
     }
     var textWidth=Math.Max(1,cardWidth-textLeft-2*g);
     card.AddChild(new LabelWidget(modData) { Bounds=new WidgetBounds(textLeft,g,textWidth,header),Font="SettingsBold",TextColor=Color.White,
      GetText=()=>WidgetUtils.TruncateText((ReferenceEquals(pending,selected)?"✓ ":"")+selected.Title,textWidth,Game.Renderer.Fonts["SettingsBold"]) });
     card.AddChild(new LabelWidget(modData) { Bounds=new WidgetBounds(textLeft,header+g,textWidth,cardHeight-header-2*g),Font="Small",TextColor=Color.White,
      GetText=()=>WidgetUtils.TruncateText(selected.Detail??"",textWidth,Game.Renderer.Fonts["Small"]) });
    }
   }
   var cancel=PosterButton(surface,()=>PosterText("cancel"),ClosePosterChoice);
   cancel.Bounds=new WidgetBounds(g,bounds.Height-header-g,(bounds.Width-3*g)/2,header);
   var apply=PosterButton(surface,()=>PosterText("apply-mod"),()=>
   {
    if(disposed || pending==null || modLibraryButton.IsDisabled()) return;
    var choice=pending;ClosePosterChoice();
    if(!choice.IsSelected()) choice.OnClick();
   });
   apply.Bounds=new WidgetBounds(cancel.Bounds.Right+g,cancel.Bounds.Y,bounds.Width-cancel.Bounds.Right-2*g,header);
   apply.IsDisabled=()=>pending==null || modLibraryButton.IsDisabled();
  }
  void OpenPosterLocalConfiguration()
  {
   var slots=orderManager.LobbyInfo.Slots.ToArray();
   var seat=Array.FindIndex(slots,s=>orderManager.LobbyInfo.ClientInSlot(s.Key)?.Index==orderManager.LocalClient?.Index);
   if(seat>=0) OpenPosterSeat(seat);
  }
  void OpenPosterSeat(int seat)
  {
   var slots=orderManager.LobbyInfo.Slots.ToArray();
   if(seat>=slots.Length) return;
   ClosePosterChoice();
   var slot=slots[seat].Value;var key=slots[seat].Key;
   var client=orderManager.LobbyInfo.ClientInSlot(key);
   if((client!=null && client.Index==orderManager.LocalClient?.Index) || (Game.IsHost && (client==null || client.IsBot)))
   {
    OpenPosterDirectSeat(key,client?.Index??-1);
    return;
   }
   var l=posterLayout;var g=l.Gap;var box=l.Modal;var row=Math.Max(40,Math.Min(56,(box.Height-4*g)/4));
   var needsManagement=client==null || (Game.IsHost && client.IsBot);
   var compactHeight=Math.Min(box.Height,(needsManagement?4:3)*row+(needsManagement?5:4)*g);
   box.Y+=(box.Height-compactHeight)/2;box.Height=compactHeight;
   if(Platform.IsIOS && !iosLayoutPolicy.IsPhone)
   {
    var width=Math.Min(posterRoot.Bounds.Width-4*g,Math.Max(box.Width,(int)(box.Width*1.15f)));
    box.X+=(box.Width-width)/2;box.Width=width;
   }
   posterModal=new LobbyPosterModalWidget { Bounds=posterRoot.Bounds,Close=ClosePosterChoice };
   posterRoot.AddChild(posterModal);
   var surface=new LobbyPosterPanelWidget { Background=LobbyPosterArt.RoomPanel,Bounds=box };posterModal.AddChild(surface);
   var close=PosterButton(surface,()=>"×",ClosePosterChoice);close.Bounds=new WidgetBounds(box.Width-row-g,g,row,row);
   AddPosterHeading(surface, new LabelWidget(modData) { Bounds=new WidgetBounds(g,g,box.Width-row-3*g,row),Font="Bold",TextColor=Color.White,GetText=()=>client==null?PosterText("empty"):client.IsBot?FluentProvider.GetMessage(client.Name):client.Name });
   var id=client?.Index;
   for(var i=0;i<4;i++)
   {
    var kind=i;
    var dropdown=new DropDownButtonWidget(modData) { Background="cc-mp-control",Font="Bold",TextColor=Color.White,
     Bounds=new WidgetBounds(g+(i%2)*(box.Width-g)/2,row+2*g+(i/2)*(row+g),(box.Width-3*g)/2,row) };
    Session.Client Current()=>id.HasValue?orderManager.LobbyInfo.ClientWithIndex(id.Value):null;
    dropdown.GetText=()=>
    {
     var c=Current();
     var value=c==null?"—":kind switch { 0=>PosterCountry(c),1=>"",2=>c.Team==0?PosterText("no-team"):c.Team.ToString(),_=>c.SpawnPoint==0?PosterText("random"):((char)('A'+c.SpawnPoint-1)).ToString() };
     return PosterText(new[]{"country","color","team","spawn"}[kind])+": "+value;
    };
    dropdown.IsDisabled=()=>!id.HasValue || !CanEditPoster(kind,id.Value);
    dropdown.OnMouseDown+=_=>
    {
     var c=Current();
     if(c==null || dropdown.IsDisabled()) return;
     if(kind==0) LobbyUtils.ShowFactionDropDown(dropdown,c,orderManager,factions);
     else if(kind==1) colorManager.ShowClassicColorDropDown(dropdown,c.Color,color=>
     {
      if(!CanEditPoster(kind,c.Index)) return;
      if(c.Index==orderManager.LocalClient?.Index) { Game.Settings.Player.Color=color;Game.Settings.Save(); }
      orderManager.IssueOrder(Order.Command($"color {c.Index} {color}"));
     });
     else if(kind==2) LobbyUtils.ShowTeamDropDown(dropdown,c,orderManager,map.PlayerCount);
     else
     {
      var choices=Enumerable.Range(0,map.SpawnPoints.Length+1).Except(orderManager.LobbyInfo.Clients.Where(other=>other.Index!=c.Index && other.SpawnPoint!=0).Select(other=>other.SpawnPoint)).Except(orderManager.LobbyInfo.DisabledSpawnPoints);
      LobbyUtils.ShowSpawnDropDown(dropdown,c,orderManager,choices);
     }
    };
    if(kind==1) dropdown.AddChild(new LobbyPosterSwatchWidget { GetColor=()=>Current()?.Color??Color.Transparent,Bounds=new WidgetBounds(Math.Max(0,dropdown.Bounds.Width-row-30),10,20,Math.Max(10,row-20)) });
    IosResponsiveText.Configure(dropdown);
    surface.AddChild(dropdown);
   }
   if(needsManagement)
   {
    var action=new DropDownButtonWidget(modData) { Background="cc-mp-control",Font="Bold",TextColor=Color.White,Bounds=new WidgetBounds(g,box.Height-row-g,box.Width-2*g,row) };
    action.GetText=()=>PosterText(Game.IsHost?"manage":"room");
    action.IsDisabled=()=>orderManager.LocalClient==null || orderManager.LocalClient.IsReady || (!Game.IsHost && (client!=null || slot.Closed));
    action.OnClick=()=>
    {
     if(action.IsDisabled()) return;
     if(Game.IsHost) LobbyUtils.ShowSlotDropDown(action,slot,client,orderManager,map,modData);
     else { orderManager.IssueOrder(Order.Command("slot "+key));ClosePosterChoice(); }
    };
    surface.AddChild(action);
   }
   var mapUid=map.Uid;
   posterChoiceValid=()=>map.Uid==mapUid && orderManager.LobbyInfo.Slots.ContainsKey(key) && orderManager.LobbyInfo.ClientInSlot(key)?.Index==client?.Index;
  }
  void OpenPosterDirectSeat(string key, int clientId)
  {
   var viewport = Game.Renderer.Resolution;
   var screen = IosScreenMetrics.SnapshotFor(viewport, forTouchControls: true);
   var expanded = LobbyConfigurationLayout.IsExpandedPhone(screen, Platform.IsTouchFirst);
   var root = MultiplayerScreenLayout.ConfigurationBounds(screen, Platform.IsTouchFirst,
    posterRoot.Bounds, posterRoot.RenderOrigin);
   Session.Client Current() => orderManager.LobbyInfo.ClientWithIndex(clientId);
   var canManageSlot = Game.IsHost && (Current() == null || Current().IsBot);
   var console = LobbyPosterArt.SovietConsole;
   var layout = new LobbyConfigurationLayout(root.Width, root.Height, iosLayoutPolicy.IsPhone, expanded,
    LobbyConfigurationLayout.HeaderClearance(screen, Platform.IsTouchFirst), console, canManageSlot,
    Platform.IsTouchFirst ? screen.LogicalPoints(44) : 44);
   var g = layout.Gap;
   var box = layout.Box;
   var title = layout.TitleHeight;
   posterModal = new LobbyPosterModalWidget { Bounds = root, Close = ClosePosterChoice };
   posterRoot.AddChild(posterModal);
   var surface = new ContainerWidget { Id = "CONFIG_SURFACE", Bounds = box };
   posterModal.AddChild(surface);
   var surfaceOrigin = surface.RenderOrigin;
   // Paint one continuous screen frame, including the camera-side background.
   surface.AddChild(new LobbyConfigurationArtWidget { Kind = "outer", Bounds =
    new WidgetBounds(-surfaceOrigin.X, -surfaceOrigin.Y, viewport.Width, viewport.Height) });

   string Message(string id) => FluentProvider.GetMessage("lobby-config-" + id);
   string notice = null;
   LabelWidget Label(Widget parent, WidgetBounds bounds, Func<string> text, string font = "Bold", TextAlign align = TextAlign.Center)
   {
    if (font == "Small" && Game.Renderer.Fonts[font].Measure(text()).X > Math.Max(1, bounds.Width - 2))
     font = "Tiny";
    var label = new LabelWidget(modData) { Bounds = bounds, Font = font, Align = align, CenterVerticallyOnGlyphs = true, TextColor = Color.White };
    label.GetText = () => WidgetUtils.TruncateText(text(), Math.Max(1, label.Bounds.Width - 2), Game.Renderer.Fonts[label.Font]);
    parent.AddChild(label);
    return label;
   }

   LobbyPosterButtonWidget Button(Widget parent, WidgetBounds bounds, Func<bool> selected, Func<bool> disabled, Action click)
   {
    var button = PosterButton(parent, () => "", click);
    button.ConfigurationChrome = true;
    button.Bounds = bounds;
    button.IsDisabled = disabled;
    button.IsHighlighted = selected;
    button.DisabledClick = () => notice = Message("unavailable");
    button.AddChild(new LobbyConfigurationArtWidget { Kind = "cell", Bounds = new WidgetBounds(0, 0, bounds.Width, bounds.Height), Selected = selected, Disabled = disabled });
    return button;
   }

   void Submit(int kind, string value)
   {
    var c = Current();
    if (c == null || !CanEditPoster(kind, clientId)) return;
    var existing = kind switch { 0 => c.Faction, 1 => c.Color.ToString(), 2 => c.Team.ToString(), _ => c.SpawnPoint.ToString() };
    if (existing == value) return;
    notice = null;
    orderManager.IssueOrder(Order.Command($"{new[] { "faction", "color", "team", "spawn" }[kind]} {clientId} {value}"));
   }

   var panels = new ContainerWidget[4];
   for (var i = 0; i < panels.Length; i++)
   {
    var kind = i;
    var p = new ContainerWidget { Id = "CONFIG_PANEL_" + i, Bounds = layout.Panel(i) };
    surface.AddChild(p);
    panels[i] = p;
    p.AddChild(new LobbyConfigurationArtWidget { Kind = "panel", Bounds = new WidgetBounds(0, 0, p.Bounds.Width, p.Bounds.Height) });
    var inset = console ? 6 : 4;
    p.AddChild(new LobbyConfigurationArtWidget { Kind = "header", Bounds = new WidgetBounds(inset, inset, p.Bounds.Width - 2 * inset, title - inset) });
    var labelY = console ? inset : 3;
    Label(p, new WidgetBounds(2 * g, labelY, p.Bounds.Width - 4 * g, title - labelY),
     () => kind == 0 ? Message("country") : kind == 3 ? Message("spawn") : PosterText(kind == 1 ? "color" : "team"),
     title >= (console ? 37 : 46) ? "BigBold" : "SettingsBold", TextAlign.Left);
   }

   var available = factions.Where(f => f.Value.Selectable).Select(f => f.Key).ToArray();
   var customMod = modData.RuntimeMapOverlay?.ModeId != null;
   var ids = LobbyPosterPolicy.SelectionCountries(available, customMod);
   var randomIds = ids.Where(id => id == "random-allies" || id == "random-soviets" || id == "Random").ToArray();
   var regular = ids.Except(randomIds).ToArray();
   var countryColumns = layout.CountryColumnsFor(regular, customMod);
   var countryRows = (regular.Length + countryColumns - 1) / countryColumns;
   var hasRandom = randomIds.Length > 0;
   var contentHeight = layout.CountryGridHeight(countryRows, hasRandom) +
    (hasRandom ? layout.RandomRowHeight + (countryRows > 0 ? g : 0) : 0);
   var captionFonts = console ? new[] { "BigBold", "IosTouchLabel", "SettingsBold", "Bold", "Small", "TinyBold" }
    : new[] { "SettingsBold", "Bold", "Small", "TinyBold" };
   string CaptionFont(string text, int width, int height)
   {
    foreach (var key in captionFonts)
    {
     var size = Game.Renderer.Fonts[key].Measure(text);
     if (size.X <= width - 2 && size.Y <= height) return key;
    }
    return "TinyBold";
   }

   // Use one size for the stock grid, so shorter names do not dominate.
   // Mod labels still fit individually to accommodate custom translations.
   string countryFont = null;
   if (console && !customMod && regular.Length > 0)
   {
    var width = (layout.Body(0).Width + g) / countryColumns - g - 6;
    var height = (layout.CountryGridHeight(countryRows, hasRandom) + g) / countryRows - g;
    var labelHeight = Math.Clamp(height * 29 / 100, 15, 32);
    var names = regular.Select(id => FluentProvider.GetMessage(factions[id].Name)).ToArray();
    countryFont = captionFonts.Take(4).FirstOrDefault(key => names.All(name =>
    {
     var size = Game.Renderer.Fonts[key].Measure(name);
     return size.X <= width && size.Y <= labelHeight;
    }));
   }

   // Include the light spill in the scissor without moving the cards or their hit targets.
   var grid = layout.Body(0);
   var spill = Math.Min(7, g - 1);
   var countries = new ScrollPanelWidget(modData) {
    Id = "CONFIG_COUNTRIES", Bounds = new WidgetBounds(grid.X - spill, grid.Y - spill, grid.Width + 2 * spill, grid.Height + 2 * spill),
    Background = null, ScrollBar = ScrollBar.Hidden, ScrollbarWidth = 0, BorderWidth = 0, TopBottomSpacing = spill, ItemSpacing = 0,
    EnableContentDragging = true, EnableInertialScrolling = true
   };
   panels[0].AddChild(countries);
   var countryContent = new ContainerWidget { Bounds = new WidgetBounds(spill, 0, grid.Width, contentHeight) };
   countries.AddChild(countryContent);

   // Size the random choices as one row. On narrow screens keep the emblem
   // and wrap long names at word boundaries before resorting to ellipses.
   var randomNames = randomIds.Select(id => FluentProvider.GetMessage(factions[id].Name)).ToArray();
   var randomWidth = (grid.Width + g) / Math.Max(1, randomIds.Length) - g;
   var randomInset = Math.Clamp(layout.RandomRowHeight / 14, 3, 8);
   var randomHeight = layout.RandomRowHeight - 2 * randomInset;
   var randomSide = Math.Min(randomHeight, randomWidth / 4);
   var randomSpace = randomWidth - randomSide - 3 * randomInset;
   string RandomFont() => captionFonts.FirstOrDefault(key => randomNames.All(name =>
   {
    var size = Game.Renderer.Fonts[key].Measure(name);
    return size.X <= randomSpace - 2 && size.Y <= randomHeight;
   }));
   var randomFont = RandomFont();
   if (randomFont == null || (console && randomFont is "Bold" or "Small" or "TinyBold"))
   {
    var singleLine = randomNames;
    randomNames = randomNames.Select(name => name.Replace(' ', '\n')).ToArray();
    var wrapped = RandomFont();
    if (randomFont == null || (wrapped != null && Array.IndexOf(captionFonts, wrapped) < Array.IndexOf(captionFonts, randomFont)))
     randomFont = wrapped ?? "TinyBold";
    else
     randomNames = singleLine;
   }

   for (var i = 0; i < ids.Length; i++)
   {
    var country = ids[i];
    var randomIndex = Array.IndexOf(randomIds, country);
    var index = Array.IndexOf(regular, country);
    var f = factions[country];
    var bounds = layout.CountryCell(index, countryColumns, countryRows, randomIndex, randomIds.Length);
    var b = Button(countryContent, bounds, () => Current()?.Faction == country, () => !CanEditPoster(0, clientId), () => Submit(0, country));
    b.Id = "CONFIG_FACTION_" + country;
    var icon = LobbyPosterPolicy.SelectionFlag(country, modData.RuntimeMapOverlay?.ModeId, f.Icon);
    var caption = randomIndex >= 0 ? randomNames[randomIndex] : FluentProvider.GetMessage(f.Name);
    var inset = Math.Clamp(bounds.Height / 14, 3, 8);
    WidgetBounds emblem;
    WidgetBounds text;
    string font;
    if (randomIndex >= 0)
    {
     // Centre the emblem and localized name as a single horizontal group.
     var side = randomSide;
     font = randomFont;
     var labelWidth = Math.Min(randomSpace, Game.Renderer.Fonts[font].Measure(caption).X + 2);
     var left = (bounds.Width - side - inset - labelWidth) / 2;
     emblem = new WidgetBounds(left, (bounds.Height - side) / 2, side, side);
     text = new WidgetBounds(emblem.Right + inset, 0, labelWidth, bounds.Height);
    }
    else
    {
     var labelHeight = console ? Math.Clamp(bounds.Height * 29 / 100, 15, 32) : Math.Clamp(bounds.Height / 4, 15, 30);
     var textInset = console ? 3 : inset;
     text = new WidgetBounds(textInset, bounds.Height - labelHeight - inset, bounds.Width - 2 * textInset, labelHeight);
     font = countryFont ?? CaptionFont(caption, text.Width, labelHeight);
     emblem = new WidgetBounds(inset, inset, bounds.Width - 2 * inset, text.Y - inset - 1);
    }
    b.AddChild(new LobbyPosterFlagWidget { ResolveFlag = posterCountryFlags.Resolve, Flag = () => icon, Bounds = emblem });
    Label(b, text, () => caption, font).AlignIndividualLines = randomIndex >= 0;
   }

   bool ColorInvalid(Color color) => !CanEditPoster(1, clientId) || (colorManager is Traits.ColorPickerManagerInfo standard ?
    standard.IsInvalidColor(color, modData.DefaultTerrainInfo[map.TileSet].RestrictedPlayerColors
     .Concat(orderManager.LobbyInfo.Clients.Where(c => c.Index != clientId).Select(c => c.Color))
     .Concat(map.Players.Players.Values.Select(p => p.Color))) :
    orderManager.LobbyInfo.Clients.Any(c => c.Index != clientId && c.Color == color));
   var colors = colorManager.PresetColors.Take(9).ToArray();
   for (var i = 0; i < colors.Length; i++)
   {
    var color = colors[i];
    var b = new ColorSwatchButtonWidget(modData) {
     Id = "CONFIG_COLOR_" + i, Bounds = layout.Cell(1, i, 3, 3), SwatchColor = color,
     GetText = () => "", IsHighlighted = () => Current()?.Color == color, IsDisabled = () => ColorInvalid(color)
    };
    b.OnClick = () => {
     if (ColorInvalid(color)) return;
     Submit(1, color.ToString());
     if (clientId == orderManager.LocalClient?.Index) { Game.Settings.Player.Color = color; Game.Settings.Save(); }
    };
    panels[1].AddChild(b);
    Label(b, new WidgetBounds(0, 0, b.Bounds.Width, b.Bounds.Height), () => ColorInvalid(color) ? "×" : "", "SettingsBold");
   }

   int TeamChoices()
   {
    var seated = orderManager.LobbyInfo.Clients.Where(c => c.Slot != null && orderManager.LobbyInfo.Slots.ContainsKey(c.Slot)).ToArray();
    return LobbyConfigurationLayout.TeamChoiceCount(seated.Length, seated.Select(c => c.Team).DefaultIfEmpty(0).Max());
   }
   var teamButtons = new LobbyPosterButtonWidget[8];
   var teamChoices = TeamChoices();
   for (var i = 0; i < teamButtons.Length; i++)
   {
    var team = i + 1;
    var button = Button(panels[2], layout.TeamCell(i, teamChoices),
     () => Current()?.Team == team, () => !CanEditPoster(2, clientId), () => Submit(2, LobbyConfigurationLayout.ToggleTeam(Current()?.Team ?? 0, team).ToString()));
    button.Id="CONFIG_TEAM_"+team;
    button.IsVisible = () => team <= teamChoices;
    Label(button, new WidgetBounds(2, 0, button.Bounds.Width - 4, button.Bounds.Height), () => team.ToString(), "SettingsTitle");
    teamButtons[i] = button;
   }
   void RefreshTeams()
   {
    if (Ui.MouseFocusWidget != null) return;
    var count = TeamChoices();
    if (count == teamChoices) return;
    teamChoices = count;
    for (var i = 0; i < teamButtons.Length; i++)
    {
     var button = teamButtons[i];
     button.Bounds = layout.TeamCell(i, count);
     foreach (var child in button.Children)
      child.Bounds = new WidgetBounds(0, 0, button.Bounds.Width, button.Bounds.Height);
    }
   }

   var spawnPreview = new MapPreviewWidget
   {
    Id = "CONFIG_SPAWN_MAP",
    Bounds = layout.Body(3),
    Preview = () => map,
    CornerRadius = 8,
    SpawnOccupants = () => orderManager.LobbyInfo.Clients
     .Where(c => c.Slot != null && c.SpawnPoint > 0)
     .GroupBy(c => c.SpawnPoint).ToDictionary(group => group.Key, group => new SpawnOccupant(group.First())),
    DisabledSpawnPoints = () => orderManager.LobbyInfo.DisabledSpawnPoints,
    SpawnHitRadius = screen.LogicalPoints(30),
    HighlightedSpawn = () => Current()?.SpawnPoint ?? 0
   };
   spawnPreview.OnMouseDown = mi => {
    if (mi.Button != MouseButton.Left) return;
    var spawn = spawnPreview.SpawnAt(mi.Location);
    if (spawn > 0 && CanAssignPosterDeploymentSpawn(clientId, spawn)) Submit(3, spawn.ToString());
   };
   panels[3].AddChild(spawnPreview);

   if (canManageSlot)
   {
    bool ManageDisabled() => posterConfigurationDisabled() ||
     !orderManager.LobbyInfo.Slots.ContainsKey(key) || (Current() != null && !Current().IsBot);
    var closeSlot = Button(surface,layout.FooterAction(0), () => false, ManageDisabled, () => {
     if (ManageDisabled()) return;
     orderManager.IssueOrder(Order.Command("slot_close " + key));
     ClosePosterChoice();
    });
    closeSlot.Id = "CONFIG_SLOT_CLOSED";
    Label(closeSlot, new WidgetBounds(6, 0, closeSlot.Bounds.Width - 12, closeSlot.Bounds.Height), () => Message("close-slot"), "SettingsBold");

    var manage = new DropDownButtonWidget(modData) {
     Id = "CONFIG_SLOT_MANAGE", HideArrow = true, PreferPopupAbove = true, Background = "lobby-metal-control",
     Font = "SettingsBold", TextColor = Color.White, Bounds=layout.FooterAction(1)
    };
    manage.GetText = () => "";
    manage.IsDisabled = () => ManageDisabled() || !orderManager.LobbyInfo.Slots[key].AllowBots ||
     !orderManager.LobbyInfo.Clients.Any(c => c.IsAdmin) || !map.PlayerActorInfo.TraitInfos<IBotInfo>().Any();
    manage.OnClick = () => {
     if (!manage.IsDisabled() && orderManager.LobbyInfo.Slots.TryGetValue(key, out var slot))
      LobbyUtils.ShowSlotDropDown(manage, slot, Current(), orderManager, map, modData);
    };
    surface.AddChild(manage);
    manage.AddChild(new LobbyConfigurationArtWidget { Kind = "cell", Bounds = new WidgetBounds(0, 0, manage.Bounds.Width, manage.Bounds.Height), Disabled = manage.IsDisabled });
    Label(manage, new WidgetBounds(8, 0, manage.Bounds.Width - 16, manage.Bounds.Height),
     () => Message("difficulty") + "  " + (Current() == null ? PosterText("computer") : LobbyUtils.ResolveClientDisplayName(map, Current())) + "  ›", "SettingsBold");
   }
   var doneBounds = layout.FooterAction(2);
   if (!canManageSlot && !console)
   {
    var statusBounds = layout.FooterAction(0);
    statusBounds.Width = doneBounds.X - layout.Gap - statusBounds.X;
    surface.AddChild(new LobbyConfigurationArtWidget { Kind = "panel", Bounds = statusBounds });
    statusBounds.X += 3 * g;
    statusBounds.Width -= 6 * g;
    var status = new LabelWidget(modData) {
     Id = "CONFIG_SELECTION_STATUS", Bounds = statusBounds, Font = "SettingsBold", CenterVerticallyOnGlyphs = true,
     TextColor = Color.White, Align = TextAlign.Left, VAlign = TextVAlign.Middle,
     WordWrap = false
    };
    var separator = FluentProvider.CurrentLanguage.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? "：" : ": ";
    var statusFonts = new[] { "BigBold", "SettingsBold", "Bold", "Small", "TinyBold" };
    string previousStatus = null;
    status.GetText = () => {
     var c = Current();
     if (c == null) return "";
     var colorIndex = Array.IndexOf(colors, c.Color);
     var colorName = colorIndex >= 0 ? Message("color-" + colorIndex) : PosterText("random");
     var team = c.Team == 0 ? PosterText("no-team") : c.Team.ToString();
     var spawn = c.SpawnPoint == 0 ? PosterText("random") : ((char)('A' + c.SpawnPoint - 1)).ToString();
     var summary = PosterText("country") + separator + PosterCountry(c) + "    " + PosterText("color") + separator + colorName + "    " +
      PosterText("team") + separator + team + "    " + Message("spawn") + separator + spawn;
     if (previousStatus != summary)
     {
      previousStatus = summary;
      status.Font = statusFonts.FirstOrDefault(k => Game.Renderer.Fonts[k].Measure(summary).X <= status.Bounds.Width) ?? "TinyBold";
     }
     return summary;
    };
    IosResponsiveText.Configure(status, false);
    surface.AddChild(status);
   }
   var lastSelectedSpawn = Current()?.SpawnPoint ?? 0;
   var done = Button(surface, doneBounds, () => true, () => false, ClosePosterChoice);
   done.Id = "CONFIG_DONE";
   var doneFont = doneBounds.Height >= (console ? 50 : 70) ? "Title" : "SettingsTitle";
   var doneLabel = Label(done, new WidgetBounds(4, 0, doneBounds.Width - 8, doneBounds.Height), () => notice ?? Message("done"), doneFont);
   posterModal.Refresh = () => {
    RefreshTeams();
    var selectedSpawn = Current()?.SpawnPoint ?? 0;
    if (selectedSpawn != lastSelectedSpawn)
    {
     lastSelectedSpawn = selectedSpawn;
     if (selectedSpawn > 0)
      Game.Sound.PlayNotification(modRules, null, "Sounds", lobbyOptionChangedSound, null);
    }
    doneLabel.Font = notice == null ? doneFont : "Small";
   };

   var uid = map.Uid;
   posterChoiceValid = () => {
    if (!orderManager.LobbyInfo.Slots.ContainsKey(key)) return false;
    var occupant = orderManager.LobbyInfo.ClientInSlot(key);
    var nextId = occupant?.Index ?? -1;
    if (nextId != clientId)
    {
     // Orders arrive asynchronously. Rebind after a bot is added or replaced.
     if (!Game.IsHost || (occupant != null && !occupant.IsBot && occupant.Index != orderManager.LocalClient?.Index)) return false;
     ClosePosterChoice();
     OpenPosterDirectSeat(key, nextId);
    }
    else if (map.Uid != uid) { ClosePosterChoice(); OpenPosterDirectSeat(key, clientId); }
    else if (Platform.IsTouchFirst && Ui.MouseFocusWidget == null)
    {
     // A modal normally freezes room geometry. Rebind this same seat after a fold
     // or safe-area change so hit targets follow the newly displayed panels.
     var next = IosScreenMetrics.SnapshotFor(Game.Renderer.Resolution, forTouchControls: true);
     if (next.EffectiveSize != viewport || next.NativePointSize != screen.NativePointSize || next.SafeBounds != screen.SafeBounds)
     {
      ClosePosterChoice();
      UpdatePosterLobbyLayout();
      OpenPosterDirectSeat(key, clientId);
     }
    }
    return true;
   };
  }
  void OpenPosterChoice(int kind, int? target=null)
  {
   if(!CanEditPoster(kind,target)) return;
   ClosePosterChoice();
   var selected=target.HasValue?orderManager.LobbyInfo.ClientWithIndex(target.Value):orderManager.LocalClient;
   var clientId=selected.Index;
   var mapUid=map.Uid;
   bool StillValid()=>CanEditPoster(kind,clientId) && orderManager.LobbyInfo.ClientWithIndex(clientId)?.Slot==selected.Slot && map.Uid==mapUid;
   posterChoiceValid=StillValid;
   void Submit(string command)
   {
    if(StillValid()) orderManager.IssueOrder(Order.Command(command));
    ClosePosterChoice();
   }
   var l=posterLayout;var g=l.Gap;var modal=l.Modal;
   posterModal=new LobbyPosterModalWidget { Bounds=posterRoot.Bounds,Close=ClosePosterChoice };
   posterRoot.AddChild(posterModal);
   var surface=new LobbyPosterPanelWidget { Background=LobbyPosterArt.RoomPanel,Bounds=modal };
   posterModal.AddChild(surface);
   var header=Math.Max(40,l.Header.Height);
   AddPosterHeading(surface, new LabelWidget(modData) { Bounds=new WidgetBounds(g,g,modal.Width-header-2*g,header),Font=modal.Width>=500?"SettingsTitle":"SettingsBold",TextColor=Color.White,Align=TextAlign.Center,GetText=()=>PosterText(new[]{"country","color","team","spawn"}[kind]) });
   var close=PosterButton(surface,()=>"×",ClosePosterChoice);close.Bounds=new WidgetBounds(modal.Width-header-g,g,header,header);
   var scroll=new ScrollPanelWidget(modData) { Bounds=new WidgetBounds(g,header+2*g,modal.Width-2*g,modal.Height-header*2-4*g),Background="cc-mp-surface",ScrollBar=ScrollBar.Hidden,ScrollbarWidth=0,ItemSpacing=g,TopBottomSpacing=g,EnableContentDragging=true };
   scroll.Layout=new GridLayout(scroll);surface.AddChild(scroll);
   var cancel=PosterButton(surface,()=>PosterText("cancel"),ClosePosterChoice);cancel.Bounds=new WidgetBounds(modal.Width/4,modal.Height-header-g,modal.Width/2,header);
   var cellWidth=(scroll.Bounds.Width-4*g)/3;
   var rows=kind==0?4:3;
   var cellHeight=Math.Max(48,Math.Min(l.ChoiceHeight,(scroll.Bounds.Height-(rows+1)*g)/rows));
   void Choice(Func<string> text,bool current,Func<bool> invalid,Action select,(string,string)? icon=null,Color? color=null)
   {
    var button=PosterButton(null,text,()=> { if(StillValid() && !invalid()) select(); else ClosePosterChoice(); });
    button.Font=cellWidth>=130?"SettingsBold":"Bold";
    button.IsHighlighted=()=>current;
    button.IsDisabled=()=>!StillValid() || invalid();
    button.Bounds=new WidgetBounds(0,0,cellWidth,cellHeight);
    if(icon.HasValue)
    {
     var img=new LobbyPosterFlagWidget { ResolveFlag=posterCountryFlags.Resolve,Flag=()=>icon.Value,Bounds=new WidgetBounds(g*2,g,cellWidth-4*g,Math.Max(1,cellHeight*3/5-g)) };
     button.AddChild(img);
     var textGetter=button.GetText;button.GetText=()=>"";
     button.AddChild(new LabelWidget(modData) { Font=button.Font,TextColor=Color.White,Align=TextAlign.Center,Bounds=new WidgetBounds(g,cellHeight*3/5,cellWidth-2*g,cellHeight*2/5),GetText=()=> (current?"✓ ":"")+textGetter() });
    }
    if(color.HasValue)
    {
     var swatch=new LobbyPosterSwatchWidget { Color=color.Value,Bounds=new WidgetBounds(g*2,g*2,cellWidth-4*g,cellHeight-4*g) };
     button.AddChild(swatch);
    }
    if(!icon.HasValue && !color.HasValue && current) button.GetText=()=>"✓ "+text();
    button.AddChild(new LobbyPosterChoiceOverlayWidget { Bounds=new WidgetBounds(0,0,cellWidth,cellHeight),Selected=current,Disabled=()=>!StillValid() || invalid() });
    scroll.AddChild(button);
   }
   if(kind==0)
   {
    var ids=LobbyPosterPolicy.SelectionCountries(factions.Where(f=>f.Value.Selectable).Select(f=>f.Key),modData.RuntimeMapOverlay?.ModeId!=null);
    foreach(var id in ids)
    {
     var country=id;var f=factions[id];var mode=modData.RuntimeMapOverlay?.ModeId;
     Choice(()=>FluentProvider.GetMessage(f.Name),selected.Faction==id,()=>!factions.ContainsKey(country),()=>Submit($"faction {clientId} {country}"),
      LobbyPosterPolicy.Flag(id,mode,f.Icon));
    }
   }
   else if(kind==1)
   {
    foreach(var value in colorManager.PresetColors.Take(9))
    {
     var color=value;
     bool Invalid()
     {
      var blockers=modData.DefaultTerrainInfo[map.TileSet].RestrictedPlayerColors.Concat(orderManager.LobbyInfo.Clients.Where(c=>c.Index!=clientId).Select(c=>c.Color)).Concat(map.Players.Players.Values.Select(p=>p.Color));
      return colorManager is Traits.ColorPickerManagerInfo standard ? standard.IsInvalidColor(color,blockers) : blockers.Contains(color);
     }
     Choice(()=>"",selected.Color==color,Invalid,()=>Submit($"color {clientId} {color}"),color:color);
    }
   }
   else if(kind==2)
   {
    for(var i=0;i<=map.PlayerCount;i++)
    {
     var team=i;
     Choice(()=>team==0?PosterText("no-team"):team.ToString(),selected.Team==team,()=>false,()=>Submit($"team {clientId} {team}"));
    }
   }
   else
   {
    for(var i=0;i<=map.SpawnPoints.Length;i++)
    {
     var spawn=i;
     bool Invalid()=>spawn!=0 && (orderManager.LobbyInfo.DisabledSpawnPoints.Contains(spawn) || orderManager.LobbyInfo.Clients.Any(c=>c.Index!=clientId && c.Slot!=null && c.SpawnPoint==spawn));
     Choice(()=>spawn==0?PosterText("random"):((char)('A'+spawn-1)).ToString(),selected.SpawnPoint==spawn,Invalid,()=>Submit($"spawn {clientId} {spawn}"));
    }
   }
  }
 }
 public sealed class LobbyPosterSwatchWidget : Widget
 {
  public Color Color;
  public Func<Color> GetColor;
  public override void Draw()=>WidgetUtils.FillRectWithColor(RenderBounds,GetColor?.Invoke()??Color);
  public override Widget Clone()=>new LobbyPosterSwatchWidget { Color=Color,Bounds=Bounds };
 }
}
