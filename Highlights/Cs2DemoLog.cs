using System.Text.RegularExpressions;

namespace ClipForge.Highlights;

internal static class Cs2DemoLog
{
    private static readonly Regex TickPattern=new(
        @"(?:Currently\s+playing\s+(?<tick>\d+)\s+of\s+\d+\s+ticks|(?:Current\s+(?:demo\s+)?tick|Playback\s+tick)\s*[:=]\s*(?<tick>\d+))",
        RegexOptions.IgnoreCase|RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(150));
    internal static int? ReadTick(string text)
    {
        var matches=TickPattern.Matches(text);
        for(int i=matches.Count-1;i>=0;i--)
            if(int.TryParse(matches[i].Groups["tick"].Value,out int tick))return tick;
        return null;
    }
}
