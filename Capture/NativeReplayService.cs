using System.Diagnostics;
using System.IO;
using System.Text;
using ClipForge.Configuration;
using ClipForge.Helpers;

namespace ClipForge.Capture;

// Native process isolation keeps a driver fault out of the WPF host.
internal sealed class NativeReplayService
{
    private Process? _process;
    private NativeBenchmarkMetrics? _benchmarkMetrics;
    private volatile bool _failed;
    private volatile bool _recovering;
    public bool IsRecovering => _recovering && IsRunning;
    public bool HasBufferedClip => IsRunning && !_recovering;
    private readonly object _log = new();
    private string _lastError = "";
    private readonly SemaphoreSlim _commands = new(1,1);
    private CancellationTokenSource? _trackCancellation;
    private Task? _trackMonitor;
    private string[]? _trackNames;
    private int _audioBitrate;
    private static string PidString(int[] ids) => string.Join(" ",ids);
    private static int[] ResolvePids(CaptureSettings settings,Func<int> automaticGamePid)
    {
        string[] names=GameDetectionRules.TrackNames(settings.AutoDetectGame,settings.TrackedApplications);
        int[] ids=new int[3];
        HashSet<int> used=new();
        for(int i=0;i<names.Length;i++)
        {
            int pid=settings.AutoDetectGame&&i==0?automaticGamePid():FindPid(names[i],used);
            if(pid>0&&used.Add(pid))ids[i]=pid;
        }
        return ids;
    }
    public bool IsRunning => _process is { HasExited: false } && !_failed;
    public bool HasFailed => _failed || _process is { HasExited: true };
    public string LastError { get { lock (_log) return _lastError; } }
    internal static string? Incompatible(CaptureSettings s,CaptureTarget t)
    {
        if (!t.Gpu || t.Key != "gpu") return "Source DXGI requise";
        if (s.Encoder is not ("auto" or "nvenc")) return "Encodeur NVIDIA requis";
        if (s.FPS is not (30 or 60 or 120 or 144) || s.ReplaySeconds is < 5 or > 300) return "Profil natif : 30/60/120/144 FPS et 5–300 s";
        if (s.SeparateApplicationAudio && !OperatingSystem.IsWindowsVersionAtLeast(10,0,20348)) return "Multipiste : Windows build 20348 ou plus récent requis";
        return null;
    }
    private void Log(string message)
    {
        lock (_log)
        {
            _lastError += message + Environment.NewLine;
            if (_lastError.Length > 8192) _lastError = _lastError[^8192..];
        }
        Debug.WriteLine(message);
        CaptureDiagnostics.Write("ESALT Core: "+message);
    }
    public async Task StartAsync(CaptureSettings settings,Func<int> automaticGamePid)
    {
        if (settings.SeparateApplicationAudio)
        {
            // FFmpeg is an optional export dependency, never a capture startup dependency.
            _audioBitrate=Math.Clamp(settings.AudioBitrate,64,320);
            var names=GameDetectionRules.TrackNames(settings.AutoDetectGame,settings.TrackedApplications);
            _trackNames=[names.ElementAtOrDefault(0)??"Piste libre 1",names.ElementAtOrDefault(1)??"Piste libre 2",names.ElementAtOrDefault(2)??"Piste libre 3","Microphone"];
        }
        var file = Path.Combine(AppContext.BaseDirectory,"NativeCore","EsaltCoreWorker.exe");
        if (!File.Exists(file)) throw new FileNotFoundException("ESALT Core non installé.");
        var psi = new ProcessStartInfo(file)
        {
            UseShellExecute=false, CreateNoWindow=true, RedirectStandardInput=true,
            RedirectStandardOutput=true, RedirectStandardError=true,
            StandardInputEncoding=new UTF8Encoding(false),StandardOutputEncoding=Encoding.UTF8,
            StandardErrorEncoding=Encoding.UTF8, WorkingDirectory=Path.GetDirectoryName(file)!
        };
        foreach (var a in new[] {
            settings.ReplaySeconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Math.Clamp(settings.Quality,15,35).ToString(System.Globalization.CultureInfo.InvariantCulture),
            settings.GameAudioEnabled ? settings.SpeakerId ?? "" : "-",
            settings.MicrophoneEnabled ? settings.MicrophoneId ?? "" : "-",
            ((int)Math.Clamp(settings.GameAudioVolume,0,100)).ToString(System.Globalization.CultureInfo.InvariantCulture),
            ((int)Math.Clamp(settings.MicrophoneVolume,0,100)).ToString(System.Globalization.CultureInfo.InvariantCulture)
        }) psi.ArgumentList.Add(a);
        if(settings.SeparateApplicationAudio)
        {
            psi.ArgumentList.Add("multi");
            psi.ArgumentList.Add(settings.GameAudioEnabled?"1":"0");
            // Supply initial targets before video starts, not after READY.
            foreach(int pid in settings.GameAudioEnabled?ResolvePids(settings,automaticGamePid):new int[3])
                psi.ArgumentList.Add(pid.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        int limit=settings.NativeBufferMode switch
        {
            "economy"=>128,
            "custom"=>Math.Clamp(settings.NativeBufferLimitMiB,128,2048),
            _=>0
        };
        foreach(string arg in new[]{"profile",settings.FPS.ToString(System.Globalization.CultureInfo.InvariantCulture),"128",
            limit.ToString(System.Globalization.CultureInfo.InvariantCulture)})psi.ArgumentList.Add(arg);
        _process=Process.Start(psi) ?? throw new InvalidOperationException("Démarrage ESALT Core impossible.");
        _process.ErrorDataReceived += (_,e) =>
        {
            if (e.Data is not { } line) return;
            if(line.StartsWith("BENCH1 ",StringComparison.Ordinal)||line.StartsWith("BENCH2 ",StringComparison.Ordinal))
            {
                if(NativeBenchmarkMetrics.TryParse(line,out var metrics))
                    Volatile.Write(ref _benchmarkMetrics,metrics);
                return;
            }
            Log(line);
            if (line.StartsWith("FATAL",StringComparison.Ordinal)) _failed=true;
            else if(line.StartsWith("RECOVERING",StringComparison.Ordinal)) _recovering=true;
            else if(line.StartsWith("RECOVERED",StringComparison.Ordinal)) _recovering=false;
        };
        _process.BeginErrorReadLine();
        string? response;
        try { response=await _process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(30)); }
        catch(TimeoutException) { throw new InvalidOperationException("Délai de démarrage ESALT Core dépassé (30 s). "+LastError.Trim()); }
        if(response!="READY"||!IsRunning)
        {
            // Drain the final stderr events after worker exit so the HRESULT
            // isn't lost in a race with the async error reader.
            string exit="";
            if(_process.HasExited)
            {
                _process.WaitForExit();
                exit=$" (code 0x{unchecked((uint)_process.ExitCode):X8})";
            }
            throw new InvalidOperationException("Initialisation ESALT Core échouée"+exit+". "+LastError.Trim());
        }
        CaptureDiagnostics.Write($"Native worker READY, PID={_process.Id}; DXGI/NVENC; FFmpeg not used for capture.");
        if(settings.SeparateApplicationAudio && settings.GameAudioEnabled)
        {
            _trackCancellation=new CancellationTokenSource();
            var token=_trackCancellation.Token;
            _trackMonitor=Task.Run(()=>TrackLoopAsync(settings,automaticGamePid,token));
        }
    }
    private static int FindPid(string name,HashSet<int> excluded)
    {
        var processes=Process.GetProcessesByName(name);
        try
        {
            int fallback=0;
            foreach(var p in processes)
            {
                try
                {
                    if(p.HasExited||excluded.Contains(p.Id))continue;
                    if(p.MainWindowHandle!=IntPtr.Zero)return p.Id;
                    if(fallback==0)fallback=p.Id;
                }
                catch(InvalidOperationException){}
            }
            return fallback;
        }
        finally {foreach(var p in processes)p.Dispose();}
    }
    private async Task TrackLoopAsync(CaptureSettings settings,Func<int> automaticGamePid,CancellationToken token)
    {
        string previous="";
        try
        {
            while(!token.IsCancellationRequested&&IsRunning)
            {
                string command="PIDS "+PidString(ResolvePids(settings,automaticGamePid));
                if(command!=previous)
                {
                    await _commands.WaitAsync(token);
                    try
                    {
                        if(!IsRunning||_process is null)return;
                        await _process.StandardInput.WriteLineAsync(command);
                        await _process.StandardInput.FlushAsync();
                        var response=await _process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5));
                        if(response!="OK")throw new InvalidOperationException("ESALT Core PIDS: "+response);
                        previous=command;
                    }
                    finally{_commands.Release();}
                }
                await Task.Delay(750,token);
            }
        }
        catch(OperationCanceledException) when(token.IsCancellationRequested){}
        catch(Exception ex){Log(ex.Message);_failed=true;}
    }
    private async Task BuildSidecarAsync(string input,string output)
    {
        var psi=new ProcessStartInfo(FFmpegLocator.Find("ffmpeg.exe"))
        {
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true
        };
        foreach(string arg in new[]{"-nostdin","-hide_banner","-loglevel","error","-n"})psi.ArgumentList.Add(arg);
        for(int i=0;i<4;i++){psi.ArgumentList.Add("-i");psi.ArgumentList.Add(input+".track"+i+".wav");}
        for(int i=0;i<4;i++)
        {
            foreach(string arg in new[]{"-map",i+":a:0","-metadata:s:a:"+i,"handler_name="+_trackNames![i],"-disposition:a:"+i,i==0?"default":"0"})psi.ArgumentList.Add(arg);
        }
        foreach(string arg in new[]{"-vn","-c:a","aac","-b:a",_audioBitrate+"k","-ar","48000","-ac","2","-movflags","+faststart","-f","mp4",output})psi.ArgumentList.Add(arg);
        using var process=Process.Start(psi)??throw new InvalidOperationException("Export multipiste impossible.");
        BackgroundProcessPriority.TryLower(process);
        var errors=BoundedToolOutput.ReadAsync(process.StandardError,8192,keepTail:true);
        try{await process.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(2));}
        catch(TimeoutException){if(!process.HasExited)process.Kill(true);await process.WaitForExitAsync();await errors;throw;}
        var message=(await errors).Text;
        if(process.ExitCode!=0||!File.Exists(output))throw new InvalidOperationException("Export multipiste : "+message);
    }
    internal NativeProcessSample SampleBenchmark()
    {
        var p=_process;
        if(p is null||!IsRunning)throw new InvalidOperationException("ESALT Core doit être actif.");
        p.Refresh();
        var metrics=Volatile.Read(ref _benchmarkMetrics);
        if(metrics is not null&&Stopwatch.GetElapsedTime(metrics.Timestamp)>TimeSpan.FromSeconds(4))metrics=null;
        return new(Stopwatch.GetTimestamp(),p.Id,p.TotalProcessorTime.Ticks,p.WorkingSet64,p.PrivateMemorySize64,metrics);
    }

    internal async Task<(double Milliseconds,long Bytes)> BenchmarkSaveAsync()
    {
        string directory=Path.Combine(Path.GetTempPath(),"ESALT-Benchmark-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var watch=Stopwatch.StartNew();
            string output=await SaveAsync(null,Path.Combine(directory,"benchmark.mp4"));
            double ms=watch.Elapsed.TotalMilliseconds;
            long bytes=new FileInfo(output).Length;
            if(bytes==0)throw new InvalidOperationException("Export benchmark vide.");
            return(ms,bytes);
        }
        finally
        {
            try{Directory.Delete(directory,true);}
            catch(IOException ex){Log("Benchmark cleanup: "+ex.Message);}
            catch(UnauthorizedAccessException ex){Log("Benchmark cleanup: "+ex.Message);}
        }
    }

    public async Task<string> SaveAsync(string? gameName,string? benchmarkPath=null)
    {
        await _commands.WaitAsync();
        string? path=null, staging=null, publishedTracks=null;
        bool committed=false;
        try
        {
            if (!HasBufferedClip || _process is null) throw new InvalidOperationException("Replay natif indisponible ou en récupération.");
            string dir=benchmarkPath is null?Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),"ClipForge"):Path.GetDirectoryName(benchmarkPath)!;
            Directory.CreateDirectory(dir);
            path=benchmarkPath??Path.Combine(dir,$"Replay_{GameDetectionRules.FilePrefix(gameName)}{DateTime.Now:yyyy-MM-dd_HH-mm-ss-fff}.mp4");
            string input=path;
            if(_trackNames is not null)
            {
                staging=Path.Combine(dir,".native-"+Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(staging);
                input=Path.Combine(staging,"clip.mp4");
            }
            await _process.StandardInput.WriteLineAsync("SAVE " + input);
            await _process.StandardInput.FlushAsync();
            var response=await _process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromMinutes(2));
            if (response!="SAVED" || !File.Exists(input)) throw new InvalidOperationException("Export ESALT Core : " + response + " " + LastError);
            if(staging is not null)
            {
                CaptureDiagnostics.Write("Native capture export: FFmpeg audio-only sidecar (not video capture)");
                string sidecar=Path.Combine(staging,"tracks.m4a");
                await BuildSidecarAsync(input,sidecar);
                File.Move(sidecar,path+".tracks.m4a");
                publishedTracks=path+".tracks.m4a";
                File.Move(input,path);
            }
            committed=true;
            return path;
        }
        catch (TimeoutException)
        {
            _failed=true;
            if (_process is { HasExited:false } p) { try { p.Kill(true); await p.WaitForExitAsync(); } catch(Exception ex){Log(ex.Message);} }
            throw;
        }
        finally
        {
            if (path is not null) {try {File.Delete(path+".partial.mp4");}catch(IOException){}catch(UnauthorizedAccessException){}}
            if(!committed&&publishedTracks is not null){try{File.Delete(publishedTracks);}catch(IOException){}catch(UnauthorizedAccessException){}}
            if(staging is not null){try{Directory.Delete(staging,true);}catch(IOException){}catch(UnauthorizedAccessException){}}
            _commands.Release();
        }
    }
    public async Task StopAsync()
    {
        _trackCancellation?.Cancel();
        if(_trackMonitor is not null)await _trackMonitor;
        _trackCancellation?.Dispose();_trackCancellation=null;_trackMonitor=null;
        await _commands.WaitAsync();
        try
        {
            if (_process is not { } p) return;
            try
            {
                if (!p.HasExited)
                {
                    try { await p.StandardInput.WriteLineAsync("STOP"); await p.StandardInput.FlushAsync();
                        await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)); }
                    catch { if (!p.HasExited) { p.Kill(true); await p.WaitForExitAsync(); } }
                }
            }
            finally { p.Dispose(); _process=null; }
        }
        finally { _commands.Release(); }
    }
}
