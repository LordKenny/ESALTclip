using ClipForge.Highlights;

static void Assert(bool ok,string message){if(!ok)throw new Exception(message);}
Assert(Cs2DemoLog.ReadTick("[Demo] Currently playing 12345 of 170000 ticks")==12345,"demo_goto");
Assert(Cs2DemoLog.ReadTick("Current demo tick: 32456")==32456,"demo_info");
Assert(Cs2DemoLog.ReadTick("Currently playing 23 of 400 ticks\nCurrently playing 99 of 400 ticks")==99,"latest tick");
Assert(Cs2DemoLog.ReadTick("echo ESALT_ACK_fake")==null,"echo is not position");
var result=DemoSegmentPlan.Build(new DemoAction(4,[256,448,1472,1728],64));
Assert(result.Length==2,"long gaps cut");
Assert(result[0].StartTick==64&&result[0].EndTick==576,"first group");
Assert(result[1].StartTick==1280&&result[1].EndTick==1856,"second group");
Assert(Math.Abs(result.Sum(p=>p.Duration)-17)<0.001,"total duration");
Assert(DemoCaptureValidation.EnoughVideo(630,60,0.5,10),"complete video");
Assert(!DemoCaptureValidation.EnoughVideo(500,60,0.5,10),"truncated video cannot be recovered");
Assert(DemoCaptureValidation.EnoughAudio(4032000,0.5,10),"complete PCM");
Assert(!DemoCaptureValidation.EnoughAudio(3000000,0.5,10),"truncated PCM rejected");
Console.WriteLine("Highlights smoke PASS");

namespace ClipForge.Highlights
{
    internal sealed record DemoAction(int Kills,int[] KillTicks,double TickRate);
}
