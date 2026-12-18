using ClipForge.EditMaker;
static void Check(bool value,string label){if(!value)throw new Exception(label);}
var a=EditPlanning.Rank(new("p","Player",1,64,[new(640,"AK",true,false,false,false),new(720,"AK",false,true,false,false)]));
var b=EditPlanning.Rank(new("p","Player",2,64,[new(1500,"AWP",true,false,true,true)]));
Check(a.Tags.Contains("Smoke")&&b.Tags.Contains("Noscope")&&a.Score>b.Score,"rank");
var plan=EditPlanning.CapturePlan([a,b,a]);
Check(plan.Length==2&&plan[0].KillTicks.Length==2&&plan[0].StartTick==480,"merge/dedupe");
var markers=new MusicAnalysis(120,[],Enumerable.Range(0,40).Select(i=>i*.5).ToArray());
var timeline=EditPlanning.Timeline([a,b],markers,0,15,"Clean");
Check(timeline.Length==3&&timeline.All(x=>markers.Beats.Contains(x.Impact)&&x.Start>=0&&x.Start+x.Duration<=15),"timeline");
Check(timeline.Zip(timeline.Skip(1)).All(x=>x.First.Start+x.First.Duration<=x.Second.Start+1e-8),"nonoverlap");
var beatFrames=EditPlanning.BeatFrames(markers,2,15);
Check(beatFrames.Length==30&&beatFrames[0]==0&&beatFrames[^1]==870&&beatFrames[1]==30,"beat frames relative to music offset");
var onsetFrames=EditPlanning.BeatFrames(new(null,[new(2,1,1),new(2.05,1,1),new(2.5,1,1),new(17,1,1)],[]),2,15);
Check(onsetFrames.SequenceEqual(new[]{0,30}),"onset fallback and spacing");
var silence=MusicAnalyzer.Analyze(Enumerable.Repeat(0f,16000),16000);
Check(silence.Bpm is null&&silence.Onsets.Length==0,"silence");
var clicks=MusicAnalyzer.Analyze(Enumerable.Range(0,16000*12).Select(i=>i%8000<160?(float)Math.Sin(i*0.9):0f),16000);
Check(clicks.Onsets.Length>=8,"onsets");
Console.WriteLine("EditMaker smoke passed");

var root=Path.Combine(Path.GetTempPath(),"esalt-cache-test-"+Guid.NewGuid().ToString("N"));
try
{
    var cache=new CaptureCache(root,new string('A',64),new(1920,1080));
    var segment=plan[0];
    Check(!await cache.IsReadyAsync(segment,default),"empty cache");
    string pending=cache.Temporary(segment);
    await File.WriteAllBytesAsync(pending,[1,2,3,4]);
    await cache.CommitAsync(segment,pending,false,default);
    Check(await cache.IsReadyAsync(segment,default),"cache committed");
    Check(await new CaptureCache(root,new string('A',64),new(1920,1080)).IsReadyAsync(segment,default),"cache reopen");
    Check(!await new CaptureCache(root,new string('A',64),new(1280,720)).IsReadyAsync(segment,default),"profile invalidation");
    await File.WriteAllBytesAsync(cache.Video(segment),[4,3,2,1]);
    Check(!await cache.IsReadyAsync(segment,default),"corruption detected");
}
finally{Directory.Delete(root,true);}
Console.WriteLine("EditMaker capture cache smoke passed");

var renderShots=RenderTimeline.Build(new EditProject(1,"demo","music",0,15,"Smooth",plan,timeline));
Check(renderShots[0].First==0&&renderShots[^1].End==900,"render covers full duration");
Check(renderShots.Zip(renderShots.Skip(1)).All(x=>x.First.End==x.Second.First),"no gaps");
Check(renderShots.All(s=>Math.Abs(s.Source(s.Impact)-s.Kill)<1e-8&&s.Source(s.First)>=0&&s.Source(s.End)<=(s.Segment.EndTick-s.Segment.StartTick)/s.Segment.TickRate),"source bounds and impact timing");
Console.WriteLine("EditMaker render timeline smoke passed");

var dropProject=new EditProject(1,"demo","music",0,15,"Smooth",plan,timeline);
var target=RenderTimeline.DropTarget(dropProject,0);
var outgoing=renderShots[0];
Check(target.Frames>=15&&target.Frames<=36&&target.Tick>outgoing.Segment.StartTick&&target.Tick<outgoing.Segment.EndTick,"drop target");
Check(target.Tick==outgoing.Segment.StartTick+(int)Math.Round(outgoing.Source(outgoing.End-target.Frames)*outgoing.Segment.TickRate),"drop tick source mapping");
bool rejected=false;try{RenderTimeline.DropTarget(dropProject,renderShots.Length-1);}catch(ArgumentException){rejected=true;}
Check(rejected,"no drop after last shot");
Console.WriteLine("EditMaker drop planning smoke passed");
