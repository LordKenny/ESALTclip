using System.Globalization;
using System.Diagnostics;

namespace ClipForge.Capture;

// Versioned native telemetry. Counters are cumulative over the worker lifetime;
// MaxEncodeUs is the maximum for the most recent emission interval.
internal sealed record NativeBenchmarkMetrics(long Timestamp,ulong Encoded,ulong EncodeUs,
    ulong MaxEncodeUs,ulong LateFrames,ulong Rejected,ulong Recoveries,ulong Updates,
    ulong RingFrames,ulong RingBytes,ulong RingCapacity,ulong Width,ulong Height)
{
    internal static bool TryParse(string line,out NativeBenchmarkMetrics? metrics)
    {
        metrics=null;
        if(!line.StartsWith("BENCH1 ",StringComparison.Ordinal))return false;
        string[] fields=line.Split(' ',StringSplitOptions.RemoveEmptyEntries);
        if(fields.Length!=13)return false;
        var values=new ulong[12];
        for(int i=0;i<values.Length;i++)
            if(!ulong.TryParse(fields[i+1],NumberStyles.None,CultureInfo.InvariantCulture,out values[i]))return false;
        if(values[8]>values[9]||values[10]==0||values[11]==0)return false;
        metrics=new(Stopwatch.GetTimestamp(),values[0],values[1],values[2],values[3],values[4],
            values[5],values[6],values[7],values[8],values[9],values[10],values[11]);
        return true;
    }
}
internal sealed record NativeProcessSample(long Timestamp,int Pid,long CpuTicks,long WorkingSet,long PrivateBytes,
    NativeBenchmarkMetrics? Metrics);
internal sealed record NativeBenchmarkInterval(double Seconds,double CpuPercent,double? EncodedFps,double? EncodeMs,
    double? MaxEncodeMs,ulong? LateFrames,ulong? Rejected,ulong? Recoveries,ulong? DesktopUpdates,
    double RamMiB,double PrivateMiB,double? RingMiB,double? RingSeconds,
    double? GpuEnginePercent=null,double? GpuEncodePercent=null,
    double? TelemetrySeconds=null,ulong? EncodedFrames=null,ulong? EncodeTotalUs=null)
{
    internal static NativeBenchmarkInterval Between(NativeProcessSample first,NativeProcessSample last,int logicalProcessors)
    {
        if(first.Pid!=last.Pid||last.Timestamp<=first.Timestamp||last.CpuTicks<first.CpuTicks)
            throw new InvalidOperationException("Le processus ESALT Core a changé pendant le benchmark.");
        double seconds=Stopwatch.GetElapsedTime(first.Timestamp,last.Timestamp).TotalSeconds;
        double cpu=(last.CpuTicks-first.CpuTicks)/(double)TimeSpan.TicksPerSecond/seconds/Math.Max(1,logicalProcessors)*100;
        var a=first.Metrics;var b=last.Metrics;
        bool valid=a is not null&&b is not null&&b.Timestamp>a.Timestamp&&b.Encoded>=a.Encoded&&
            b.EncodeUs>=a.EncodeUs&&b.LateFrames>=a.LateFrames&&b.Rejected>=a.Rejected&&
            b.Recoveries>=a.Recoveries&&b.Updates>=a.Updates;
        double? fps=null,ms=null,max=null,telemetrySeconds=null;
        ulong? late=null,rejected=null,recoveries=null,updates=null,encodedFrames=null,totalUs=null;
        if(valid)
        {
            double elapsed=Stopwatch.GetElapsedTime(a!.Timestamp,b!.Timestamp).TotalSeconds;
            ulong count=b.Encoded-a.Encoded;
            telemetrySeconds=elapsed;encodedFrames=count;totalUs=b.EncodeUs-a.EncodeUs;
            fps=count/elapsed;
            ms=count==0?null:(b.EncodeUs-a.EncodeUs)/1000.0/count;
            max=count==0?null:b.MaxEncodeUs/1000.0;
            late=b.LateFrames-a.LateFrames;rejected=b.Rejected-a.Rejected;
            recoveries=b.Recoveries-a.Recoveries;updates=b.Updates-a.Updates;
        }
        return new(seconds,cpu,fps,ms,max,late,rejected,recoveries,updates,last.WorkingSet/1048576.0,
            last.PrivateBytes/1048576.0,b?.RingBytes/1048576.0,b?.RingFrames/60.0,
            TelemetrySeconds:telemetrySeconds,EncodedFrames:encodedFrames,EncodeTotalUs:totalUs);
    }
}
