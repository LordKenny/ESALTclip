using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace ClipForge.EditMaker;

internal sealed record CacheProfile(int Width,int Height,int Fps=60,int Qp=23,string Engine="WGC-NVENC-v1");
internal sealed record CachedCapture(string Key,long Bytes,string Sha256,bool PovVerified,string Engine);
internal sealed class CaptureCache
{
    private readonly string _directory;
    private readonly CacheProfile _profile;
    internal CaptureCache(string root,string demoHash,CacheProfile profile)
    {
        if(demoHash.Length!=64||demoHash.Any(c=>!Uri.IsHexDigit(c)))throw new ArgumentException("Invalid demo hash.");
        _directory=Path.Combine(root,demoHash.ToUpperInvariant());_profile=profile;
        Directory.CreateDirectory(_directory);
    }
    internal static async Task<string> HashAsync(string path,CancellationToken token)
    {
        await using var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read,128*1024,true);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream,token));
    }
    internal string Key(EditSegment segment)
    {
        if(segment.StartTick<0||segment.EndTick<=segment.StartTick||!double.IsFinite(segment.TickRate)||segment.TickRate<16||segment.TickRate>256)
            throw new ArgumentException("Invalid segment.");
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new{segment.PlayerId,segment.Round,segment.StartTick,segment.EndTick,segment.TickRate,Profile=_profile})));
    }
    internal string Video(EditSegment segment)=>Path.Combine(_directory,Key(segment)+".mp4");
    internal string Temporary(EditSegment segment)=>Path.Combine(_directory,Key(segment)+"."+Guid.NewGuid().ToString("N")+".pending.mp4");
    internal async Task<bool> IsReadyAsync(EditSegment segment,CancellationToken token)
    {
        string key=Key(segment),video=Video(segment);
        try
        {
            if(!File.Exists(video)||!File.Exists(video+".json"))return false;
            var metadata=JsonSerializer.Deserialize<CachedCapture>(await File.ReadAllTextAsync(video+".json",token));
            return metadata is not null&&metadata.Key==key&&metadata.Engine==_profile.Engine&&metadata.Bytes>0&&
                new FileInfo(video).Length==metadata.Bytes&&metadata.Sha256==await HashAsync(video,token);
        }
        catch(IOException){return false;}catch(JsonException){return false;}catch(UnauthorizedAccessException){return false;}
    }
    internal async Task CommitAsync(EditSegment segment,string pending,bool povVerified,CancellationToken token)
    {
        string video=Video(segment);
        if(!string.Equals(Path.GetDirectoryName(Path.GetFullPath(pending)),Path.GetFullPath(_directory),StringComparison.OrdinalIgnoreCase)||
           !Path.GetFileName(pending).StartsWith(Key(segment)+".",StringComparison.Ordinal)||!pending.EndsWith(".pending.mp4",StringComparison.Ordinal))
            throw new ArgumentException("Invalid temporary capture path.");
        long bytes=new FileInfo(pending).Length;if(bytes<=0)throw new IOException("Empty capture.");
        string hash=await HashAsync(pending,token);
        string manifest=video+".json."+Guid.NewGuid().ToString("N")+".tmp";
        try
        {
            await File.WriteAllTextAsync(manifest,JsonSerializer.Serialize(new CachedCapture(Key(segment),bytes,hash,povVerified,_profile.Engine)),token);
            token.ThrowIfCancellationRequested();
            // Manifest last: interruption leaves no entry accepted unless bytes and hash match.
            File.Move(pending,video,true);File.Move(manifest,video+".json",true);
        }
        finally{File.Delete(manifest);}
    }
}
