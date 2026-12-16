namespace ClipForge.EditMaker;

internal sealed record RenderShot(EditSegment Segment,int First,int Impact,int End,double Before,double Kill,double After)
{
    internal double Source(double frame)=>frame<=Impact
        ? Before+(Kill-Before)*(frame-First)/(Impact-First)
        : Kill+(After-Kill)*(frame-Impact)/(End-Impact);
}
internal static class RenderTimeline
{
    internal const int Fps=60;
    internal static ViewmodelDropTarget DropTarget(EditProject project,int shotIndex)
    {
        var shots=Build(project);
        if(shotIndex<0||shotIndex>=shots.Length-1)throw new ArgumentException("Choisis un plan avant le dernier.");
        var shot=shots[shotIndex];
        int frames=Math.Min(36,shot.End-shot.Impact-6);
        if(frames<15)throw new InvalidOperationException("Pas assez de temps après le kill pour la transition.");
        int tick=checked(shot.Segment.StartTick+(int)Math.Round(shot.Source(shot.End-frames)*shot.Segment.TickRate));
        return new(shotIndex,frames,tick,shot.Segment.PlayerId,shot.Segment.Round);
    }
    internal static RenderShot[] Build(EditProject project)
    {
        if(project.Duration<15||project.Duration>30||!double.IsFinite(project.Duration))throw new ArgumentException("Durée invalide.");
        int frames=(int)Math.Round(project.Duration*Fps);
        var clips=project.Timeline.OrderBy(x=>x.Impact).ToArray();
        if(clips.Length<3||clips.Length>12)throw new InvalidOperationException("Trois impacts minimum.");
        var impacts=clips.Select(c=>checked((int)Math.Round(c.Impact*Fps))).ToArray();
        var shots=new List<RenderShot>();
        int first=0;
        for(int i=0;i<clips.Length;i++)
        {
            var c=clips[i];
            int impact=impacts[i],end=i==clips.Length-1?frames:(impact+impacts[i+1])/2;
            if(impact-first<15||end-impact<15)throw new InvalidOperationException("Impacts trop rapprochés.");
            var s=project.CapturePlan.FirstOrDefault(x=>x.PlayerId==c.PlayerId&&x.Round==c.Round&&x.TickRate==c.TickRate&&x.StartTick<=c.KillTick&&x.EndTick>=c.KillTick)
                ??throw new InvalidOperationException("Capture source manquante.");
            double kill=(c.KillTick-s.StartTick)/s.TickRate;
            double sourceEnd=(s.EndTick-s.StartTick)/s.TickRate;
            double before=Math.Max(0,kill-Math.Min(2.4,(impact-first)/(double)Fps));
            double after=Math.Min(sourceEnd-2.0/Fps,kill+Math.Min(1.8,(end-impact)/(double)Fps));
            if(kill-before<.1||after-kill<.1)throw new InvalidOperationException("Marge source insuffisante.");
            shots.Add(new(s,first,impact,end,before,kill,after));first=end;
        }
        return shots.ToArray();
    }
}
