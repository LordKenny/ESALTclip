using ClipForge.Audio;
static void Check(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS "+message);}
const int rate=384000, align=8, block=7680;
int Bytes(int ms)=>rate*ms/1000;
Check(AudioBufferPolicy.CapacityMs >= 4 * AudioBufferPolicy.HighMs,"FIFO capacity retains burst headroom");
var gate=new AudioBufferPolicy();
Check(!gate.Prepare(Bytes(40),rate,align,block,out _),"Wait for reserve");
Check(gate.Prepare(Bytes(100),rate,align,block,out int d)&&d==0,"Start at 100ms");
Check(gate.Prepare(Bytes(160),rate,align,block,out d)&&d==0,"No destructive trimming on callback burst");
Check(gate.Prepare(Bytes(490),rate,align,block,out d)&&d==0,"Tolerate short pipe backlog");
Check(gate.Prepare(Bytes(600),rate,align,block,out d)&&d==Bytes(420),"Only excessive backlog trimmed");
gate.RecordDiscard(d);
Check(gate.DiscardedBytes==Bytes(420),"Discard counters");
Check(!gate.Prepare(0,rate,align,block,out _)&&gate.Underruns==1,"Count underrun once");
Check(!gate.Prepare(Bytes(40),rate,align,block,out _)&&gate.Underruns==1,"Reprime without repeated underruns");
Check(gate.Prepare(Bytes(100),rate,align,block,out _),"Recovery");
gate.Reset();
Check(!gate.Prepare(Bytes(40),rate,align,block,out _),"Process change resets reserve");
var burst=new AudioBufferPolicy();
int queued=0,consumed=0;
for(int i=0;i<1000;i++)
{
    if(i%5==0)queued+=Bytes(100);
    if(burst.Prepare(queued,rate,align,block,out d)){queued-=d+block;consumed+=block;CheckInvariant(d==0);}
}
Check(burst.Underruns==0&&consumed==1000*block,"Regular 100ms WASAPI bursts remain continuous");
static void CheckInvariant(bool ok){if(!ok)throw new Exception("Unexpected trim");}
