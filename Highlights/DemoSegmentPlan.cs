namespace ClipForge.Highlights;

internal sealed record DemoSegment(int StartTick,int EndTick,double TickRate)
{
    public double Duration => (EndTick-StartTick)/TickRate;
}
internal static class DemoSegmentPlan
{
    internal static DemoSegment[] Build(DemoAction action)
    {
        double rate=action.TickRate;
        if(!double.IsFinite(rate)||rate<16||rate>256||action.KillTicks is null||
           action.KillTicks.Length!=action.Kills||action.KillTicks.Length<2)
            throw new InvalidOperationException("Réimporte la démo : les ticks détaillés sont nécessaires.");
        var ticks=action.KillTicks.OrderBy(t=>t).ToArray();
        if(ticks[0]<0||ticks[^1]>int.MaxValue-2048)throw new InvalidOperationException("Ticks invalides.");
        // Short montage windows: no long idle padding between kills.
        int pre=(int)Math.Ceiling(rate*1.5),post=(int)Math.Ceiling(rate*0.8),merge=(int)Math.Floor(rate*0.25);
        var list=new List<DemoSegment>();
        foreach(int tick in ticks)
        {
            int start=Math.Max(0,tick-pre),end=tick+post;
            if(list.Count>0&&start<=list[^1].EndTick+merge)
                list[^1]=list[^1] with {EndTick=Math.Max(end,list[^1].EndTick)};
            else list.Add(new(start,end,rate));
        }
        if(list.Any(a=>a.Duration>180))throw new InvalidOperationException("Séquence trop longue.");
        return list.ToArray();
    }
}
