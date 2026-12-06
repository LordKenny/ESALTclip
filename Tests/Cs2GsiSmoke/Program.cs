using ClipForge.Helpers;
using System.Net;
using System.Text;
using System.Text.Json;

static void Check(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS "+message);}
string token=new string('a',64);
byte[] Payload(string side="CT",string mode="competitive",string phase="live",string map="de_mirage",string? key=null,string observed="123",int ct=3,int t=0,int app=730)
    =>JsonSerializer.SerializeToUtf8Bytes(new{auth=new{token=key??token},provider=new{appid=app,steamid="123"},map=new{name=map,mode,phase,team_ct=new{score=ct},team_t=new{score=t}},player=new{team=side,steamid=observed}});
Check(Cs2MatchState.TryParse(Payload(),token,out var text)&&text=="Compétitif / Premier · Mirage (3 - 0)","Own CT score first");
Check(Cs2MatchState.TryParse(Payload(side:"T",ct:0,t:3),token,out text)&&text!.EndsWith("(3 - 0)"),"Own T score first");
Check(Cs2MatchState.TryParse(Payload(observed:"456"),token,out text)&&text!.EndsWith("(CT 3 - 0 T)"),"Spectating does not use another player's team");
Check(Cs2MatchState.TryParse(Payload(mode:"premier"),token,out text)&&text!.StartsWith("Premier ·"),"Explicit Premier mode");
Check(Cs2MatchState.TryParse(Payload(mode:"scrimcomp2v2"),token,out text)&&text!.StartsWith("Wingman ·"),"Wingman");
Check(Cs2MatchState.TryParse(Payload(phase:"warmup"),token,out text)&&text!.EndsWith("Échauffement")&&!text.Contains("3 - 0"),"Warmup");
Check(Cs2MatchState.TryParse(Payload(phase:"gameover",ct:13,t:9),token,out text)&&text!.EndsWith("Victoire"),"Win");
Check(Cs2MatchState.TryParse(Payload(phase:"gameover",ct:9,t:13),token,out text)&&text!.EndsWith("Défaite"),"Loss");
Check(Cs2MatchState.TryParse(Payload(phase:"gameover",ct:12,t:12),token,out text)&&text!.EndsWith("Égalité"),"Draw");
Check(Cs2MatchState.TryParse(Payload(mode:"deathmatch"),token,out text)&&!text!.Contains("3 - 0"),"No fictitious round score for deathmatch");
Check(Cs2MatchState.TryParse(Payload(map:"de_dust2"),token,out text)&&text!.Contains("Dust2"),"Map change");
byte[] menu=JsonSerializer.SerializeToUtf8Bytes(new{auth=new{token},provider=new{appid=730}});
Check(Cs2MatchState.TryParse(menu,token,out text)&&text is null,"Menu clears state");
Check(!Cs2MatchState.TryParse(Payload(key:new string('b',64)),token,out _),"Reject wrong token");
Check(!Cs2MatchState.TryParse(Payload(app:440),token,out _),"Reject wrong app");
Check(!Cs2MatchState.TryParse(Encoding.UTF8.GetBytes("{"),token,out _),"Reject malformed JSON");
using var receiver=new Cs2GsiReceiver();
Check(receiver.Start(token),"Loopback receiver starts");
using var http=new HttpClient{Timeout=TimeSpan.FromSeconds(5)};
async Task<HttpStatusCode> Post(byte[] payload)
{
    using var content=new ByteArrayContent(payload);
    content.Headers.ContentType=new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
    using var response=await http.PostAsync($"http://127.0.0.1:{Cs2GsiReceiver.Port}/esalt/cs2",content);
    return response.StatusCode;
}
Check(await Post(Payload())==HttpStatusCode.OK&&receiver.Current!.EndsWith("(3 - 0)"),"Real HTTP JSON updates snapshot");
Check(await Post(Payload(key:new string('b',64)))==HttpStatusCode.Forbidden&&receiver.Current!.EndsWith("(3 - 0)"),"Unauthorized HTTP leaves snapshot unchanged");
Check(await Post(menu)==HttpStatusCode.OK&&receiver.Current is null,"Menu clears HTTP snapshot");
receiver.Stop();
Check(!receiver.Running&&receiver.Current is null,"Stop clears receiver");
