using System;
using System.Globalization;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
namespace OpenRA.Network
{
 public sealed class ReconnectClientTicket
 {
  public int PlayerId {get;set;} public string Token {get;set;} public string Epoch {get;set;}
  public string Core {get;set;} public string Map {get;set;} public int GraceSeconds {get;set;}
 }
 public sealed class ReconnectClientState
 {
  public ReconnectClientTicket Ticket {get;private set;}
  public bool IsCatchingUp {get;private set;}
  public int CatchupSeconds {get;private set;} = 120;
  public int CatchupTargetFrame {get;private set;}
  public bool ProofSent {get;private set;}
  public int BarrierFrame {get;private set;}
  public int BarrierHash {get;private set;}
  public int ActivationFrame {get;private set;}
  public bool Activated {get;private set;}
  static bool Token(string s)=>s!=null&&s.Length==64&&s.All(Uri.IsHexDigit);
  static bool Text(string s,int max)=>!string.IsNullOrWhiteSpace(s)&&s.Length<=max&&!s.Any(char.IsControl);
  static bool Parse(string json,Func<JsonElement,bool> action)
  {
   if(json==null||json.Length>4096)return false;
   try{using var d=JsonDocument.Parse(json);return d.RootElement.ValueKind==JsonValueKind.Object&&action(d.RootElement);}
   catch(Exception e) when(e is JsonException||e is InvalidOperationException||e is FormatException||e is KeyNotFoundException){return false;}
  }
  public bool AcceptTicket(string json,string expectedCore)=>Parse(json,e=>{
   var id=e.GetProperty("playerId").GetInt32();var token=e.GetProperty("token").GetString();var epoch=e.GetProperty("epoch").GetString();var core=e.GetProperty("core").GetString();var map=e.GetProperty("map").GetString();var grace=e.GetProperty("graceSeconds").GetInt32();
   if(id<1||!Token(token)||!Text(epoch,128)||!Text(core,192)||core!=expectedCore||!Text(map,128)||grace<1||grace>600)return false;
   Ticket=new ReconnectClientTicket{PlayerId=id,Token=token,Epoch=epoch,Core=core,Map=map,GraceSeconds=grace};return true;});
  public bool AcceptSavedTicket(ReconnectClientTicket candidate)
  {
   if(candidate==null||candidate.PlayerId<1||!Token(candidate.Token)||!Text(candidate.Epoch,128)||!Text(candidate.Core,192)||!Text(candidate.Map,128)||candidate.GraceSeconds<1||candidate.GraceSeconds>600)return false;
   Ticket=new ReconnectClientTicket{PlayerId=candidate.PlayerId,Token=candidate.Token,Epoch=candidate.Epoch,Core=candidate.Core,Map=candidate.Map,GraceSeconds=candidate.GraceSeconds};
   return true;
  }
  public bool Begin(string json)=>Parse(json,e=>{
   if(Ticket==null||IsCatchingUp||e.GetProperty("playerId").GetInt32()!=Ticket.PlayerId||e.GetProperty("epoch").GetString()!=Ticket.Epoch)return false;
   var catchup=e.TryGetProperty("catchupSeconds",out var limit)?limit.GetInt32():120;
   var target=e.TryGetProperty("frame",out var targetFrame)?targetFrame.GetInt32():0;
   if(catchup<1||catchup>600||target<0)return false;CatchupSeconds=catchup;CatchupTargetFrame=target;
   IsCatchingUp=true;Activated=false;ProofSent=false;BarrierFrame=0;ActivationFrame=0;return true;});
  public bool Barrier(string json)=>Parse(json,e=>{
   var frame=e.GetProperty("frame").GetInt32();var hash=e.GetProperty("hash").GetInt32();
   if(!IsCatchingUp||ProofSent||BarrierFrame!=0||frame<1)return false;BarrierFrame=frame;BarrierHash=hash;return true;});
  public bool TryProof(int frame,int hash,out string proof)
  {
   proof=null;if(!IsCatchingUp||ProofSent||BarrierFrame==0||frame!=BarrierFrame||hash!=BarrierHash)return false;
   ProofSent=true;proof=frame.ToString(CultureInfo.InvariantCulture)+" "+hash.ToString(CultureInfo.InvariantCulture);return true;
  }
  public bool Activate(string json)=>Parse(json,e=>{
   var frame=e.GetProperty("frame").GetInt32();var token=e.GetProperty("token").GetString();
   if(!IsCatchingUp||!ProofSent||Activated||frame<=BarrierFrame||!Token(token))return false;
   ActivationFrame=frame;Activated=true;Ticket.Token=token;return true;});
  public bool CanSend(int frame)=>!IsCatchingUp||Activated&&frame>=ActivationFrame;
  public void ForgetTicket(){Ticket=null;}
  public void Finish(){if(Activated)IsCatchingUp=false;}
 }
}
