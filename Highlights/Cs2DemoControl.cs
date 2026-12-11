using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace ClipForge.Highlights;

// A local, temporary cfg triggered by an ordinary keyboard event. No injected
// DLL, memory reads, network console or input to a different foreground app.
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
    }
    internal bool Foreground()
    {
        GetWindowThreadProcessId(GetForegroundWindow(),out uint pid);
        return pid==(uint)_pid;
    }
    internal static string PlayerCommand(string name)
    {
        // Never allow imported nicknames to become console command syntax.
        if(string.IsNullOrWhiteSpace(name)||name.Length>128||name.Any(c=>char.IsControl(c)||c is '"' or '\\' or ';'))
            throw new InvalidOperationException("Pseudo non compatible avec la sélection automatique.");
        return "spec_player \""+name+"\"";
    }
    private async Task<string> ExecuteAsync(string command,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if(!Foreground())throw new InvalidOperationException("CS2 doit rester au premier plan.");
        string marker="ESALT_ACK_"+Guid.NewGuid().ToString("N");
        long offset=File.Exists(_log)?new FileInfo(_log).Length:0;
        string temp=_cfg+".tmp";
        try{File.WriteAllText(temp,command+"\necho "+marker+"\n",new UTF8Encoding(false));File.Move(temp,_cfg,true);}
        finally{File.Delete(temp);}
        if(!Foreground())throw new InvalidOperationException("CS2 a perdu le premier plan.");
        keybd_event(0x78,0,0,UIntPtr.Zero);
        try{await Task.Delay(35,token);}
        finally{keybd_event(0x78,0,2,UIntPtr.Zero);}
        var watch=Stopwatch.StartNew();
        while(watch.Elapsed<TimeSpan.FromSeconds(4))
        {
            token.ThrowIfCancellationRequested();
            if(!Foreground())throw new InvalidOperationException("CS2 a perdu le premier plan.");
            if(File.Exists(_log))
            {
                using var f=new FileStream(_log,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete);
                if(f.Length<offset)offset=0;
                f.Position=Math.Max(offset,f.Length-128*1024);
                using var reader=new StreamReader(f);
                string text=await reader.ReadToEndAsync(token);
                if(text.Contains(marker,StringComparison.Ordinal))return text;
            }
            await Task.Delay(80,token);
        }
        throw new TimeoutException("CS2 ne confirme pas la commande F9. Vérifie que la démo est ouverte et la console fermée.");
    }
    internal async Task<int> TickAsync(CancellationToken token)
    {
        string log=await ExecuteAsync("demo_goto",token);
        var matches=Regex.Matches(log,@"Currently playing\s+(\d+)\s+of\s+\d+\s+ticks",RegexOptions.IgnoreCase,TimeSpan.FromMilliseconds(100));
        if(matches.Count==0||!int.TryParse(matches[^1].Groups[1].Value,out int tick))
            throw new InvalidOperationException("Le tick de lecture CS2 n'a pas été reconnu dans console.log.");
        return tick;
    }
    internal async Task SeekAsync(DemoSegment segment,string player,CancellationToken token)
    {
        await ExecuteAsync("demo_pause\ndemo_gototick "+segment.StartTick+" 0 1",token);
        var watch=Stopwatch.StartNew();
        while(watch.Elapsed<TimeSpan.FromSeconds(15))
        {
            await Task.Delay(400,token);
            int tick=await TickAsync(token);
            if(Math.Abs((long)tick-segment.StartTick)<=8)
            {
                await ExecuteAsync(PlayerCommand(player)+"\nspec_mode 4\nspec_show_xray 0\ndemo_timescale 1\ndemo_pause",token);
                return;
            }
        }
        throw new TimeoutException("CS2 n'a pas atteint le tick de départ demandé.");
    }
    internal Task ResumeAsync(CancellationToken token)=>ExecuteAsync("demo_resume",token);
    internal async Task PauseAsync(DemoSegment segment,CancellationToken token)
    {
        await ExecuteAsync("demo_pause",token);
        int tick=await TickAsync(token);
        if(Math.Abs((long)tick-segment.EndTick)>segment.TickRate*1.25)
            throw new InvalidOperationException($"Fin de segment non confirmée (tick {tick}, attendu {segment.EndTick}).");
    }
}
