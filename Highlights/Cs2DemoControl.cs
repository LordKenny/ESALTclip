using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using ClipForge.Helpers;

namespace ClipForge.Highlights;

internal sealed class DemoFocusLostException : InvalidOperationException
{
    internal DemoFocusLostException():base("CS2 a perdu le premier plan."){}
}

// Local temporary cfg only. Never deliberately sends commands to another foreground application.
internal sealed class Cs2DemoControl
{
    [DllImport("user32.dll")]private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]private static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    [DllImport("user32.dll")]private static extern void keybd_event(byte key,byte scan,uint flags,UIntPtr extra);
    private readonly int _pid;
    private readonly string _cfg,_log;
    internal Cs2DemoControl(int pid)
    {
        _pid=pid;(_cfg,_log)=Cs2DemoSession.ControlPaths();
        CaptureDiagnostics.Write("Highlights: console log "+_log);
    }
    internal bool Foreground()
    {
        GetWindowThreadProcessId(GetForegroundWindow(),out uint pid);
        return pid==(uint)_pid;
    }
    internal void RequireForeground()
    {
        if(!Foreground())throw new DemoFocusLostException();
    }
    internal async Task WaitForForegroundAsync(Action<string> status,CancellationToken token)
    {
        var watch=Stopwatch.StartNew();
        while(!Foreground())
        {
            token.ThrowIfCancellationRequested();
            using var game=Process.GetProcessById(_pid);
            if(game.HasExited)throw new InvalidOperationException("CS2 fermé.");
            if(watch.Elapsed>TimeSpan.FromSeconds(120))throw new TimeoutException("Reviens dans CS2 pour continuer la génération.");
            status("En attente : retourne dans CS2 pour reprendre.");
            await Task.Delay(250,token);
        }
    }
    internal static string PlayerCommand(string name)
    {
        if(string.IsNullOrWhiteSpace(name)||name.Length>128||name.Any(c=>char.IsControl(c)||c is '"' or '\\' or ';'))
            throw new InvalidOperationException("Pseudo non compatible avec la sélection automatique.");
        return "spec_player \""+name+"\"";
    }
    internal const string CleanRenderProfile =
        "cl_draw_only_deathnotices 1\ncl_drawhud_force_deathnotices 1\ndemo_quitafterplayback 0\ncl_showfps 0\ncl_trueview_show_status 0\n"+
        "cl_hud_telemetry_frametime_show 0\ncl_hud_telemetry_ping_show 0\ncl_hud_telemetry_net_misdelivery_show 0\n"+
        "viewmodel_presetpos 1\nviewmodel_fov 68\nviewmodel_offset_x 2.5\nviewmodel_offset_y 0\nviewmodel_offset_z -1.5";
    private long LogLength()
    {
        try{return File.Exists(_log)?new FileInfo(_log).Length:0;}
        catch(IOException){return 0;}
    }
    private async Task<string> ReadNewAsync(long offset,CancellationToken token)
    {
        try
        {
            if(!File.Exists(_log))return "";
            using var f=new FileStream(_log,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
            if(f.Length<offset)offset=0;
            f.Position=Math.Max(offset,f.Length-128*1024);
            using var reader=new StreamReader(f);
            return await reader.ReadToEndAsync(token);
        }
        catch(IOException){return "";}
    }

    private async Task SendAsync(string command,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        RequireForeground();
        string temp=_cfg+".tmp";
        try{File.WriteAllText(temp,command+"\n",new UTF8Encoding(false));File.Move(temp,_cfg,true);}
        finally{File.Delete(temp);}
        RequireForeground();
        keybd_event(0x78,0x43,0,UIntPtr.Zero);
        try{await Task.Delay(140,token);}
        finally{keybd_event(0x78,0x43,2,UIntPtr.Zero);}
        RequireForeground();
        CaptureDiagnostics.Write("Highlights: dispatched "+command.Replace("\n"," ; "));
    }

    private async Task<int?> QueryOnceAsync(string command,CancellationToken token)
    {
        long offset=LogLength();
        await SendAsync(command,token);
        var watch=Stopwatch.StartNew();
        while(watch.Elapsed<TimeSpan.FromSeconds(3))
        {
            token.ThrowIfCancellationRequested();RequireForeground();
            string log=await ReadNewAsync(offset,token);
            if(Cs2DemoLog.ReadTick(log) is int tick)
            {
                CaptureDiagnostics.Write("Highlights: confirmed demo tick "+tick);
                return tick;
            }
            await Task.Delay(100,token);
        }
        CaptureDiagnostics.Write($"Highlights: no tick response; log exists={File.Exists(_log)}, length={LogLength()}, baseline={offset}");
        return null;
    }
    internal async Task<int> TickAsync(CancellationToken token)
    {
        for(int i=0;i<3;i++)
        {
            int? tick=await QueryOnceAsync(i==2?"demo_info":"demo_goto",token);
            if(tick.HasValue)return tick.Value;
        }
        throw new TimeoutException("Aucune position de démo reçue. Voir Diagnostics/capture.log ; vérifie que CS2 a été lancé par ESALT avec la console fermée.");
    }
    internal async Task SeekAsync(DemoSegment segment,string player,bool customFeed,CancellationToken token)
    {
        for(int attempt=0;attempt<3;attempt++)
        {
            CaptureDiagnostics.Write($"Highlights: seek {segment.StartTick}, attempt {attempt+1}");
            await SendAsync("demo_pause\ndemo_gototick "+segment.StartTick+" 0 1",token);
            await Task.Delay(1200,token);
            var watch=Stopwatch.StartNew();
            while(watch.Elapsed<TimeSpan.FromSeconds(12))
            {
                int? tick=await QueryOnceAsync("demo_goto",token);
                if(tick is int actual&&Math.Abs((long)actual-segment.StartTick)<=8)
                {
                    await SendAsync("spec_mode 1",token);
                    await Task.Delay(300,token);
                    await SendAsync(PlayerCommand(player)+"\nspec_show_xray 0\ndemo_timescale 1\ndemo_pause",token);
                    // Reapply only HUD/viewmodel cvars. Demo UI controls are intentionally untouched: demoui cycles the playback panel even with a false argument.
                    await SendAsync(CleanRenderProfile+(customFeed?"\ncl_drawhud_force_deathnotices -1":""),token);
                    await Task.Delay(400,token);
                    int verified=await TickAsync(token);
                    if(Math.Abs((long)verified-segment.StartTick)>8)break;
                    CaptureDiagnostics.Write("Highlights: camera commands dispatched, start tick verified (POV itself not exposed by console).");
                    return;
                }
                await Task.Delay(250,token);
            }
        }
        throw new TimeoutException("CS2 n'a pas confirmé le tick de départ. Consulte Diagnostics/capture.log.");
    }
    internal Task RestoreDeathnoticesAsync(CancellationToken token)=>SendAsync("cl_drawhud_force_deathnotices 1",token);
    internal Task StopPlaybackAsync(CancellationToken token)=>SendAsync("demo_pause",token);
    internal Task ResumeAsync(CancellationToken token)=>SendAsync("demo_timescale 1\ndemo_resume",token);
    internal async Task PauseAsync(DemoSegment segment,CancellationToken token)
    {
        await SendAsync("demo_pause",token);
        int tick=await TickAsync(token);
        if(Math.Abs((long)tick-segment.EndTick)>segment.TickRate*1.25)
            throw new InvalidOperationException($"Fin de segment non confirmée (tick {tick}, attendu {segment.EndTick}).");
    }
}
