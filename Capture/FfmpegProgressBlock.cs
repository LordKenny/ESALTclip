using System.Text;
namespace ClipForge.Capture;
internal sealed class FfmpegProgressBlock
{
    private readonly StringBuilder _line=new(160);
    internal string? Push(string line)
    {
        if(line.StartsWith("progress=",StringComparison.Ordinal))
        {
            string? report=_line.Length==0?null:"Progress: "+_line.ToString();
            _line.Clear();
            return report;
        }
        if(_line.Length<1024&&(line.StartsWith("frame=",StringComparison.Ordinal)||line.StartsWith("fps=",StringComparison.Ordinal)||line.StartsWith("dup_frames=",StringComparison.Ordinal)||line.StartsWith("drop_frames=",StringComparison.Ordinal)||line.StartsWith("speed=",StringComparison.Ordinal)||line.StartsWith("out_time=",StringComparison.Ordinal)))
        {
            if(_line.Length>0)_line.Append("; ");
            _line.Append(line.AsSpan(0,Math.Min(256,line.Length)));
        }
        return null;
    }
}
