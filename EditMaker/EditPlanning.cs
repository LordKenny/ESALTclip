namespace ClipForge.EditMaker;

internal sealed record EditKill(int Tick,string Weapon,bool Headshot,bool Smoke,bool Wallbang,bool NoScope);
internal sealed record EditAction(string PlayerId,string Player,int Round,double TickRate,EditKill[] Kills);
internal sealed record EditSegment(string PlayerId,int Round,int StartTick,int EndTick,double TickRate,int[] KillTicks);
internal sealed record RankedAction(EditAction Action,double Score,string[] Tags);
internal sealed record MusicMarker(double Seconds,double Strength,double Bass);
internal sealed record MusicAnalysis(double? Bpm,MusicMarker[] Onsets,double[] Beats);
internal sealed record EditClip(string PlayerId,int Round,int StartTick,int EndTick,int KillTick,double TickRate,double Start,double Duration,double Impact,double Speed,string Effect);
internal sealed record EditProject(int Schema,string Demo,string Music,double MusicStart,double Duration,string Preset,EditSegment[] CapturePlan,EditClip[] Timeline)
{
    public ViewmodelDropSpec? Drop {get;init;}
    public int[] BeatFrames {get;init;}=[];
}
internal sealed record ViewmodelDropTarget(int Shot,int Frames,int Tick,string PlayerId,int Round);
internal sealed record ViewmodelDropSpec(ViewmodelDropTarget Target,string FullPng,string HiddenPng);

internal static class EditPlanning
{
    internal static RankedAction Rank(EditAction a)
    {
        if(a.Kills.Length==0 || !double.IsFinite(a.TickRate) || a.TickRate<16 || a.TickRate>256)
            throw new ArgumentException("Action invalide.");
        var k=a.Kills.OrderBy(x=>x.Tick).ToArray();
        if(k[0].Tick<0 || k[^1].Tick>int.MaxValue-2048)throw new ArgumentException("Ticks invalides.");
        var tags=new List<string>{$"{k.Length}K"};
        if(k.Any(x=>x.Headshot))tags.Add("Headshot");
        if(k.Any(x=>x.Smoke))tags.Add("Smoke");
        if(k.Any(x=>x.Wallbang))tags.Add("Wallbang");
        if(k.Any(x=>x.NoScope))tags.Add("Noscope");
        if(k.Any(x=>x.Weapon.Contains("knife",StringComparison.OrdinalIgnoreCase)))tags.Add("Knife");
        if(k.Any(x=>x.Weapon.Contains("zeus",StringComparison.OrdinalIgnoreCase)||x.Weapon.Contains("taser",StringComparison.OrdinalIgnoreCase)))tags.Add("Zeus");
        if(k.Any(x=>x.Weapon.Contains("grenade",StringComparison.OrdinalIgnoreCase)))tags.Add("Grenade");
        double speed=k.Length<2?0:Math.Min(15,20*(k.Length-1)/Math.Max(1,(k[^1].Tick-k[0].Tick)/a.TickRate));
        double score=k.Length*20+speed+k.Sum(x=>(x.Headshot?3:0)+(x.Smoke?8:0)+(x.Wallbang?6:0)+(x.NoScope?8:0));
        return new(a,Math.Round(score,2),tags.ToArray());
    }
    internal static EditSegment[] CapturePlan(IEnumerable<RankedAction> actions)
    {
        var segments=new List<EditSegment>();
        foreach(var group in actions.GroupBy(x=>(x.Action.PlayerId,x.Action.Round,x.Action.TickRate)))
        {
            double rate=group.Key.TickRate;
            int pre=(int)Math.Ceiling(2.5*rate),post=(int)Math.Ceiling(2*rate);
            EditSegment? current=null;
            foreach(int tick in group.SelectMany(x=>x.Action.Kills).Select(k=>k.Tick).Distinct().Order())
            {
                int start=Math.Max(0,tick-pre),end=checked(tick+post);
                if(current is not null && start<=current.EndTick)
                    current=current with{EndTick=Math.Max(end,current.EndTick),KillTicks=[..current.KillTicks,tick]};
                else {if(current is not null)segments.Add(current);current=new(group.Key.PlayerId,group.Key.Round,start,end,rate,[tick]);}
            }
            if(current is not null)segments.Add(current);
        }
        return segments.OrderBy(s=>s.StartTick).ThenBy(s=>s.PlayerId,StringComparer.Ordinal).ToArray();
    }
    internal static EditClip[] Timeline(IEnumerable<RankedAction> actions,MusicAnalysis music,double offset,double duration,string preset)
    {
        if(!double.IsFinite(offset)||offset<0||!double.IsFinite(duration)||duration<15||duration>30)throw new ArgumentException("Durée ou offset invalide.");
        var candidates=actions.OrderByDescending(a=>a.Score).SelectMany(a=>a.Action.Kills.OrderBy(k=>k.Tick).Select(k=>(A:a.Action,K:k))).DistinctBy(x=>(x.A.PlayerId,x.A.Round,x.K.Tick)).ToArray();
        var beats=music.Beats.Concat(music.Onsets.Select(x=>x.Seconds)).Where(t=>double.IsFinite(t)&&t>=offset+1.25&&t<=offset+duration-1.25).Select(t=>t-offset).Distinct().Order().ToArray();
        if(candidates.Length<3||beats.Length<3)throw new InvalidOperationException("Au moins trois kills et trois marqueurs musicaux sont requis.");
        int n=Math.Min(candidates.Length,Math.Clamp((int)(duration/4),3,7));
        var result=new List<EditClip>(); double lastEnd=0;
        for(int i=0;i<n;i++)
        {
            var c=candidates[i];double ideal=(i+0.5)*duration/n;
            var options=beats.Where(b=>b>=lastEnd+1.1&&b<=duration-1.1-(n-i-1)*2.3).OrderBy(b=>Math.Abs(b-ideal)).ToArray();
            if(options.Length==0)break;
            double impact=options[0],start=impact-1.1,end=impact+1.1;
            int before=(int)Math.Round(c.A.TickRate*1.1),after=before;
            result.Add(new(c.A.PlayerId,c.A.Round,Math.Max(0,c.K.Tick-before),checked(c.K.Tick+after),c.K.Tick,c.A.TickRate,start,end-start,impact,1,preset=="Clean"?"None":"Impact"));
            lastEnd=end;
        }
        if(result.Count<3)throw new InvalidOperationException("Pas assez de marqueurs espacés pour un montage.");
        return result.ToArray();
    }

    // Keep beat events on the same 60 fps clock as video and music. Prefer the
    // detected beat grid, falling back to spaced onsets when no BPM is known.
    internal static int[] BeatFrames(MusicAnalysis music,double offset,double duration)
    {
        int frameCount=checked((int)Math.Round(duration*60));
        IEnumerable<double> times=music.Beats.Length>0?music.Beats:music.Onsets.Select(x=>x.Seconds);
        var frames=times.Where(t=>double.IsFinite(t)&&t>=offset&&t<offset+duration)
            .Select(t=>(int)Math.Round((t-offset)*60)).Where(f=>f>=0&&f<frameCount).Distinct().Order();
        var result=new List<int>();
        foreach(int frame in frames)
            if(result.Count==0||frame-result[^1]>=14)result.Add(frame);
        return result.ToArray();
    }
}
