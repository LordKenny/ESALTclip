using System.Diagnostics;
using System.Globalization;
using System.IO;
using ClipForge.Highlights;
using ClipForge.Helpers;

namespace ClipForge.EditMaker;

internal static class NativeEditCapture
{
    private static async Task<string> LineAsync(Process process,Cs2DemoControl control,TimeSpan timeout,CancellationToken token)
    {
        using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);
        limit.CancelAfter(timeout);
        try
        {
            var read=process.StandardOutput.ReadLineAsync(limit.Token).AsTask();
            while(!read.IsCompleted)
            {
                control.RequireForeground();
                await Task.WhenAny(read,Task.Delay(100,limit.Token));
                limit.Token.ThrowIfCancellationRequested();
            }
            return await read??throw new InvalidOperationException("Le worker natif a fermé sa sortie.");
        }
        catch(OperationCanceledException) when(!token.IsCancellationRequested){throw new TimeoutException("Le worker natif ne répond pas.");}
        finally{limit.Cancel();}
    }
    internal static async Task RecordAsync(EditSegment segment,string player,CacheProfile profile,string output,Cs2DemoControl control,Action<string> status,CancellationToken token)
    {
        var ticks=new DemoSegment(segment.StartTick,segment.EndTick,segment.TickRate);
        if(ticks.Duration<0.5||ticks.Duration>180)throw new InvalidOperationException("Durée native hors limites.");
        string exe=Path.Combine(AppContext.BaseDirectory,"NativeCore","EsaltEditCapture.exe");
        if(!File.Exists(exe))throw new FileNotFoundException("Worker Edit Capture absent. Aucun fallback FFmpeg.",exe);
        await control.WaitForForegroundAsync(status,token);
        status($"Positionnement de la démo au tick {ticks.StartTick}…");
        await control.SeekAsync(ticks,player,false,token);
        using var game=DemoClipExporter.Game();
        control.RequireForeground();
        var psi=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
        foreach(string value in new[]{((ulong)game.MainWindowHandle.ToInt64()).ToString(CultureInfo.InvariantCulture),game.Id.ToString(CultureInfo.InvariantCulture),
            ((int)Math.Round(ticks.Duration*profile.Fps)).ToString(CultureInfo.InvariantCulture),output})psi.ArgumentList.Add(value);
        using var process=Process.Start(psi)??throw new InvalidOperationException("Worker Edit Capture indisponible.");
        var stderr=BoundedToolOutput.ReadAsync(process.StandardError,16384,keepTail:true);
        bool resumed=false;
        try
        {
            status("Initialisation WGC + NVENC + audio CS2…");
            string ready=await LineAsync(process,control,TimeSpan.FromSeconds(25),token);
            if(ready!=$"READY {profile.Width} {profile.Height}")
            {
                if(ready.Split(' ') is ["READY",var w,var h] && int.TryParse(w,out int width) && int.TryParse(h,out int height))
                    throw new InvalidOperationException($"Image CS2 de {width} × {height}, profil demandé {profile.Width} × {profile.Height}. Relance la démo depuis ESALT avec la même résolution.");
                throw new InvalidOperationException("Réponse inattendue du moteur de capture : "+ready);
            }
            // Dispatch START immediately before demo_resume. This is a prototype clock
            // alignment; the command and WGC timing must be measured locally.
            await process.StandardInput.WriteLineAsync("START");await process.StandardInput.FlushAsync();
            await control.ResumeAsync(token);resumed=true;
            CaptureDiagnostics.Write("Edit Capture: demo_resume dispatched");
            status($"Capture native {player} · {ticks.Duration:0.0}s");
            if(await LineAsync(process,control,TimeSpan.FromSeconds(ticks.Duration+8),token)!="CAPTURED")
                throw new InvalidOperationException("Fin de capture non confirmée.");
            await control.PauseAsync(ticks,token);resumed=false;
            status("Assemblage MP4/AAC natif…");
            string? saved=await process.StandardOutput.ReadLineAsync(token).AsTask().WaitAsync(TimeSpan.FromMinutes(2),token);
            await process.WaitForExitAsync(token).WaitAsync(TimeSpan.FromSeconds(10),token);
            if(saved!="SAVED"||process.ExitCode!=0||!File.Exists(output)||new FileInfo(output).Length==0)
                throw new InvalidOperationException("Le worker n'a pas finalisé le MP4.");
        }
        catch(Exception ex) when(ex is not OperationCanceledException && process.HasExited)
        {
            var detail=(await stderr).Text;
            throw new InvalidOperationException(ex.Message+" · Worker: "+(string.IsNullOrWhiteSpace(detail)?$"exit {process.ExitCode}":detail.Trim()),ex);
        }
        finally
        {
            if(!process.HasExited)process.Kill(true);
            await process.WaitForExitAsync();
            CaptureDiagnostics.Write("Edit Capture: "+(await stderr).Text);
            if(resumed&&control.Foreground())
                try{await control.StopPlaybackAsync(CancellationToken.None);}catch(Exception ex){CaptureDiagnostics.Write("Edit Capture pause: "+ex.Message);}
        }
    }
}
