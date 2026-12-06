using ClipForge.Helpers;
using System.Diagnostics;
using System.Security.Cryptography;

static void Check(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS "+message);}
Check(ClipCompressor.TargetVideoKbps(10,60,96)==1184,"Target size budget");
bool small=false;try{ClipCompressor.TargetVideoKbps(10,10000,96);}catch(InvalidOperationException){small=true;}
Check(small,"Reject impossible target");
string dir=Path.Combine(Path.GetTempPath(),"esalt-compression-test-"+Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(dir);
using var timeout=new CancellationTokenSource(TimeSpan.FromMinutes(3));
try
{
    string source=Path.Combine(dir,"source.mp4"),dest=Path.Combine(dir,"compressed.mp4"),target=Path.Combine(dir,"target.mp4");
    var info=new ProcessStartInfo("ffmpeg"){UseShellExecute=false,RedirectStandardError=true,CreateNoWindow=true};
    foreach(string a in new[]{"-v","error","-f","lavfi","-i","testsrc2=size=1280x720:rate=60","-f","lavfi","-i","sine=frequency=440:sample_rate=48000","-t","4","-c:v","libx264","-threads:v","2","-preset","ultrafast","-crf","12","-c:a","aac","-b:a","192k",source})info.ArgumentList.Add(a);
    using(var p=Process.Start(info)!)
    {
        var err=p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync(timeout.Token);
        if(p.ExitCode!=0)throw new Exception(await err);
    }
    string hash=Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(source)));
    var original=await ClipCompressor.ProbeAsync("ffprobe",source,timeout.Token);
    Check(original.HasAudio&&original.Height==720,"Input video and audio");
    var result=await ClipCompressor.CompressAsync("ffmpeg","ffprobe",source,dest,new("small",480,30),null,timeout.Token);
    var output=await ClipCompressor.ProbeAsync("ffprobe",dest,timeout.Token);
    Check(result.After<result.Before,"Real compression reduces size on fixture");
    Check(output.HasAudio&&output.Height==480&&output.Fps<=30.01,"Audio, size and FPS preserved as configured");
    Check(Math.Abs(output.Seconds-original.Seconds)<.2,"Duration preserved");
    var two=await ClipCompressor.CompressAsync("ffmpeg","ffprobe",source,target,new("10",720,0),null,timeout.Token);
    Check(two.After>0&&two.After<=10000000,"Two-pass target fixture");
    bool refused=false;
    try{await ClipCompressor.CompressAsync("ffmpeg","ffprobe",source,dest,new("balanced",0,0),null,timeout.Token);}catch(IOException){refused=true;}
    Check(refused,"No overwrite");
    using var cancelled=new CancellationTokenSource();cancelled.Cancel();
    string abort=Path.Combine(dir,"cancel.mp4");
    bool aborted=false;
    try{await ClipCompressor.CompressAsync("ffmpeg","ffprobe",source,abort,new("balanced",0,0),null,cancelled.Token);}catch(OperationCanceledException){aborted=true;}
    Check(aborted&&!File.Exists(abort),"Cancelled job publishes nothing");
    Check(hash==Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(source))),"Original unchanged");
    Check(!Directory.EnumerateDirectories(dir,".esalt-compress-*").Any(),"Temporary directories removed");
}
finally{Directory.Delete(dir,true);}
