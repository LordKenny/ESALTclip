using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using ClipForge.Helpers;

namespace ClipForge.Highlights;

internal static class DemoHighlightMontage
{
    private static string Seconds(double value)=>value.ToString("0.000000",CultureInfo.InvariantCulture);
    internal static async Task<string> RenderAsync(DemoAction action,string player,DemoSegment[] segments,Cs2DemoControl control,bool useStackedFeed,Action<string> status,CancellationToken token)
    {
        string directory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),"ClipForge");
        Directory.CreateDirectory(directory);
        string name=$"Highlight_CS2_R{action.Round}_{action.Kills}K_{DateTime.Now:yyyy-MM-dd_HH-mm-ss-fff}_{Guid.NewGuid():N}";
        string output=Path.Combine(directory,name+".mp4");
        // Separate work directory so raw media is not mistaken for a library clip.
        string work=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ClipForge","HighlightsWork",name);
        Directory.CreateDirectory(work);
        string pending=Path.Combine(work,"montage.mp4");
        var parts=new List<DemoCapturedPart>();
        bool finished=false;
        IReadOnlyList<KillfeedRow> feed=[];
        try
        {
            if(useStackedFeed)
            {
                try { status("Préparation du killfeed CS2…"); feed=await DemoKillfeedRenderer.PrepareAsync(action,segments,work,token); }
                catch(OperationCanceledException){throw;}
                catch(Exception ex){CaptureDiagnostics.Write("Killfeed: native fallback: "+ex.Message);status("Killfeed natif : "+ex.Message);}
            }
            CaptureDiagnostics.Write("Highlights: preserve initial demo UI visibility; no demoui commands during rendering.");
            for(int i=0;i<segments.Length;i++)
            {
                token.ThrowIfCancellationRequested();
                var segment=segments[i];
                string stem=Path.Combine(work,$"part{i:D3}");
                bool compatibility=false;
                int focusRetries=0;
                for(;;)
                {
                    await control.WaitForForegroundAsync(status,token);
                    try
                    {
                        status($"Séquence {i+1}/{segments.Length} : déplacement automatique au tick {segment.StartTick}…");
                        await control.SeekAsync(segment,player,feed.Count>0,token);
                        var part=await DemoClipExporter.RecordAsync(segment,stem,control,compatibility,
                            text=>status($"Séquence {i+1}/{segments.Length} · {text}"),token);
                        parts.Add(part);
                        File.WriteAllText(Path.Combine(work,"segments.json"),JsonSerializer.Serialize(parts));
                        status($"Séquence {i+1}/{segments.Length} validée.");
                        break;
                    }
                    catch(DemoFocusLostException) when(focusRetries++<3)
                    {
                        CaptureDiagnostics.Write("Highlights: focus lost; retry current segment when focus returns.");
                        status("CS2 en arrière-plan. Retourne dans le jeu : la séquence sera reprise au début.");
                    }
                    catch(DemoVideoCaptureException ex) when(!compatibility)
                    {
                        compatibility=true;
                        CaptureDiagnostics.Write("Highlights: capture recovery failed; retry CPU: "+ex.Message);
                        status("Capture vidéo interrompue : nouvelle tentative de la séquence en mode compatibilité.");
                    }
                }
            }
            status("Captures terminées : tu peux Alt-Tab. Assemblage MP4…");
            await AssembleAsync(parts,pending,feed,token);
            await DemoClipExporter.VerifyAsync(pending,segments.Sum(s=>s.Duration),token);
            token.ThrowIfCancellationRequested();File.Move(pending,output);finished=true;return output;
        }
        catch(OperationCanceledException){throw;}
        catch(Exception ex)
        {
            // Keep validated segments and their timing manifest for diagnostics
            // or later recovery, never publish an incomplete montage as an ACE.
            if(parts.Count>0)throw new InvalidOperationException(ex.Message+$" · {parts.Count}/{segments.Length} séquences conservées dans : "+work,ex);
            throw;
        }
        finally
        {
            if(feed.Count>0&&control.Foreground())
                try{await control.RestoreDeathnoticesAsync(CancellationToken.None);}catch(Exception ex){CaptureDiagnostics.Write("Killfeed restore: "+ex.Message);}
            if(finished||parts.Count==0||token.IsCancellationRequested)
                try{Directory.Delete(work,true);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }

    private static async Task AssembleAsync(List<DemoCapturedPart> parts,string pending,IReadOnlyList<KillfeedRow> feed,CancellationToken token)
    {
        var psi=new ProcessStartInfo(FFmpegLocator.Find("ffmpeg.exe")){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true};
        var args=new List<string>{"-nostdin","-hide_banner","-loglevel","error","-xerror","-n"};
        foreach(var part in parts)
            args.AddRange(["-i",part.Video,"-f","f32le","-ar","48000","-ac","2","-i",part.Audio]);
        foreach(var row in feed)args.AddRange(["-i",row.Png]);
        var filters=new List<string>();
        for(int i=0;i<parts.Count;i++)
        {
            var part=parts[i];string videoStart=Seconds(part.VideoStart),audioStart=Seconds(part.AudioStart),duration=Seconds(part.Duration);
            filters.Add($"[{i*2}:v:0]setpts=PTS-STARTPTS,trim=start={videoStart}:duration={duration},setpts=PTS-STARTPTS,format=yuv420p[v{i}]");
            filters.Add($"[{i*2+1}:a:0]atrim=start={audioStart}:duration={duration},asetpts=PTS-STARTPTS[a{i}]");
        }
        filters.Add(string.Concat(Enumerable.Range(0,parts.Count).Select(i=>$"[v{i}][a{i}]"))+$"concat=n={parts.Count}:v=1:a=1[{(feed.Count==0?"v":"joined")}][a]");
        if(feed.Count>0)
        {
            var size=await DemoKillfeedRenderer.VideoSizeAsync(parts[0].Video,token);
            string previous="joined";
            for(int i=0;i<feed.Count;i++)
            {
                int height=Math.Max(2,(int)Math.Round(44*size.Height/1080.0));
                int y=(int)Math.Round((18+40*i)*size.Height/1080.0);
                string next=i==feed.Count-1?"v":"stack"+i;
                filters.Add($"[{parts.Count*2+i}:v]scale={size.Width}:{height},format=rgba[notice{i}]");
                filters.Add($"[{previous}][notice{i}]overlay=0:{y}:eof_action=repeat:enable='gte(t,{Seconds(feed[i].Start)})'[{next}]");
                previous=next;
            }
        }
        args.AddRange(["-filter_complex",string.Join(";",filters),"-map","[v]","-map","[a]","-c:v","libx264","-preset","veryfast","-crf","20","-pix_fmt","yuv420p","-c:a","aac","-b:a","192k","-movflags","+faststart",pending]);
        foreach(string arg in args)psi.ArgumentList.Add(arg);
        CaptureDiagnostics.Command("Highlights offline montage",psi);
        using var p=Process.Start(psi)??throw new InvalidOperationException("FFmpeg indisponible.");
        BackgroundProcessPriority.TryLower(p);
        var errors=BoundedToolOutput.ReadAsync(p.StandardError,8192,keepTail:true);
        try{await p.WaitForExitAsync(token).WaitAsync(TimeSpan.FromMinutes(10));}
        catch{if(!p.HasExited)p.Kill(true);await p.WaitForExitAsync();await errors;throw;}
        string error=(await errors).Text;
        CaptureDiagnostics.Write($"Highlights montage exit={p.ExitCode}: {error}");
        if(p.ExitCode!=0)throw new InvalidOperationException("Assemblage : "+error);
    }
}
