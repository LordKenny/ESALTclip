namespace ClipForge.Highlights;

internal static class DemoKillfeedTiming
{
    internal static double Start(int tick,DemoSegment[] segments)
    {
        double elapsed=0;
        foreach(var segment in segments)
        {
            if(tick>=segment.StartTick&&tick<segment.EndTick)
                return elapsed+(tick-segment.StartTick)/segment.TickRate;
            elapsed+=segment.Duration;
        }
        throw new InvalidOperationException("Élimination en dehors du montage.");
    }
}
