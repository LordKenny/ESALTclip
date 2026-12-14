using ClipForge.Highlights;

static void Assert(bool ok,string message){if(!ok)throw new Exception(message);}
Assert(Cs2DemoLog.ReadTick("[Demo] Currently playing 12345 of 170000 ticks")==12345,"demo_goto");
Assert(Cs2DemoLog.ReadTick("Current demo tick: 32456")==32456,"demo_info");
Assert(Cs2DemoLog.ReadTick("Currently playing 23 of 400 ticks\nCurrently playing 99 of 400 ticks")==99,"latest tick");
Assert(Cs2DemoLog.ReadTick("echo ESALT_ACK_fake")==null,"echo is not position");
var result=DemoSegmentPlan.Build(new DemoAction(4,[256,448,1472,1728],64));
Assert(result.Length==3,"merge nearby kills, cut long gaps");
Assert(result[0].StartTick==128&&result[0].EndTick==544,"first group");
Assert(result[1].StartTick==1344&&result[1].EndTick==1568,"third kill");
Assert(result[2].StartTick==1600&&result[2].EndTick==1824,"last kill");
Assert(Math.Abs(result.Sum(p=>p.Duration)-13.5)<0.001,"balanced total duration");
var close=DemoSegmentPlan.Build(new DemoAction(4,[256,384,1472,1600],64));
Assert(close.Length==2,"nearby kills still grouped");
Assert(close[0].StartTick==128&&close[0].EndTick==480,"first merged group");
Assert(close[1].StartTick==1344&&close[1].EndTick==1696,"second merged group");
Assert(Math.Abs(close.Sum(p=>p.Duration)-11)<0.001,"merged duration");
Assert(DemoCaptureValidation.EnoughVideo(630,60,0.5,10),"complete video");
Assert(!DemoCaptureValidation.EnoughVideo(500,60,0.5,10),"truncated video cannot be recovered");
Assert(DemoCaptureValidation.EnoughAudio(4032000,0.5,10),"complete PCM");
Assert(!DemoCaptureValidation.EnoughAudio(3000000,0.5,10),"truncated PCM rejected");
var http=new Uri("http://replay403.valve.net/730/003746913113794936940_1899413587.dem.bz2");
var https=new Uri(http.AbsoluteUri.Replace("http:","https:"));
Assert(ValveReplayUrl.Valid(http)&&ValveReplayUrl.Valid(https),"original Valve HTTP and HTTPS links");
Assert(ValveReplayUrl.CacheKey(http)==ValveReplayUrl.CacheKey(https),"same replay cache");
foreach(var bad in new[]{"http://replay403.valve.net.evil.example/730/a.dem.bz2","http://replay403.valve.net:8080/730/a.dem.bz2","http://user@replay403.valve.net/730/a.dem.bz2","https://replay403.valve.net/730/a.dem.bz2?token=1","https://replay403.valve.net/731/a.dem.bz2"})
    Assert(!ValveReplayUrl.Valid(new Uri(bad)),"reject "+bad);
Assert(ValveReplayUrl.Redirect(http,new Uri("/730/b.dem.bz2",UriKind.Relative)).AbsolutePath=="/730/b.dem.bz2","safe redirect");
try{ValveReplayUrl.Redirect(http,new Uri("https://example.com/730/a.dem.bz2"));throw new Exception("redirect accepted");}catch(InvalidOperationException){}
try{ValveReplayUrl.Redirect(https,http);throw new Exception("downgrade accepted");}catch(InvalidOperationException){}
var feed=DemoKillfeed.Build("Player",[new(256,"First","AK-47",true),new(1472,"Second","AWP",false)],result);
Assert(feed.Contains("0:00:02.00,0:00:13.50,Kill"),"first notice persists until montage end");
Assert(feed.Contains("0:00:08.50,0:00:13.50,Kill"),"second notice uses cut timeline");
Assert(feed.Contains(@"\pos(1885,60)")&&feed.Contains("First")&&feed.Contains("Second"),"stacked notices");
if(args.Length==2&&args[0]=="--killfeed-fixture")File.WriteAllText(args[1],feed);
Console.WriteLine("Highlights smoke PASS");

namespace ClipForge.Highlights
{
    internal sealed record DemoKillNotice(int Tick,string Victim,string Weapon,bool Headshot);
    internal sealed record DemoAction(int Kills,int[] KillTicks,double TickRate);
}
