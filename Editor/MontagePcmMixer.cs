using System.Runtime.InteropServices;
using System.IO;
namespace ClipForge.Editor;

internal sealed class MontagePcmMixer
{
    internal sealed record Input(Stream Stream, Func<float> Gain);
    internal sealed record Overlay(Stream Stream, long StartFrame, Func<float> Gain);
    private readonly (long Start, long Length)[] _parts;
    private readonly Input[] _inputs;
    private readonly Overlay[] _sounds;
    private readonly long _total;
    private long _position;
    private float[] _scratch = [];
    private float _limiter = 1;
    internal static long Frames(double seconds) => (long)Math.Round(seconds * 48000);
    internal MontagePcmMixer(IEnumerable<VideoPart> parts, IEnumerable<Input> inputs, IEnumerable<Overlay> sounds, double position)
    {
        _parts = parts.Select(p => (Frames(p.Start), Frames(p.End) - Frames(p.Start))).ToArray();
        _inputs = inputs.ToArray(); _sounds = sounds.ToArray();
        _total = _parts.Sum(p => p.Length); _position = Math.Clamp(Frames(position), 0, _total);
    }
    private void Mix(Stream input, long source, Span<float> target, float gain)
    {
        if (gain == 0 || target.Length == 0 || source < 0) return;
        long offset = source * 8;
        if (offset >= input.Length) return;
        int available = (int)Math.Min(target.Length * 4L, input.Length - offset);
        available -= available % 8;
        if (available == 0) return;
        if (_scratch.Length < target.Length) _scratch = new float[target.Length];
        var scratch = _scratch.AsSpan(0, available / 4);
        input.Position = offset;
        int bytes = input.ReadAtLeast(MemoryMarshal.AsBytes(scratch), available, false);
        for (int i = 0; i < bytes / 4; i++) target[i] += scratch[i] * gain;
    }
    internal int Read(Span<float> output)
    {
        output.Clear();
        int frames = output.Length / 2;
        long start = _position, end = Math.Min(_total, start + frames), boundary = 0;
        foreach (var part in _parts)
        {
            long next = boundary + part.Length;
            long a = Math.Max(start, boundary), b = Math.Min(end, next);
            if (a < b)
            {
                var chunk = output.Slice((int)((a-start)*2), (int)((b-a)*2));
                foreach (var input in _inputs) Mix(input.Stream, part.Start+a-boundary, chunk, input.Gain());
            }
            boundary = next;
            if (boundary >= end) break;
        }
        foreach (var sound in _sounds)
        {
            long a = Math.Max(start,sound.StartFrame), b = Math.Min(end,sound.StartFrame+sound.Stream.Length/8);
            if (a < b) Mix(sound.Stream,a-sound.StartFrame,output.Slice((int)((a-start)*2),(int)((b-a)*2)),sound.Gain());
        }
        for (int i=0;i+1<output.Length;i+=2)
        {
            float l=float.IsFinite(output[i])?output[i]:0,r=float.IsFinite(output[i+1])?output[i+1]:0;
            float peak=Math.Max(Math.Abs(l),Math.Abs(r));
            _limiter=Math.Min(peak>.95f?.95f/peak:1,_limiter+(1-_limiter)*.0002083f);
            output[i]=l*_limiter; output[i+1]=r*_limiter;
        }
        _position=Math.Min(_total,start+frames);
        return output.Length;
    }
}
