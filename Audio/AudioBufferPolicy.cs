namespace ClipForge.Audio;

// One consumer owns the gate. The WASAPI callback only writes to the FIFO.
// A little reserve tolerates callback bursts and scheduling jitter. Trim only
// after a substantial backlog, rather than deleting samples on normal bursts.
internal sealed class AudioBufferPolicy
{
    internal const int PrimeMs = 100, HighMs = 500, TargetMs = 180;
    // Keep four times the high-water threshold to tolerate scheduling stalls
    // without retaining a large default FIFO for each independent audio source.
    internal const int CapacityMs = 2000;
    private bool _ready;
    private long _underruns, _discardedBytes;
    internal long Underruns => Interlocked.Read(ref _underruns);
    internal long DiscardedBytes => Interlocked.Read(ref _discardedBytes);

    private static int AlignedBytes(int rate,int ms,int align)
        => (int)((long)rate*ms/1000/align*align);

    internal bool Prepare(int buffered,int rate,int align,int required,out int discard)
    {
        discard=0;
        if(rate<=0||align<=0||required<=0)return false;
        int prime=Math.Max(required,AlignedBytes(rate,PrimeMs,align));
        if(!_ready)
        {
            if(buffered<prime)return false;
            _ready=true;
        }
        if(buffered<required)
        {
            _ready=false;
            Interlocked.Increment(ref _underruns);
            return false;
        }
        int high=Math.Max(prime,AlignedBytes(rate,HighMs,align));
        if(buffered>high)
        {
            int target=Math.Max(required,AlignedBytes(rate,TargetMs,align));
            discard=Math.Max(0,(buffered-target)/align*align);
        }
        return true;
    }

    internal void RecordDiscard(int bytes) => Interlocked.Add(ref _discardedBytes,Math.Max(0,bytes));
    internal void Reset() => _ready=false;
    internal void ShortRead()
    {
        if(_ready)Interlocked.Increment(ref _underruns);
        _ready=false;
    }
}
