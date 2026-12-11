using System.Diagnostics;
using ClipForge.Capture;

static void Assert(bool value,string message){if(!value)throw new Exception(message);}
Assert(NativeBenchmarkMetrics.TryParse("BENCH1 60 120000 5000 2 0 0 30 60 2048 134217728 1920 1080",out var a),"valid protocol");
Assert(a!.Encoded==60&&a.RingCapacity==134217728&&a.Width==1920,"field mapping");
Assert(!NativeBenchmarkMetrics.TryParse("BENCH1 1 2",out _),"truncated");
Assert(!NativeBenchmarkMetrics.TryParse("BENCH1 1 1 1 1 1 1 1 1 999 1 1920 1080",out _),"invalid capacity");
long t=Stopwatch.GetTimestamp();
a=a with {Timestamp=t};
var b=a with {Timestamp=t+Stopwatch.Frequency,Encoded=120,EncodeUs=240000,MaxEncodeUs=6000,LateFrames=5};
var first=new NativeProcessSample(t,17,0,1048576,2097152,a);
var last=new NativeProcessSample(t+Stopwatch.Frequency,17,TimeSpan.TicksPerSecond,2097152,4194304,b);
var interval=NativeBenchmarkInterval.Between(first,last,4);
Assert(Math.Abs(interval.CpuPercent-25)<0.001,"normalized CPU");
Assert(interval.EncodedFps==60&&interval.EncodeMs==2&&interval.MaxEncodeMs==6,"native rates");
Assert(interval.LateFrames==3&&interval.Rejected==0&&interval.RamMiB==2,"deltas");
Assert(interval.TelemetrySeconds==1&&interval.EncodedFrames==60&&interval.EncodeTotalUs==120000,"weighted aggregation inputs");
Assert(NativeBenchmarkInterval.Between(first,last with {Metrics=a},4).EncodedFps is null,"no new sample");
Assert(NativeBenchmarkInterval.Between(first,last with {Metrics=b with {Encoded=1}},4).EncodedFps is null,"counter reset");
Assert(NativeBenchmarkInterval.Between(first,last with {Metrics=null},4).EncodedFps is null,"missing metrics");
try{NativeBenchmarkInterval.Between(first,last with {Pid=18},4);throw new Exception("worker change accepted");}
catch(InvalidOperationException){}
Assert(NativeBenchmarkMetrics.TryParse("BENCH2 120 240000 6000 0 0 0 60 240 2048 268435456 1920 1080 120 512",out var high),"v2 protocol");
Assert(high!.TargetFps==120&&high.RingLimitMiB==512,"v2 fields");
var highInterval=NativeBenchmarkInterval.Between(first,last with {Metrics=high with {Timestamp=t+Stopwatch.Frequency}},4);
Assert(highInterval.RingSeconds==2&&highInterval.RingCapacityMiB==256&&highInterval.RingLimitMiB==512,"adaptive duration and capacity");
Assert(!NativeBenchmarkMetrics.TryParse("BENCH2 120 240000 6000 0 0 0 60 240 2048 268435456 1920 1080 0 512",out _),"invalid fps");
Console.WriteLine("Native benchmark smoke PASS");
