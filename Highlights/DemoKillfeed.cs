using System.Globalization;
using System.Text;

namespace ClipForge.Highlights;

// Offline overlay: timestamps use the exported montage timeline, not the
// skipped demo time. One ASS event per kill remains visible until export end.
internal static class DemoKillfeed
{
    private static string Time(double seconds)
    {
        long cs=Math.Max(0,(long)Math.Ceiling(seconds*100-0.000001));
        return FormattableString.Invariant($"{cs/360000}:{cs/6000%60:00}:{cs/100%60:00}.{cs%100:00}");
    }

    private static string Text(string? value,int limit)
    {
        string safe=new string((value??"").Where(c=>!char.IsControl(c)).ToArray())
            .Replace('\\','＼').Replace('{','｛').Replace('}','｝').Trim();
        if(safe.Length>limit)
        {
            int end=limit-1;
            if(char.IsHighSurrogate(safe[end-1]))end--;
            safe=safe[..end]+"…";
        }
        return safe.Length==0?"?":safe;
    }

    internal static string Build(string player,DemoKillNotice[] kills,DemoSegment[] segments)
    {
        double duration=segments.Sum(s=>s.Duration);
        var b=new StringBuilder("""
[Script Info]
ScriptType: v4.00+
PlayResX: 1920
PlayResY: 1080
WrapStyle: 2
ScaledBorderAndShadow: yes
[V4+ Styles]
Format: Name, Fontname, Fontsize, PrimaryColour, SecondaryColour, OutlineColour, BackColour, Bold, Italic, Underline, StrikeOut, ScaleX, ScaleY, Spacing, Angle, BorderStyle, Outline, Shadow, Alignment, MarginL, MarginR, MarginV, Encoding
Style: Kill,Segoe UI,23,&H00FFFFFF,&H00FFFFFF,&H30201B19,&H30201B19,-1,0,0,0,100,100,0,0,3,5,0,9,20,20,20,1
[Events]
Format: Layer, Start, End, Style, Name, MarginL, MarginR, MarginV, Effect, Text
""");
        b.AppendLine();
        int row=0;
        foreach(var kill in kills.OrderBy(k=>k.Tick))
        {
            double elapsed=0;
            double? start=null;
            foreach(var segment in segments)
            {
                if(kill.Tick>=segment.StartTick&&kill.Tick<segment.EndTick)
                {
                    start=elapsed+(kill.Tick-segment.StartTick)/segment.TickRate;
                    break;
                }
                elapsed+=segment.Duration;
            }
            if(start is null||start.Value>=duration)continue;
            // Keep each entry anchored so the stack never jumps between cuts.
            int y=26+34*row++;
            string label=@"{\an9\pos(1885,"+y.ToString(CultureInfo.InvariantCulture)+@")\c&HE6B77D&}"+
                Text(player,28)+@"{\c&HFFFFFF&}\h\h"+Text(kill.Weapon,24)+(kill.Headshot?"  HS":"")+
                @"\h\h{\c&H78C8F5&}"+Text(kill.Victim,28);
            b.AppendLine("Dialogue: 0,"+Time(start.Value)+","+Time(duration)+",Kill,,0,0,0,,"+label);
        }
        return b.ToString();
    }
}
