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
var silence=MusicAnalyzer.Analyze(Enumerable.Repeat(0f,16000),16000);
Check(silence.Bpm is null&&silence.Onsets.Length==0,"silence");
var clicks=MusicAnalyzer.Analyze(Enumerable.Range(0,16000*12).Select(i=>i%8000<160?(float)Math.Sin(i*0.9):0f),16000);
Check(clicks.Onsets.Length>=8,"onsets");
Console.WriteLine("EditMaker smoke passed");
