using System.Globalization;
using System.IO;

namespace ClipForge.Editor;

internal sealed record VideoPart(double Start, double End)
{
    internal double Length => End - Start;
}

internal sealed record SoundLayer(string File, double Start, double Gain, bool RawPcm = false);
internal sealed record SourceTrack(string File, double Gain);

internal sealed class MontageEdit
{
    internal const int MaxParts = 32;
    internal const int MaxSounds = 8;
    private readonly double _duration;
    internal const int MaxUndo = 128;
    private readonly LinkedList<(VideoPart[] Parts, SoundLayer[] Sounds)> _undo = new();
    private List<VideoPart> _parts;
    private List<SoundLayer> _sounds = new();
    internal IReadOnlyList<VideoPart> Parts => _parts;
    internal IReadOnlyList<SoundLayer> Sounds => _sounds;
    internal double Duration => _parts.Sum(p => p.Length);
    internal bool CanUndo => _undo.Count != 0;
    internal MontageEdit(double duration)
    {
        if (!double.IsFinite(duration) || duration < 0.1 || duration > 86400)
            throw new ArgumentOutOfRangeException(nameof(duration));
        _duration = duration;
        _parts = [new(0, duration)];
    }

    private void Remember()
    {
        _undo.AddLast((_parts.ToArray(), _sounds.ToArray()));
        if (_undo.Count > MaxUndo) _undo.RemoveFirst();
    }

    // Audio files still reachable through Undo must not be deleted.
    internal HashSet<string> ReferencedSoundFiles()
    {
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var sound in _sounds) files.Add(sound.File);
        foreach (var state in _undo)
            foreach (var sound in state.Sounds) files.Add(sound.File);
        return files;
    }

    internal (int Index, double Offset) Locate(double position)
    {
        double remaining = Math.Clamp(position, 0, Duration);
        for (int i = 0; i < _parts.Count; i++)
        {
            if (remaining < _parts[i].Length || i == _parts.Count - 1)
                return (i, Math.Min(remaining, _parts[i].Length));
            remaining -= _parts[i].Length;
        }
        throw new InvalidOperationException();
    }

    internal double SourceTime(double position)
    {
        var (i, offset) = Locate(position);
        return _parts[i].Start + offset;
    }

    internal double PartStart(int index) => _parts.Take(index).Sum(p => p.Length);

    internal bool Split(double position)
    {
        if (!double.IsFinite(position) || _parts.Count >= MaxParts) return false;
        var (i, offset) = Locate(position);
        var p = _parts[i];
        if (offset < .1 || p.Length - offset < .1) return false;
        Remember();
        _parts[i] = new(p.Start, p.Start + offset);
        _parts.Insert(i + 1, new(p.Start + offset, p.End));
        return true;
    }

    internal bool Remove(int index)
    {
        if (_parts.Count <= 1 || index < 0 || index >= _parts.Count) return false;
        double start = PartStart(index), end = start + _parts[index].Length;
        Remember();
        _parts.RemoveAt(index);
        // Keep sounds aligned to the retained footage. A sound starting in the
        // deleted section moves to the cut; sounds after it shift left.
        _sounds = _sounds.Select(s => s with
        {
            Start = s.Start >= end ? s.Start - (end - start) : s.Start >= start ? start : s.Start
        }).Where(s => s.Start < Duration).ToList();
        return true;
    }

    // Ripple trim: remove only material inside the selected source segment.
    internal bool Trim(int index, bool left, double amount)
    {
        if (index < 0 || index >= _parts.Count || !double.IsFinite(amount) ||
            amount < .025 || _parts[index].Length - amount < .1) return false;
        var p = _parts[index];
        double start = PartStart(index) + (left ? 0 : p.Length - amount);
        double end = start + amount;
        Remember();
        _parts[index] = left ? new(p.Start + amount, p.End) : new(p.Start, p.End - amount);
        _sounds = _sounds.Select(s => s with
        {
            Start = s.Start >= end ? s.Start - amount : s.Start >= start ? start : s.Start
        }).Where(s => s.Start < Duration).ToList();
        return true;
    }

    internal bool AddSound(string file, double position)
    {
        if (_sounds.Count >= MaxSounds || string.IsNullOrWhiteSpace(file) ||
            !double.IsFinite(position) || position < 0 || position >= Duration) return false;
        Remember();
        _sounds.Add(new(file, position, .65));
        return true;
    }

    internal bool SetSound(int index, double start, double gain)
    {
        if (index < 0 || index >= _sounds.Count || !double.IsFinite(start) || !double.IsFinite(gain) ||
            start < 0 || start >= Duration || gain < 0 || gain > 2) return false;
        if (_sounds[index].Start == start && _sounds[index].Gain == gain) return true;
        Remember();
        _sounds[index] = _sounds[index] with { Start = start, Gain = gain };
        return true;
    }

    internal void RemoveSound(int index)
    {
        if (index < 0 || index >= _sounds.Count) return;
        Remember();
        _sounds.RemoveAt(index);
    }

    internal void Undo()
    {
        if (_undo.Last is not { } last) return;
        var previous = last.Value;
        _undo.RemoveLast();
        _parts = previous.Parts.ToList();
        _sounds = previous.Sounds.ToList();
    }

    internal void Reset()
    {
        Remember();
        _parts = [new(0, _duration)];
        _sounds.Clear();
    }
}

internal static class MontageRender
{
    private static string N(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);

