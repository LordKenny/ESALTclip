using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace ClipForge.Helpers;

internal sealed record CompressionOptions(string Mode,int Height,int MaxFps);
internal sealed record ClipProbe(double Seconds,int Width,int Height,double Fps,bool HasAudio);
internal sealed record CompressionResult(string Path,long Before,long After);
internal static class ClipCompressor
{
    internal static async Task<ClipProbe> ProbeAsync(string ffprobe,string source,CancellationToken token)
    {
        var output=new StringBuilder();
        await RunAsync(ffprobe,["-v","error","-show_entries","format=duration:stream=codec_type,width,height,avg_frame_rate","-of","json",source],line=>output.AppendLine(line),token);
        using var doc=JsonDocument.Parse(output.ToString());
        var root=doc.RootElement;
        string? duration=root.GetProperty("format").GetProperty("duration").GetString();
        if(!double.TryParse(duration,NumberStyles.Float,CultureInfo.InvariantCulture,out double seconds)||!double.IsFinite(seconds)||seconds<=0)
            throw new InvalidOperationException("Durée vidéo inconnue.");
        var streams=root.GetProperty("streams").EnumerateArray().ToArray();
        var video=streams.FirstOrDefault(x=>x.GetProperty("codec_type").GetString()=="video");
        if(video.ValueKind!=JsonValueKind.Object)throw new InvalidOperationException("Ce fichier ne contient pas de vidéo.");
        int w=video.GetProperty("width").GetInt32(),h=video.GetProperty("height").GetInt32();
        double fps=0;
        var rate=video.GetProperty("avg_frame_rate").GetString()?.Split('/');
        if(rate is {Length:2}&&double.TryParse(rate[0],CultureInfo.InvariantCulture,out double n)&&double.TryParse(rate[1],CultureInfo.InvariantCulture,out double d)&&d>0)fps=n/d;
        return new ClipProbe(seconds,w,h,fps,streams.Any(x=>x.GetProperty("codec_type").GetString()=="audio"));
    }

    // Budget uses decimal MB, with margin for MP4 container overhead.
    internal static int TargetVideoKbps(int mb,double seconds,int audioKbps)
    {
        if(mb<=0||!double.IsFinite(seconds)||seconds<=0)throw new ArgumentException("Taille ou durée invalide.");
        double rate=Math.Floor(mb*1000000d*8*.96/seconds/1000)-audioKbps;
        if(rate<120)throw new InvalidOperationException("Taille cible trop faible pour cette durée. Choisis une cible plus grande ou coupe le clip.");
        return (int)Math.Min(rate,100000);
    }

