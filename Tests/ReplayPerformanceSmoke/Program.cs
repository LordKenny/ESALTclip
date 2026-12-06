using ClipForge.Capture;
using System.Diagnostics;
static void Check(bool ok,string s){if(!ok)throw new Exception(s);Console.WriteLine("PASS "+s);}
static void OldMulti(float[][] tracks,byte[] output,float game,float mic)
{
    for(int frame=0;frame<tracks[0].Length/2;frame++)
        for(int track=0;track<4;track++)
            for(int side=0;side<2;side++)
            {
                float value=tracks[track][frame*2+side]*(track==3?mic:game);
                short sample=(short)(Math.Clamp(value,-.98f,.98f)*32767f);
                int index=(frame*8+track*2+side)*2;
                output[index]=(byte)(sample&255);output[index+1]=(byte)(sample>>8);
            }
}
var random=new Random(42);
float[][] tracks=Enumerable.Range(0,4).Select(_=>Enumerable.Range(0,1920).Select(_=>(float)(random.NextDouble()*4-2)).ToArray()).ToArray();
byte[] expected=new byte[15360],actual=new byte[15360];
foreach(float game in new[]{0f,.15f,.5f,1f})
foreach(float mic in new[]{0f,.37f,1f})
{
    OldMulti(tracks,expected,game,mic);
    ReplayPcm.PackMulti(tracks,actual,game,mic);
    Check(expected.SequenceEqual(actual),$"8 channel PCM bit identical: game={game} mic={mic}");
}
Array.Clear(tracks[0]);Array.Clear(tracks[3]);
OldMulti(tracks,expected,1,.5f);ReplayPcm.PackMulti(tracks,actual,1,.5f);
Check(expected.SequenceEqual(actual),"silent channels and clipping preserved");
byte[] stereo=new byte[3840],reference=new byte[3840];
for(int i=0;i<1920;i++){short value=(short)(Math.Clamp(tracks[1][i],-.98f,.98f)*32767f);reference[i*2]=(byte)(value&255);reference[i*2+1]=(byte)(value>>8);}
ReplayPcm.PackStereo(tracks[1],stereo);
Check(stereo.SequenceEqual(reference),"stereo PCM bit identical");
var block=new FfmpegProgressBlock();
Check(block.Push("frame=60")==null&&block.Push("fps=30")==null&&block.Push("speed=1x")==null,"no per-field disk write");
Check(block.Push("progress=continue")=="Progress: frame=60; fps=30; speed=1x","combined diagnostic fields");
Check(block.Push("progress=end")==null,"previous progress not repeated");
block.Push("dup_frames=3");block.Push("drop_frames=1");
Check(block.Push("progress=end")=="Progress: dup_frames=3; drop_frames=1","drop and duplicate diagnostics retained");
// Report microbenchmark only; no timing-sensitive CI assertion.
for(int i=0;i<1000;i++){OldMulti(tracks,expected,.7f,.5f);ReplayPcm.PackMulti(tracks,actual,.7f,.5f);}
var watch=Stopwatch.StartNew();
for(int i=0;i<20000;i++)OldMulti(tracks,expected,.7f,.5f);
double old=watch.Elapsed.TotalMilliseconds;watch.Restart();
for(int i=0;i<20000;i++)ReplayPcm.PackMulti(tracks,actual,.7f,.5f);
Console.WriteLine($"PCM synthetic benchmark old={old:F1}ms new={watch.Elapsed.TotalMilliseconds:F1}ms (not capture FPS)");