    // All paths are separate arguments, never interpolated into a shell or filter.
    // Source audio is the independent PCM cache with the library's gain settings.
    internal static List<string> Build(string video, IReadOnlyList<SourceTrack> tracks,
        IReadOnlyList<VideoPart> parts, IReadOnlyList<SoundLayer> sounds, string output,
        bool preview = false)
    {
        if (parts.Count is < 1 or > MontageEdit.MaxParts || sounds.Count > MontageEdit.MaxSounds ||
            parts.Any(p => !double.IsFinite(p.Start) || !double.IsFinite(p.End) || p.Start < 0 || p.Length < .099) ||
            tracks.Any(t => !double.IsFinite(t.Gain) || t.Gain < 0 || t.Gain > 2))
            throw new ArgumentException("Montage invalide.");
        double total = parts.Sum(p => p.Length), sourceEnd = parts.Max(p => p.End);
        if (!double.IsFinite(total) || total > 86400 || sounds.Any(s =>
            !double.IsFinite(s.Start) || s.Start < 0 || s.Start >= total ||
            !double.IsFinite(s.Gain) || s.Gain < 0 || s.Gain > 2))
            throw new ArgumentException("Piste audio invalide.");

        var args = new List<string> { "-hide_banner", "-loglevel", "error", "-nostdin", "-y", "-threads", "2", "-i", video };
        var f = new List<string>();
        var mixInputs = new List<string>();
        for (int i = 0; i < tracks.Count; i++)
        {
            args.AddRange(["-f", "f32le", "-ar", "48000", "-ac", "2", "-i", tracks[i].File]);
            f.Add($"[{i + 1}:a:0]volume={N(tracks[i].Gain)},apad,atrim=duration={N(sourceEnd)},asetpts=PTS-STARTPTS[t{i}]");
            mixInputs.Add($"[t{i}]");
        }
        if (tracks.Count == 0)
            f.Add($"anullsrc=r=48000:cl=stereo,atrim=duration={N(sourceEnd)}[base]");
        else
            f.Add(string.Concat(mixInputs) + $"amix=inputs={tracks.Count}:normalize=0:duration=longest[base]");

        string videoPrep = "[0:v:0]setpts=PTS-STARTPTS,setsar=1,scale=trunc(iw/2)*2:trunc(ih/2)*2";
        if (preview) videoPrep += ",scale=w='min(iw,960)':h=-2";
        if (parts.Count > 1)
        {
            f.Add(videoPrep + $",split={parts.Count}" + string.Concat(Enumerable.Range(0, parts.Count).Select(i => $"[vsrc{i}]")));
            f.Add($"[base]asplit={parts.Count}" + string.Concat(Enumerable.Range(0, parts.Count).Select(i => $"[asrc{i}]")));
        }
        else f.Add(videoPrep + "[vsrc0]");

        for (int i = 0; i < parts.Count; i++)
        {
            var p = parts[i];
            f.Add($"[vsrc{i}]trim=start={N(p.Start)}:end={N(p.End)},setpts=PTS-STARTPTS[v{i}]");
            string audio = parts.Count == 1 ? "[base]" : $"[asrc{i}]";
            f.Add($"{audio}atrim=start={N(p.Start)}:end={N(p.End)},asetpts=PTS-STARTPTS[a{i}]");
        }
        string videoLabel, audioLabel;
        if (parts.Count > 1)
        {
            f.Add(string.Concat(Enumerable.Range(0, parts.Count).Select(i => $"[v{i}]")) + $"concat=n={parts.Count}:v=1:a=0[video]");
            f.Add(string.Concat(Enumerable.Range(0, parts.Count).Select(i => $"[a{i}]")) + $"concat=n={parts.Count}:v=0:a=1[cutaudio]");
            videoLabel = "[video]"; audioLabel = "[cutaudio]";
        }
        else { videoLabel = "[v0]"; audioLabel = "[a0]"; }

        var layers = new List<string> { audioLabel };
        for (int i = 0; i < sounds.Count; i++)
        {
            var s = sounds[i];
            if (s.RawPcm) args.AddRange(["-f", "f32le", "-ar", "48000", "-ac", "2"]);
            args.AddRange(["-i", s.File]);
            int input = tracks.Count + 1 + i;
            long delay = (long)Math.Round(s.Start * 1000);
            f.Add($"[{input}:a:0]aresample=48000,aformat=sample_fmts=fltp:channel_layouts=stereo,asetpts=PTS-STARTPTS,atrim=duration={N(total - s.Start)},volume={N(s.Gain)},adelay={delay}:all=1,apad,atrim=duration={N(total)}[s{i}]");
            layers.Add($"[s{i}]");
        }
        f.Add(string.Concat(layers) + $"amix=inputs={layers.Count}:normalize=0:duration=longest,alimiter=limit=0.95:level=0:latency=1,apad,atrim=duration={N(total)}[mix]");
        args.AddRange(["-filter_complex_threads", "2", "-filter_complex", string.Join(";", f),
            "-map", videoLabel, "-map", "[mix]", "-c:v", "libx264",
            "-preset", preview ? "ultrafast" : "veryfast", "-threads:v", "2", "-crf", preview ? "28" : "20",
            "-pix_fmt", "yuv420p", "-c:a", "aac", "-b:a", "256k", "-ar", "48000", "-ac", "2",
            "-t", N(total), "-movflags", "+faststart", "-f", "mp4", output]);
        return args;
    }
}
