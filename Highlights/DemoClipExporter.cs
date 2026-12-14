using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using ClipForge.Audio;
using ClipForge.Capture;
using ClipForge.Helpers;

namespace ClipForge.Highlights;

// External WGC video capture of the CS2 HWND, process-only WASAPI audio.
// No desktop fallback, game injection, global input hook or microphone.
internal static class DemoClipExporter
{
    [DllImport("user32.dll")]private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]private static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    internal static bool IsForeground(int pid)
    {
        GetWindowThreadProcessId(GetForegroundWindow(),out uint actual);
        return actual==(uint)pid;
    }
    internal static double Duration(DemoAction action)
    {
        if(!double.IsFinite(action.StartSeconds)||!double.IsFinite(action.EndSeconds)||
           action.StartSeconds<0||action.EndSeconds<action.StartSeconds)
            throw new InvalidOperationException("Temps de démo invalide.");
        return Math.Clamp(action.EndSeconds-Math.Max(0,action.StartSeconds-5)+3,3,180);
    }
    internal static Process Game()
    {
        var all=Process.GetProcessesByName("cs2");
        Process? selected=null;
        try
        {
            foreach(var p in all)
                if(!p.HasExited&&p.MainWindowHandle!=IntPtr.Zero)
                {
                    if(selected is not null)throw new InvalidOperationException("Plusieurs fenêtres CS2 : ferme les autres instances.");
                    selected=p;
                }
            if(selected is null)throw new InvalidOperationException("Fenêtre CS2 introuvable.");
            return Process.GetProcessById(selected.Id);
        }
        finally{foreach(var p in all)p.Dispose();}
    }

    private static async Task PumpAudioAsync(Stream stream,ProcessAudioTrack audio,CancellationToken token,Action<int> onBytes)
    {
        float[] samples=new float[960*2]; // 20ms stereo at 48kHz
        byte[] bytes=new byte[samples.Length*sizeof(float)];
        var elapsed=Stopwatch.StartNew();
        long chunk=0;
        try
        {
            while(!token.IsCancellationRequested)
            {
                if(!audio.IsConnected)throw new InvalidOperationException("Capture audio CS2 interrompue.");
                audio.Read(samples);
                Buffer.BlockCopy(samples,0,bytes,0,bytes.Length);
                await stream.WriteAsync(bytes,token).ConfigureAwait(false);
                onBytes(bytes.Length);
                chunk++;
                var wait=TimeSpan.FromMilliseconds(chunk*20)-elapsed.Elapsed;
                if(wait>TimeSpan.Zero)await Task.Delay(wait,token).ConfigureAwait(false);
                else if(wait<TimeSpan.FromSeconds(-2))throw new TimeoutException("L'écriture audio ne suit pas le rythme.");
            }
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested){}
    }

    internal static async Task VerifyAsync(string file,double expected,CancellationToken token)
    {
        var psi=new ProcessStartInfo(FFmpegLocator.Find("ffprobe.exe")){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var arg in new[]{"-v","error","-show_entries","format=duration:stream=codec_type,width,height","-of","json",file})psi.ArgumentList.Add(arg);
        using var p=Process.Start(psi)??throw new InvalidOperationException("ffprobe indisponible.");
        var stdout=BoundedToolOutput.ReadAsync(p.StandardOutput,16384,keepTail:false);
        var stderr=BoundedToolOutput.ReadAsync(p.StandardError,4096,keepTail:true);
        try{await p.WaitForExitAsync(token).WaitAsync(TimeSpan.FromSeconds(15));}
        catch{if(!p.HasExited)p.Kill(true);await p.WaitForExitAsync();await Task.WhenAll(stdout,stderr);throw;}
        var data=(await stdout).Text;await stderr;
        if(p.ExitCode!=0)throw new InvalidOperationException("Le MP4 n'a pas passé la validation.");
        using var json=JsonDocument.Parse(data);
        var streams=json.RootElement.GetProperty("streams").EnumerateArray().ToArray();
        if(!streams.Any(x=>x.GetProperty("codec_type").GetString()=="audio")||!streams.Any(x=>x.GetProperty("codec_type").GetString()=="video"))
            throw new InvalidOperationException("Piste vidéo ou audio manquante.");
        string? text=json.RootElement.GetProperty("format").GetProperty("duration").GetString();
        if(!double.TryParse(text,NumberStyles.Float,CultureInfo.InvariantCulture,out double actual)||Math.Abs(actual-expected)>1.5)
            throw new InvalidOperationException("Durée MP4 inattendue.");
    }

    internal static async Task<DemoCapturedPart> RecordAsync(DemoSegment segment,string stem,Cs2DemoControl control,bool compatibility,Action<string> status,CancellationToken token)
    {
        if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,20348))throw new PlatformNotSupportedException("Audio par processus : Windows build 20348 ou plus récent requis.");
        using var game=Game();
        int pid=game.Id;
        var target=new CaptureTarget("window:cs2","Fenêtre CS2",false,"cs2",game.MainWindowHandle,CaptureCursor:false);
        double duration=segment.Duration;
        int fps=60;
        status(compatibility?"Nouvelle tentative avec conversion vidéo CPU…":"Vérification de l'encodeur et de la fenêtre CS2…");
        // On retry, keep WGC scoped to this window but avoid the direct hardware-frame path.
        var profile=await VideoEncoder.SelectAsync(compatibility?"cpu":"auto",fps,"native",23,replay:false,target:target);
        token.ThrowIfCancellationRequested();
        fps=profile.EffectiveFps(fps);
        var audio=new ProcessAudioTrack("cs2",()=>game.HasExited?0:pid);
        using var audioCts=CancellationTokenSource.CreateLinkedTokenSource(token);
        var audioTask=Task.Run(()=>audio.RunAsync(audioCts.Token));
        string video=stem+".ts";
        string pcm=stem+".f32";
        bool success=false;
        try
        {
            var wait=Stopwatch.StartNew();
            while(!audio.IsConnected)
            {
                token.ThrowIfCancellationRequested();
                if(game.HasExited||audioTask.IsCompleted||wait.Elapsed>TimeSpan.FromSeconds(8))
                    throw new InvalidOperationException("Impossible de connecter l'audio CS2.");
                await Task.Delay(100,token);
            }
            if(game.HasExited)throw new InvalidOperationException("CS2 fermé.");
            control.RequireForeground();
            var psi=new ProcessStartInfo(FFmpegLocator.Find("ffmpeg.exe"))
            {
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardError=true,RedirectStandardOutput=true
            };
            // No audio input pipe. TS is written incrementally and can be
            // inspected even if a native FFmpeg component crashes on shutdown.
            var args=new List<string>{"-hide_banner","-loglevel","error","-n","-progress","pipe:1","-stats_period","0.1"};
            args.AddRange(target.VideoMappingArguments(fps,profile.Filter));
            args.AddRange(profile.Arguments(fps,23,false,target));
            args.AddRange(["-an","-g",(fps*2).ToString(CultureInfo.InvariantCulture),
                "-t",(duration+8).ToString("0.000",CultureInfo.InvariantCulture),
                "-muxdelay","0","-muxpreload","0","-flush_packets","1","-f","mpegts",video]);
            foreach(var arg in args)psi.ArgumentList.Add(arg);
            audio.ClearBuffer();
            CaptureDiagnostics.Command("Highlights video-only FFmpeg",psi);
            await using var audioFile=new FileStream(pcm,FileMode.CreateNew,FileAccess.Write,FileShare.Read,65536,true);
            using var process=Process.Start(psi)??throw new DemoVideoCaptureException("FFmpeg n'a pas démarré.");
            var errors=BoundedToolOutput.ReadAsync(process.StandardError,8192,keepTail:true);
            using var pumpCts=CancellationTokenSource.CreateLinkedTokenSource(token);
            long audioBytes=0;
            var pump=PumpAudioAsync(audioFile,audio,pumpCts.Token,n=>Interlocked.Add(ref audioBytes,n));
            var exited=process.WaitForExitAsync();
            long progressUs=0;
            int encodedFrames=0;
            var progressTask=Task.Run(async()=>
            {
                while(await process.StandardOutput.ReadLineAsync() is { } line)
                {
                    if(line.StartsWith("out_time_us=",StringComparison.Ordinal)&&long.TryParse(line.AsSpan(12),out long us))
                        Interlocked.Exchange(ref progressUs,Math.Max(0,us));
                    if(line.StartsWith("frame=",StringComparison.Ordinal)&&int.TryParse(line.AsSpan(6),out int frame))
                        Volatile.Write(ref encodedFrames,frame);
                }
            });
            double videoStart=0,audioStart=0;
            var timer=Stopwatch.StartNew();
            status("Initialisation vidéo et audio séparées…");
            try
            {
                while(Interlocked.Read(ref progressUs)<150000||Volatile.Read(ref encodedFrames)<5)
                {
                    token.ThrowIfCancellationRequested();control.RequireForeground();
                    if(exited.IsCompleted)throw new DemoVideoCaptureException(ExitDescription(process.ExitCode,(await errors).Text));
                    if(pump.IsCompleted){await pump;throw new InvalidOperationException("Flux audio arrêté.");}
                    if(timer.Elapsed>TimeSpan.FromSeconds(10))throw new DemoVideoCaptureException("L'encodeur ne confirme pas son démarrage.");
                    await Task.Delay(40,token);
                }
                // Independent video and PCM clocks: trim each stream at its own
                // position when playback is triggered. Timing is still estimated.
                videoStart=Interlocked.Read(ref progressUs)/1000000.0;
                audioStart=Interlocked.Read(ref audioBytes)/(48000.0*2*sizeof(float));
                if(videoStart>5||audioStart>8)throw new DemoVideoCaptureException("Preroll d'encodage trop long.");
                CaptureDiagnostics.Write($"Highlights: video ready frames={Volatile.Read(ref encodedFrames)}, video={videoStart:0.000}s audio={audioStart:0.000}s");
                var playback=Stopwatch.StartNew();
                await control.ResumeAsync(token);
                status($"Enregistrement du highlight ({duration:0.0}s)…");
                while(playback.Elapsed.TotalSeconds<duration)
                {
                    token.ThrowIfCancellationRequested();control.RequireForeground();
                    if(game.HasExited)throw new InvalidOperationException("CS2 fermé.");
                    if(exited.IsCompleted)throw new DemoVideoCaptureException("Capture interrompue : "+ExitDescription(process.ExitCode,(await errors).Text));
                    if(pump.IsCompleted){await pump;throw new InvalidOperationException("Flux audio arrêté.");}
                    var remaining=TimeSpan.FromSeconds(duration)-playback.Elapsed;
                    if(remaining>TimeSpan.Zero)await Task.Delay(remaining>TimeSpan.FromMilliseconds(100)?TimeSpan.FromMilliseconds(100):remaining,token);
                }
                // Only recover video if the end of playback has actually been verified.
                await control.PauseAsync(segment,token);
                status("Finalisation de la séquence…");
                // Allow a short tail to reach the output; do not keep capturing
                // five extra seconds while waiting for the automatic muxer stop.
                var tail=Stopwatch.StartNew();
                while(!exited.IsCompleted&&tail.Elapsed<TimeSpan.FromSeconds(2)&&
                    (Interlocked.Read(ref progressUs)/1000000.0<videoStart+duration+0.15||
                     Interlocked.Read(ref audioBytes)/(48000.0*2*sizeof(float))<audioStart+duration+0.15))
                {
                    token.ThrowIfCancellationRequested();
                    if(pump.IsCompleted){await pump;throw new InvalidOperationException("Flux audio arrêté.");}
                    await Task.Delay(50,token);
                }
                if(!exited.IsCompleted)
                {
                    try
                    {
                        await process.StandardInput.WriteLineAsync("q");
                        await process.StandardInput.FlushAsync();
                    }
                    catch(IOException){}
                    try{await exited.WaitAsync(TimeSpan.FromSeconds(8),token);}
                    catch(TimeoutException)
                    {
                        CaptureDiagnostics.Write("Highlights: video stop timed out; validating flushed TS.");
                        if(!process.HasExited)process.Kill(true);
                        await exited;
                    }
                }
                await exited;
                string error=(await errors).Text;
                CaptureDiagnostics.Write("Highlights video exit: "+ExitDescription(process.ExitCode,error));
            }
            finally
            {
                pumpCts.Cancel();
                if(!process.HasExited)process.Kill(true);
                await process.WaitForExitAsync();
                try{await pump;}catch(OperationCanceledException) when(pumpCts.IsCancellationRequested){}
                await errors;
                await progressTask;
            }
            await audioFile.FlushAsync(token);
            token.ThrowIfCancellationRequested();
            long pcmLength=audioFile.Length;
            await audioFile.DisposeAsync();
            if(!DemoCaptureValidation.EnoughAudio(pcmLength,audioStart,duration))
                throw new InvalidOperationException("Piste audio CS2 trop courte.");
            int frames=await CountVideoFramesAsync(video,token);
            if(!DemoCaptureValidation.EnoughVideo(frames,fps,videoStart,duration))
                throw new DemoVideoCaptureException($"Vidéo incomplète : {frames} images, même après récupération du TS.");
            CaptureDiagnostics.Write($"Highlights: verified segment frames={frames} PCM={pcmLength} bytes; exit={process.ExitCode}");
            success=true;
            return new DemoCapturedPart(video,pcm,videoStart,audioStart,duration,fps);
        }
        finally
        {
            audioCts.Cancel();
            try{await audioTask.WaitAsync(TimeSpan.FromSeconds(5));}catch(Exception ex){Debug.WriteLine(ex);}
            if(!success){DeleteTemp(video);DeleteTemp(pcm);}
        }
    }

    private static void DeleteTemp(string path)
    {
        try{File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    private static string ExitDescription(int code,string error)=>$"code {code} (0x{unchecked((uint)code):X8}) {error}".Trim();
    private static async Task<int> CountVideoFramesAsync(string file,CancellationToken token)
    {
        if(!File.Exists(file)||new FileInfo(file).Length==0)throw new DemoVideoCaptureException("Aucune vidéo TS récupérable.");
        var psi=new ProcessStartInfo(FFmpegLocator.Find("ffprobe.exe")){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(var arg in new[]{"-v","error","-select_streams","v:0","-count_frames","-show_entries","stream=nb_read_frames","-of","json",file})psi.ArgumentList.Add(arg);
        using var p=Process.Start(psi)??throw new DemoVideoCaptureException("ffprobe indisponible.");
        var stdout=BoundedToolOutput.ReadAsync(p.StandardOutput,16384,keepTail:false);
        var stderr=BoundedToolOutput.ReadAsync(p.StandardError,8192,keepTail:true);
        try{await p.WaitForExitAsync(token).WaitAsync(TimeSpan.FromMinutes(2));}
        catch{if(!p.HasExited)p.Kill(true);await p.WaitForExitAsync();await Task.WhenAll(stdout,stderr);throw;}
        string data=(await stdout).Text,error=(await stderr).Text;
        CaptureDiagnostics.Write($"Highlights: verify TS exit={p.ExitCode}; {error}");
        if(p.ExitCode!=0||!string.IsNullOrWhiteSpace(error))throw new DemoVideoCaptureException("Vidéo TS illisible : "+error);
        try
        {
            using var json=JsonDocument.Parse(data);
            var streams=json.RootElement.GetProperty("streams").EnumerateArray().ToArray();
            if(streams.Length==1&&streams[0].TryGetProperty("nb_read_frames",out var count)&&int.TryParse(count.GetString(),out int frames))return frames;
        }
        catch(JsonException){}
        throw new DemoVideoCaptureException("Nombre d'images TS non reconnu.");
    }
}

internal sealed record DemoCapturedPart(string Video,string Audio,double VideoStart,double AudioStart,double Duration,int Fps);
internal sealed class DemoVideoCaptureException(string message):InvalidOperationException(message);
