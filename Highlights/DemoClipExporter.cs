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
    private static bool IsForeground(int pid)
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
    private static Process Game()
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

    private static async Task PumpAudioAsync(Stream stream,ProcessAudioTrack audio,CancellationToken token)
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
                chunk++;
                var wait=TimeSpan.FromMilliseconds(chunk*20)-elapsed.Elapsed;
                if(wait>TimeSpan.Zero)await Task.Delay(wait,token).ConfigureAwait(false);
                else if(wait<TimeSpan.FromSeconds(-2))throw new TimeoutException("L'encodage ne suit pas le rythme audio.");
            }
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested){}
    }

    private static async Task VerifyAsync(string file,double expected,CancellationToken token)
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

    internal static async Task<string> RecordAsync(DemoAction action,Action<string> status,CancellationToken token)
    {
        if(!OperatingSystem.IsWindowsVersionAtLeast(10,0,20348))throw new PlatformNotSupportedException("Audio par processus : Windows build 20348 ou plus récent requis.");
        using var game=Game();
        int pid=game.Id;
        var target=new CaptureTarget("window:cs2","Fenêtre CS2",false,"cs2",game.MainWindowHandle);
        double duration=Duration(action);
        int fps=60;
        status("Vérification de l'encodeur et de la fenêtre CS2…");
        var profile=await VideoEncoder.SelectAsync("auto",fps,"native",23,replay:false,target:target);
        token.ThrowIfCancellationRequested();
        fps=profile.EffectiveFps(fps);
        var audio=new ProcessAudioTrack("cs2",()=>game.HasExited?0:pid);
        using var audioCts=CancellationTokenSource.CreateLinkedTokenSource(token);
        var audioTask=Task.Run(()=>audio.RunAsync(audioCts.Token));
        string directory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),"ClipForge");
        Directory.CreateDirectory(directory);
        string output=Path.Combine(directory,$"Highlight_CS2_R{action.Round}_{action.Kills}K_{DateTime.Now:yyyy-MM-dd_HH-mm-ss-fff}_{Guid.NewGuid():N}.mp4");
        string partial=output+".partial";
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
            // User positions demo/POV manually and resumes at countdown end.
            for(int i=5;i>0;i--)
            {
                status($"Retourne dans CS2 — démarrage dans {i}s. Reprends la démo à zéro.");
                await Task.Delay(1000,token);
            }
            if(game.HasExited||!IsForeground(pid))throw new InvalidOperationException("CS2 doit être au premier plan au démarrage.");
            var psi=new ProcessStartInfo(FFmpegLocator.Find("ffmpeg.exe"))
            {
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardError=true
            };
            var args=new List<string>{"-nostdin","-hide_banner","-loglevel","error","-n","-thread_queue_size","128",
                "-f","f32le","-ar","48000","-ac","2","-i","pipe:0"};
            args.AddRange(target.VideoMappingArguments(fps,profile.Filter));
            args.AddRange(profile.Arguments(fps,23,false,target));
            args.AddRange(["-map","0:a:0","-c:a","aac","-b:a","192k","-ar","48000","-ac","2",
                "-t",duration.ToString("0.000",CultureInfo.InvariantCulture),"-movflags","+faststart","-f","mp4",partial]);
            foreach(var arg in args)psi.ArgumentList.Add(arg);
            audio.ClearBuffer();
            using var process=Process.Start(psi)??throw new InvalidOperationException("FFmpeg n'a pas démarré.");
            var errors=BoundedToolOutput.ReadAsync(process.StandardError,8192,keepTail:true);
            using var pumpCts=CancellationTokenSource.CreateLinkedTokenSource(token);
            var pump=PumpAudioAsync(process.StandardInput.BaseStream,audio,pumpCts.Token);
            var exited=process.WaitForExitAsync();
            var timer=Stopwatch.StartNew();
            status($"Enregistrement du highlight ({duration:0.0}s)…");
            try
            {
                while(!exited.IsCompleted)
                {
                    token.ThrowIfCancellationRequested();
                    if(game.HasExited||!IsForeground(pid))throw new InvalidOperationException("CS2 a perdu le premier plan : export annulé.");
                    if(pump.IsCompleted)
                    {
                        // A closed pipe can be normal when FFmpeg is finalizing.
                        await Task.WhenAny(exited,Task.Delay(1000,token));
                        if(!exited.IsCompleted){await pump;throw new InvalidOperationException("Flux audio arrêté.");}
                        break;
                    }
                    if(timer.Elapsed.TotalSeconds>duration+20)throw new TimeoutException("Délai d'encodage dépassé.");
                    await Task.WhenAny(exited,Task.Delay(100,token));
                }
                await exited;
                var error=(await errors).Text;
                if(process.ExitCode!=0||!File.Exists(partial))throw new InvalidOperationException("Export MP4 : "+error);
            }
            finally
            {
                pumpCts.Cancel();
                if(!process.HasExited)process.Kill(true);
                await process.WaitForExitAsync();
                try{await pump;}catch(IOException){}catch(OperationCanceledException){}catch(Exception ex){Debug.WriteLine(ex);}
                await errors;
            }
            token.ThrowIfCancellationRequested();
            await VerifyAsync(partial,duration,token);
            File.Move(partial,output);
            return output;
        }
        finally
        {
            audioCts.Cancel();
            try{await audioTask.WaitAsync(TimeSpan.FromSeconds(5));}catch(Exception ex){Debug.WriteLine(ex);}
            try{File.Delete(partial);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
}