    internal static async Task<CompressionResult> CompressAsync(string ffmpeg,string ffprobe,string source,string destination,CompressionOptions options,IProgress<double>? progress,CancellationToken token)
    {
        source=Path.GetFullPath(source);destination=Path.GetFullPath(destination);
        if(string.Equals(source,destination,StringComparison.OrdinalIgnoreCase)||File.Exists(destination))
            throw new IOException("Choisis un nouveau fichier. Aucun clip existant ne sera écrasé.");
        if(!string.Equals(Path.GetExtension(destination),".mp4",StringComparison.OrdinalIgnoreCase))throw new ArgumentException("Choisis un fichier MP4.");
        long before=new FileInfo(source).Length;
        var probe=await ProbeAsync(ffprobe,source,token);
        bool target=int.TryParse(options.Mode,out int mb)&&mb is 10 or 25 or 50;
        int audio=target?96:128;
        int bitrate=target?TargetVideoKbps(mb,probe.Seconds,probe.HasAudio?audio:0):0;
        string folder=Path.GetDirectoryName(destination)!;
        Directory.CreateDirectory(folder);
        string work=Path.Combine(folder,".esalt-compress-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        string temp=Path.Combine(work,"output.mp4"),passlog=Path.Combine(work,"pass");
        try
        {
            var common=new List<string>{"-hide_banner","-nostdin","-loglevel","error","-nostats","-progress","pipe:1","-y","-threads","2","-i",source,"-map","0:v:0","-map_metadata","-1","-map_chapters","-1","-filter_threads","1"};
            var filters=new List<string>();
            if(options.Height is 480 or 720 or 1080 && probe.Height>options.Height)filters.Add($"scale=-2:{options.Height}");
            else filters.Add("pad=ceil(iw/2)*2:ceil(ih/2)*2");
            if(options.MaxFps==30&&probe.Fps>30)filters.Add("fps=30");
            common.AddRange(["-vf",string.Join(",",filters),"-c:v","libx264","-preset","fast","-threads:v","2","-pix_fmt","yuv420p"]);
            if(target)common.AddRange(["-b:v",bitrate.ToString(CultureInfo.InvariantCulture)+"k","-passlogfile",passlog]);
            else common.AddRange(["-crf",options.Mode switch{"quality"=>"21","small"=>"30",_=>"25"}]);
            async Task Encode(int pass,double start,double span)
            {
                var args=new List<string>(common);
                if(target)args.AddRange(["-pass",pass.ToString(CultureInfo.InvariantCulture)]);
                if(pass==1)args.AddRange(["-an","-f","null","-"]);
                else args.AddRange(["-map","0:a:0?","-c:a","aac","-b:a",audio+"k","-ac","2","-ar","48000","-threads:a","1","-movflags","+faststart","-f","mp4",temp]);
                await RunAsync(ffmpeg,args,line=>{
                    if(line.StartsWith("out_time_us=",StringComparison.Ordinal)&&long.TryParse(line.AsSpan(12),out long us))
                        progress?.Report(Math.Clamp(start+span*us/(probe.Seconds*1000000),start,start+span));
                },token);
            }
            if(target)await Encode(1,0,48);
            await Encode(2,target?48:0,target?50:98);
            token.ThrowIfCancellationRequested();
            long after=new FileInfo(temp).Length;
            if(after<=0)throw new IOException("Le fichier compressé est vide.");
            var result=await ProbeAsync(ffprobe,temp,token);
            if(Math.Abs(result.Seconds-probe.Seconds)>Math.Max(1,probe.Seconds*.02)||probe.HasAudio&&!result.HasAudio)
                throw new IOException("Vérification du fichier compressé échouée (durée ou audio).");
            token.ThrowIfCancellationRequested();
            File.Move(temp,destination,false);
            progress?.Report(100);
            return new CompressionResult(destination,before,after);
        }
        finally{try{Directory.Delete(work,true);}catch(IOException){}catch(UnauthorizedAccessException){}}
    }

    private static async Task RunAsync(string executable,IEnumerable<string> args,Action<string> onLine,CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var info=new ProcessStartInfo(executable){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true};
        foreach(string arg in args)info.ArgumentList.Add(arg);
        using var process=Process.Start(info)??throw new InvalidOperationException("FFmpeg indisponible.");
        try{process.PriorityClass=ProcessPriorityClass.BelowNormal;}catch{}
        var errors=new StringBuilder();
        async Task DrainErrors()
        {
            while(await process.StandardError.ReadLineAsync() is string line)
            {
                errors.AppendLine(line);
                if(errors.Length>8000)errors.Remove(0,errors.Length-8000);
            }
        }
        async Task DrainOutput()
        {
            while(await process.StandardOutput.ReadLineAsync() is string line)onLine(line);
        }
        var stderr=DrainErrors();var stdout=DrainOutput();
        try{await process.WaitForExitAsync(token);}
        catch(OperationCanceledException)
        {
            try{if(!process.HasExited)process.Kill(true);}catch(InvalidOperationException){}
            await process.WaitForExitAsync();
            await Task.WhenAll(stderr,stdout);
            throw;
        }
        await Task.WhenAll(stderr,stdout);
        token.ThrowIfCancellationRequested();
        if(process.ExitCode!=0)throw new InvalidOperationException(errors.Length==0?"Encodage impossible.":errors.ToString().Trim());
    }
}
