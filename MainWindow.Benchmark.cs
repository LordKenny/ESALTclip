using System.Diagnostics;
using System.IO;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using ClipForge.Capture;

namespace ClipForge;

public partial class MainWindow
{
    private CancellationTokenSource? _benchmarkCancellation;
    private Task? _benchmarkTask;
    private string? _benchmarkReport;
    private static string BenchmarkDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ClipForge","Benchmarks");

    private async void StartBenchmark_Click(object sender,RoutedEventArgs e)
    {
        if(!_developerUnlocked||_shutdownInProgress||_closeRequested||_benchmarkCancellation is not null)return;
        var target=_replay.NativeBenchmarkTarget;
        if(target is null||_replayBusy||_savingClip||_busy||_recording||
           _demoRenderCancellation is not null||_demoClipCancellation is not null)
        {
            BenchmarkStatus.Text="Active ESALT Core dans Capture et termine les autres opérations avant le test.";
            return;
        }
        int seconds=int.TryParse((BenchmarkDurationCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString(),out int value)
            ?Math.Clamp(value,15,60):30;
        bool save=BenchmarkExportCheck.IsChecked==true;
        var cts=new CancellationTokenSource();
        _benchmarkCancellation=cts;
        BenchmarkStartButton.IsEnabled=false;BenchmarkCancelButton.IsEnabled=true;
        BenchmarkDurationCombo.IsEnabled=false;BenchmarkExportCheck.IsEnabled=false;
        BenchmarkCopyButton.IsEnabled=false;_benchmarkReport=null;
        BenchmarkProgress.Value=0;BenchmarkResults.Text="En attente des mesures…";
        var task=RunBenchmarkAsync(target,seconds,save,cts.Token);
        _benchmarkTask=task;
        try{await task;}
        catch(OperationCanceledException){BenchmarkStatus.Text="Benchmark annulé.";}
        catch(Exception ex)
        {
            BenchmarkStatus.Text="Benchmark : "+ex.Message;
            ClipForge.Helpers.CaptureDiagnostics.Write("Benchmark: "+ex);
        }
        finally
        {
            _benchmarkTask=null;_benchmarkCancellation=null;cts.Dispose();
            BenchmarkStartButton.IsEnabled=true;BenchmarkCancelButton.IsEnabled=false;
            BenchmarkDurationCombo.IsEnabled=true;BenchmarkExportCheck.IsEnabled=true;
            UpdateReplayControls();
        }
    }

    private void CancelBenchmark_Click(object sender,RoutedEventArgs e)
    {
        _benchmarkCancellation?.Cancel();
        BenchmarkStatus.Text="Annulation demandée ; un export déjà lancé doit se terminer.";
    }
    private void CopyBenchmark_Click(object sender,RoutedEventArgs e)
    {
        if(!_developerUnlocked||_benchmarkReport is null)return;
        try{Clipboard.SetText(_benchmarkReport);BenchmarkStatus.Text="Rapport copié.";}
        catch(Exception ex){BenchmarkStatus.Text=ex.Message;}
    }
    private void OpenBenchmarkFolder_Click(object sender,RoutedEventArgs e)
    {
        if(!_developerUnlocked)return;
        try
        {
            Directory.CreateDirectory(BenchmarkDirectory);
            Process.Start(new ProcessStartInfo(BenchmarkDirectory){UseShellExecute=true});
        }
        catch(Exception ex){BenchmarkStatus.Text=ex.Message;}
    }
    private void EnsureBenchmarkTarget(NativeReplayService target,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(!ReferenceEquals(target,_replay.NativeBenchmarkTarget))
            throw new InvalidOperationException("Le moteur de replay a changé ou s'est arrêté pendant le test.");
    }
    private async Task RunBenchmarkAsync(NativeReplayService target,int seconds,bool testExport,CancellationToken token)
    {
        for(int i=5;i>0;i--)
        {
            EnsureBenchmarkTarget(target,token);
            BenchmarkStatus.Text=$"Retourne dans ton jeu : départ dans {i} s…";
            await Task.Delay(1000,token);
        }

        int pid=target.SampleBenchmark().Pid;
        using var gpu=await Task.Run(()=>BenchmarkGpuCounters.TryOpen(pid));
        EnsureBenchmarkTarget(target,token);
        var first=target.SampleBenchmark();
        var previous=first;
        // Freeze comparable profile metadata without exposing endpoint IDs or app names.
        var profile=_activeReplayProfile;
        var benchmarkProfile=new
        {
            Fps=profile?.FPS,Quality=profile?.Quality,ReplaySeconds=profile?.ReplaySeconds,
            MultiTrack=profile?.SeparateApplicationAudio,
            Width=first.Metrics?.Width,Height=first.Metrics?.Height,
            RingCapacityBytes=first.Metrics?.RingCapacity,BufferMode=profile?.NativeBufferMode,
            BufferLimitMiB=first.Metrics?.RingLimitMiB
        };
        var intervals=new List<NativeBenchmarkInterval>();
        var timer=Stopwatch.StartNew();
        var started=DateTimeOffset.Now;
        while(timer.Elapsed.TotalSeconds<seconds)
        {
            await Task.Delay(1000,token);
            EnsureBenchmarkTarget(target,token);
            var current=target.SampleBenchmark();
            var interval=NativeBenchmarkInterval.Between(previous,current,Environment.ProcessorCount);
            if(gpu is not null)
            {
                var reading=await Task.Run(gpu.Read);
                interval=interval with {GpuEnginePercent=reading.Engine,GpuEncodePercent=reading.VideoEncode};
            }
            intervals.Add(interval);
            previous=current;
            BenchmarkProgress.Value=Math.Min(95,timer.Elapsed.TotalSeconds/seconds*95);
            BenchmarkStatus.Text=$"Mesures {Math.Min(seconds,(int)timer.Elapsed.TotalSeconds)}/{seconds} s · tu peux rester en jeu.";
            BenchmarkResults.Text=FormatBenchmark(intervals,null,null,null);
        }
        timer.Stop();
        double? exportMs=null;long? exportBytes=null;string? exportError=null;
        if(testExport)
        {
            EnsureBenchmarkTarget(target,token);
            if(_savingClip||_replayBusy||_busy||_closeRequested||_shutdownInProgress)
                exportError="Test de sauvegarde ignoré : autre opération en cours.";
            else
            {
                _savingClip=true;UpdateReplayControls();
                BenchmarkStatus.Text="Test de sauvegarde temporaire…";
                try
                {
                    (exportMs,exportBytes)=await target.BenchmarkSaveAsync();
                }
                catch(Exception ex){exportError=ex.Message;}
                finally{_savingClip=false;UpdateReplayControls();}
            }
        }
        token.ThrowIfCancellationRequested();
        _benchmarkReport=FormatBenchmark(intervals,exportMs,exportBytes,exportError);
        BenchmarkResults.Text=_benchmarkReport;
        BenchmarkCopyButton.IsEnabled=true;
        Directory.CreateDirectory(BenchmarkDirectory);
        string stem=Path.Combine(BenchmarkDirectory,$"ESALT-Core-{started:yyyy-MM-dd_HH-mm-ss-fff}");
        var report=new
        {
            Version=typeof(MainWindow).Assembly.GetName().Version?.ToString(3),
            Started=started,DurationSeconds=timer.Elapsed.TotalSeconds,
            LogicalProcessors=Environment.ProcessorCount,
            Profile=benchmarkProfile,
            Source="ESALT Core / DXGI / NVENC",GpuUtilizationMeasured=intervals.Any(x=>x.GpuEnginePercent.HasValue),
            ExportMilliseconds=exportMs,ExportBytes=exportBytes,ExportError=exportError,
            Summary=_benchmarkReport,Intervals=intervals
        };
        File.WriteAllText(stem+".json",JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}),Encoding.UTF8);
        File.WriteAllText(stem+".txt",_benchmarkReport,Encoding.UTF8);
        File.WriteAllLines(stem+".csv",new[]{"seconds,cpu_percent,encoded_fps,encode_ms,last_interval_max_ms,late_frames,rejected_frames,recoveries,desktop_updates,ram_mib,private_mib,ring_mib,ring_seconds,gpu_engine_percent,gpu_video_encode_percent,telemetry_seconds,encoded_frames,encode_total_us,ring_capacity_mib,ring_limit_mib"}
            .Concat(intervals.Select(x=>string.Join(",",new object?[]{x.Seconds,x.CpuPercent,x.EncodedFps,x.EncodeMs,x.MaxEncodeMs,x.LateFrames,x.Rejected,x.Recoveries,x.DesktopUpdates,x.RamMiB,x.PrivateMiB,x.RingMiB,x.RingSeconds,x.GpuEnginePercent,x.GpuEncodePercent,x.TelemetrySeconds,x.EncodedFrames,x.EncodeTotalUs,x.RingCapacityMiB,x.RingLimitMiB}
                .Select(v=>Convert.ToString(v,CultureInfo.InvariantCulture)??"")))));
        BenchmarkProgress.Value=100;
        BenchmarkStatus.Text="Benchmark terminé · rapports TXT, JSON et CSV enregistrés.";
        PlayNotificationSound();
    }

    private static string FormatBenchmark(List<NativeBenchmarkInterval> values,double? exportMs,long? exportBytes,string? exportError)
    {
        static string Number(double? x,string unit)=>x.HasValue?$"{x.Value:0.00} {unit}":"N/D";
        double? Average(Func<NativeBenchmarkInterval,double?> f)
        {
            var samples=values.Select(x=>(Value:f(x),x.Seconds)).Where(x=>x.Value.HasValue).ToArray();
            return samples.Length==0?null:samples.Sum(x=>x.Value!.Value*x.Seconds)/samples.Sum(x=>x.Seconds);
        }
        double? Maximum(Func<NativeBenchmarkInterval,double?> f)
        {
            var samples=values.Select(f).Where(x=>x.HasValue).Select(x=>x!.Value).ToArray();
            return samples.Length==0?null:samples.Max();
        }
        string Count(Func<NativeBenchmarkInterval,ulong?> f)
        {
            var samples=values.Select(f).Where(x=>x.HasValue).Select(x=>x!.Value).ToArray();
            return samples.Length==0?"N/D":samples.Aggregate(0UL,(a,b)=>a+b).ToString();
        }
        int coverage=values.Count(x=>x.EncodedFps.HasValue);
        double nativeSeconds=values.Sum(x=>x.TelemetrySeconds??0);
        double nativeFrames=values.Sum(x=>(double)(x.EncodedFrames??0));
        double nativeEncodeUs=values.Sum(x=>(double)(x.EncodeTotalUs??0));
        double? weightedFps=nativeSeconds>0?nativeFrames/nativeSeconds:null;
        double? weightedEncode=nativeFrames>0?nativeEncodeUs/1000/nativeFrames:null;
        return string.Join(Environment.NewLine,new[]{
            $"ESALT CORE · {values.Sum(x=>x.Seconds):0.0} s",
            $"CPU moyen / pic       {Number(Average(x=>x.CpuPercent),"%")} / {Number(Maximum(x=>x.CpuPercent),"%")}",
            $"RAM moyenne / pic     {Number(Average(x=>x.RamMiB),"Mio")} / {Number(Maximum(x=>x.RamMiB),"Mio")}",
            $"Mémoire privée pic    {Number(Maximum(x=>x.PrivateMiB),"Mio")}",
            $"FPS encodés moyens    {Number(weightedFps,"FPS")}",
            $"Temps NVENC moyen     {Number(weightedEncode,"ms")}",
            $"Temps NVENC pic obs.  {Number(Maximum(x=>x.MaxEncodeMs),"ms")}",
            $"Images en retard      {Count(x=>x.LateFrames)}",
            $"Images rejetées ring  {Count(x=>x.Rejected)}",
            $"Récupérations DXGI    {Count(x=>x.Recoveries)}",
            $"Mises à jour bureau   {Count(x=>x.DesktopUpdates)}",
            $"Tampon maximum        {Number(Maximum(x=>x.RingMiB),"Mio")} / {Number(Maximum(x=>x.RingSeconds),"s")}",
            $"Capacité tampon pic   {Number(Maximum(x=>x.RingCapacityMiB),"Mio")} / limite {Number(Maximum(x=>x.RingLimitMiB),"Mio")}",
            $"Télémétrie disponible {coverage}/{values.Count} intervalles ({nativeSeconds:0.0} s)",
            $"GPU moteur moyen/pic  {Number(Average(x=>x.GpuEnginePercent),"%")} / {Number(Maximum(x=>x.GpuEnginePercent),"%")}",
            $"GPU encodage moy/pic  {Number(Average(x=>x.GpuEncodePercent),"%")} / {Number(Maximum(x=>x.GpuEncodePercent),"%")}",
            $"Export temporaire     {Number(exportMs,"ms")}"+(exportBytes.HasValue?$" / {exportBytes.Value/1048576.0:0.00} Mio":""),
            exportError??"",
            "CPU/RAM du worker uniquement ; cadence encodée ≠ FPS du jeu."
        });
    }
}
