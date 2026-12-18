using System.Diagnostics;
using System.Globalization;
using System.IO;
using ClipForge.Helpers;
using NAudio.Wave;

namespace ClipForge.EditMaker;

internal static class NativeEditRender
{
    private sealed record Audio(float[] Samples,int Rate,int Channels)
    {
        internal double Duration=>Samples.Length/(double)(Rate*Channels);
        internal float At(double time,int channel)
        {
            double frame=time*Rate;
            if(frame<0||frame>=Samples.Length/Channels-1)return 0;
            int i=(int)frame,ch=Math.Min(channel,Channels-1);double t=frame-i;
            return (float)(Samples[i*Channels+ch]*(1-t)+Samples[(i+1)*Channels+ch]*t);
        }
    }
    private static Audio ReadAudio(string path,double maxSeconds,CancellationToken token)
    {
        using var r=new AudioFileReader(path);
        int rate=r.WaveFormat.SampleRate,channels=r.WaveFormat.Channels;
        if(rate<8000||rate>192000||channels<1||channels>2||r.WaveFormat.BitsPerSample!=32||r.WaveFormat.Encoding!=WaveFormatEncoding.IeeeFloat)
            throw new InvalidOperationException("Audio mono/stéréo flottant requis : "+Path.GetFileName(path));
        int max=checked((int)Math.Ceiling(maxSeconds*rate)*channels);
        var samples=new List<float>(Math.Min(max,rate*channels*30));
        var bytes=new byte[channels*4*4096];
        while(samples.Count<max)
        {
            token.ThrowIfCancellationRequested();
            int want=Math.Min(bytes.Length,(max-samples.Count)*4);
            int read=r.Read(bytes,0,want);
            if(read==0)break;
            if(read%(channels*4)!=0)throw new IOException("PCM incomplet.");
            for(int i=0;i<read;i+=4){float x=BitConverter.ToSingle(bytes,i);samples.Add(float.IsFinite(x)?Math.Clamp(x,-1,1):0);}
        }
        return new(samples.ToArray(),rate,channels);
    }
    private static void Mix(EditProject project,RenderShot[] shots,string[] videos,string path,CancellationToken token)
    {
        var music=ReadAudio(project.Music,project.MusicStart+project.Duration+.1,token);
        if(music.Duration+0.02<project.MusicStart+project.Duration)throw new InvalidOperationException("Musique trop courte.");
        using var stream=new FileStream(path,FileMode.CreateNew,FileAccess.Write);
        using var writer=new BinaryWriter(stream);
        for(int i=0;i<shots.Length;i++)
        {
            var shot=shots[i];
            var game=ReadAudio(videos[i],shot.After+.2,token);
            if(game.Duration+.05<shot.After)throw new InvalidOperationException("Audio gameplay incomplet.");
            int start=shot.First*800,end=shot.End*800;
            for(int n=start;n<end;n++)
            {
                if((n&4095)==0)token.ThrowIfCancellationRequested();
                double t=n/48000.0,source=shot.Source(n/800.0);
                double fade=Math.Clamp(Math.Min(n-start,end-1-n)/480.0,0,1);
                if(project.Drop is { } drop&&drop.Target.Shot==i)
                    fade*=Math.Clamp((end-1-n)/(drop.Target.Frames*800.0),0,1);
                double musicFade=Math.Clamp(Math.Min(n,shots[^1].End*800-1-n)/2400.0,0,1);
                for(int ch=0;ch<2;ch++)
                {
                    float sample=(float)(.65*music.At(project.MusicStart+t,ch)*musicFade+.32*game.At(source,ch)*fade);
                    writer.Write((short)Math.Round(Math.Clamp(sample,-1,1)*32767));
                }
            }
        }
    }
    internal static async Task RenderAsync(EditProject project,string output,Action<string> status,CancellationToken token)
    {
        if(!double.IsFinite(project.MusicStart)||project.MusicStart<0||project.MusicStart+project.Duration>300)throw new ArgumentException("Passage musical invalide.");
        var shots=RenderTimeline.Build(project);
        if(project.Drop is { } drop&&(drop.Target!=RenderTimeline.DropTarget(project,drop.Target.Shot)||!File.Exists(drop.FullPng)||!File.Exists(drop.HiddenPng)))
            throw new InvalidOperationException("Références Viewmodel Drop absentes ou timeline modifiée.");
        string root=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ClipForge","EditCaptureCache");
        string hash=await CaptureCache.HashAsync(project.Demo,token);
        string[] videos=new string[shots.Length];
        // Resolve an entire plan using one capture profile; never silently mix profiles.
        bool found=false;
        foreach(var profile in new[]{new CacheProfile(1920,1080),new CacheProfile(2560,1440),new CacheProfile(1280,720)})
        {
            var cache=new CaptureCache(root,hash,profile);
            bool ok=true;
            for(int i=0;i<shots.Length;i++)
            {
                if(!await cache.IsReadyAsync(shots[i].Segment,token)){ok=false;break;}
                videos[i]=cache.Video(shots[i].Segment);
            }
            if(ok){found=true;break;}
        }
        if(!found)throw new InvalidOperationException("Captures manquantes : prépare et génère exactement les mêmes actions avec F8.");
        string exe=Path.Combine(AppContext.BaseDirectory,"NativeCore","EsaltEditRender.exe");
        if(!File.Exists(exe))throw new FileNotFoundException("Worker de rendu natif absent.",exe);
        string pcm=Path.Combine(Path.GetTempPath(),"esalt-edit-"+Guid.NewGuid().ToString("N")+".pcm");
        string pending=Path.Combine(Path.GetDirectoryName(Path.GetFullPath(output))!,"esalt-edit-"+Guid.NewGuid().ToString("N")+".mp4");
        try
        {
            status("Mixage musique et gameplay…");
            await Task.Run(()=>Mix(project,shots,videos,pcm,token),token);
            var psi=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,RedirectStandardError=true,RedirectStandardOutput=true};
            string N(double d)=>d.ToString("R",CultureInfo.InvariantCulture);
            foreach(string x in new[]{pending,pcm,shots[^1].End.ToString(CultureInfo.InvariantCulture),Math.Max(0,Array.IndexOf(new[]{"Clean","Smooth","Aggressive","Cinematic","Phonk","Emotional"},project.Preset)).ToString(CultureInfo.InvariantCulture)})psi.ArgumentList.Add(x);
            psi.ArgumentList.Add("--beats");
            psi.ArgumentList.Add(N(project.BeatFrames.Length));
            foreach(int frame in project.BeatFrames)psi.ArgumentList.Add(N(frame));
            if(project.Drop is { } d)
                foreach(string x in new[]{"--drop",N(d.Target.Shot),N(d.Target.Frames),d.FullPng,d.HiddenPng})psi.ArgumentList.Add(x);
            for(int i=0;i<shots.Length;i++)
            {
                var s=shots[i];
                foreach(string x in new[]{videos[i],N(s.First),N(s.Impact),N(s.End),N(s.Before),N(s.Kill),N(s.After)})psi.ArgumentList.Add(x);
            }
            using var process=Process.Start(psi)??throw new InvalidOperationException("Impossible de lancer le rendu natif.");
            var stderr=BoundedToolOutput.ReadAsync(process.StandardError,16384,keepTail:true);
            bool saved=false;
            using var limit=CancellationTokenSource.CreateLinkedTokenSource(token);limit.CancelAfter(TimeSpan.FromMinutes(15));
            try
            {
                while(await process.StandardOutput.ReadLineAsync(limit.Token) is { } line)
                {
                    if(line=="SAVED")saved=true;
                    else if(line.StartsWith("PROGRESS ",StringComparison.Ordinal))status($"Rendu GPU · {project.Preset} · "+line[9..].Replace(' ','/')+" images");
                }
                await process.WaitForExitAsync(limit.Token);
                if(process.ExitCode!=0||!saved||!File.Exists(pending)||new FileInfo(pending).Length==0)
                {
                    var lines=(await stderr).Text.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries);
                    var reason=lines.LastOrDefault(line=>!line.StartsWith("Edit decode:",StringComparison.Ordinal));
                    throw new InvalidOperationException("Rendu natif : "+(reason??$"sortie {process.ExitCode}, voir capture.log"));
                }
                token.ThrowIfCancellationRequested();File.Move(pending,output,false);
            }
            finally
            {
                if(!process.HasExited)process.Kill(true);
                await process.WaitForExitAsync();CaptureDiagnostics.Write("Edit render: "+(await stderr).Text);
            }
        }
        finally
        {
            foreach(var path in new[]{pcm,pending,pending+".partial.mp4"})try{File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }
}
