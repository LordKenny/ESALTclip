using System.Diagnostics;
using System.Globalization;
using System.IO;
using ClipForge.Helpers;

namespace ClipForge.Highlights;

internal static class DemoHighlightMontage
{
    private static string Seconds(double value)=>value.ToString("0.000000",CultureInfo.InvariantCulture);
    internal static async Task<string> RenderAsync(DemoAction action,string player,DemoSegment[] segments,Cs2DemoControl control,Action<string> status,CancellationToken token)
    {
        string directory=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),"ClipForge");
        Directory.CreateDirectory(directory);
        string name=$"Highlight_CS2_R{action.Round}_{action.Kills}K_{DateTime.Now:yyyy-MM-dd_HH-mm-ss-fff}_{Guid.NewGuid():N}";
        string output=Path.Combine(directory,name+".mp4");
        string work=Path.Combine(directory,"."+name);
        Directory.CreateDirectory(work);
        string pending=Path.Combine(work,"montage.mp4");
        try
        {
            var parts=new List<(string File,double Start,double Duration)>();
            for(int i=0;i<segments.Length;i++)
            {
                token.ThrowIfCancellationRequested();
                var segment=segments[i];
                string part=Path.Combine(work,$"part{i:D3}.mp4");
                for(int attempt=0;;attempt++)
                {
                    await control.WaitForForegroundAsync(status,token);
                    try
                    {
                        status($"Séquence {i+1}/{segments.Length} : déplacement automatique au tick {segment.StartTick}…");
                        await control.SeekAsync(segment,player,token);
                        double start=await DemoClipExporter.RecordAsync(segment,part,control,
                            text=>status($"Séquence {i+1}/{segments.Length} · {text}"),token);
                        parts.Add((part,start,segment.Duration));
                        break;
                    }
                    catch(DemoFocusLostException) when(attempt<3)
                    {
                        CaptureDiagnostics.Write("Highlights: focus lost; retry current segment when focus returns.");
                        if(File.Exists(part))File.Delete(part);
                        status("CS2 en arrière-plan. Retourne dans le jeu : la séquence sera reprise au début.");
                    }
                }
            }
            status("Assemblage MP4 : suppression des temps morts…");
            var psi=new ProcessStartInfo(FFmpegLocator.Find("ffmpeg.exe")){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true};
            var args=new List<string>{"-nostdin","-hide_banner","-loglevel","error","-n"};
            foreach(var part in parts)args.AddRange(["-i",part.File]);
            var filters=new List<string>();
            for(int i=0;i<parts.Count;i++)
            {
                var part=parts[i];string start=Seconds(part.Start),duration=Seconds(part.Duration);
                filters.Add($"[{i}:v:0]trim=start={start}:duration={duration},setpts=PTS-STARTPTS[v{i}]");
                filters.Add($"[{i}:a:0]atrim=start={start}:duration={duration},asetpts=PTS-STARTPTS[a{i}]");
            }
            filters.Add(string.Concat(Enumerable.Range(0,parts.Count).Select(i=>$"[v{i}][a{i}]"))+$"concat=n={parts.Count}:v=1:a=1[v][a]");
            args.AddRange(["-filter_complex",string.Join(";",filters),"-map","[v]","-map","[a]","-c:v","libx264","-preset","veryfast","-crf","20","-pix_fmt","yuv420p","-c:a","aac","-b:a","192k","-movflags","+faststart",pending]);
            foreach(string arg in args)psi.ArgumentList.Add(arg);
            using var p=Process.Start(psi)??throw new InvalidOperationException("FFmpeg indisponible.");
            BackgroundProcessPriority.TryLower(p);
            var errors=BoundedToolOutput.ReadAsync(p.StandardError,8192,keepTail:true);
            try{await p.WaitForExitAsync(token).WaitAsync(TimeSpan.FromMinutes(10));}
            catch{if(!p.HasExited)p.Kill(true);await p.WaitForExitAsync();await errors;throw;}
            string error=(await errors).Text;
            if(p.ExitCode!=0)throw new InvalidOperationException("Assemblage : "+error);
            await DemoClipExporter.VerifyAsync(pending,segments.Sum(s=>s.Duration),token);
            token.ThrowIfCancellationRequested();File.Move(pending,output);return output;
        }
        finally
        {
            try{Directory.Delete(work,true);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
}
