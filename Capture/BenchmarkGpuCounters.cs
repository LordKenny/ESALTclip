using System.Runtime.InteropServices;

namespace ClipForge.Capture;

// Windows GPU Engine per-process counters, sampled only during the benchmark.
// Maximum engine utilization, not a sum across engines or total adapter load.
internal sealed class BenchmarkGpuCounters : IDisposable
{
    private IntPtr _query,_counter;
    private readonly string _pidPrefix;
    private const uint MoreData=0x800007D2,FormatDouble=0x00000200;
    [StructLayout(LayoutKind.Sequential)]
    private struct CounterValue { public uint Status; public double Value; }
    [StructLayout(LayoutKind.Sequential)]
    private struct CounterItem { public IntPtr Name; public CounterValue Value; }
    [DllImport("pdh.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    private static extern uint PdhOpenQueryW(string? source,UIntPtr data,out IntPtr query);
    [DllImport("pdh.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    private static extern uint PdhAddEnglishCounterW(IntPtr query,string path,UIntPtr data,out IntPtr counter);
    [DllImport("pdh.dll",ExactSpelling=true)]
    private static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll",ExactSpelling=true)]
    private static extern uint PdhGetFormattedCounterArrayW(IntPtr counter,uint format,ref uint bytes,ref uint count,IntPtr buffer);
    [DllImport("pdh.dll",ExactSpelling=true)]
    private static extern uint PdhCloseQuery(IntPtr query);

    private BenchmarkGpuCounters(int pid)
    {
        _pidPrefix="pid_"+pid.ToString(System.Globalization.CultureInfo.InvariantCulture)+"_";
    }

    internal static BenchmarkGpuCounters? TryOpen(int pid)
    {
        if(!OperatingSystem.IsWindows()||!Environment.Is64BitProcess)return null;
        var sampler=new BenchmarkGpuCounters(pid);
        try
        {
            if(PdhOpenQueryW(null,UIntPtr.Zero,out sampler._query)==0&&
               PdhAddEnglishCounterW(sampler._query,@"\GPU Engine(*)\Utilization Percentage",UIntPtr.Zero,out sampler._counter)==0&&
               PdhCollectQueryData(sampler._query)==0)return sampler;
        }
        catch(DllNotFoundException){}
        catch(EntryPointNotFoundException){}
        sampler.Dispose();
        return null;
    }

    internal (double? Engine,double? VideoEncode) Read()
    {
        if(_query==IntPtr.Zero||PdhCollectQueryData(_query)!=0)return (null,null);
        uint bytes=0,count=0;
        if(PdhGetFormattedCounterArrayW(_counter,FormatDouble,ref bytes,ref count,IntPtr.Zero)!=MoreData||
           bytes==0||bytes>8*1024*1024)return (null,null);
        var buffer=Marshal.AllocHGlobal((int)bytes);
        uint capacity=bytes;
        try
        {
            if(PdhGetFormattedCounterArrayW(_counter,FormatDouble,ref bytes,ref count,buffer)!=0)return (null,null);
            int size=Marshal.SizeOf<CounterItem>();
            if(count>capacity/(uint)size)return (null,null);
            double? engine=null,encode=null;
            for(int i=0;i<(int)count;i++)
            {
                var item=Marshal.PtrToStructure<CounterItem>(IntPtr.Add(buffer,i*size));
                if(item.Value.Status>1||!double.IsFinite(item.Value.Value)||item.Value.Value<0||item.Value.Value>100)continue;
                string? name=Marshal.PtrToStringUni(item.Name);
                if(name is null||!name.StartsWith(_pidPrefix,StringComparison.OrdinalIgnoreCase))continue;
                double value=item.Value.Value;
                engine=Math.Max(engine??0,value);
                if(name.Contains("_engtype_VideoEncode",StringComparison.OrdinalIgnoreCase))
                    encode=Math.Max(encode??0,value);
            }
            return(engine,encode);
        }
        finally{Marshal.FreeHGlobal(buffer);}
    }
    public void Dispose()
    {
        if(_query!=IntPtr.Zero){PdhCloseQuery(_query);_query=IntPtr.Zero;_counter=IntPtr.Zero;}
    }
}
