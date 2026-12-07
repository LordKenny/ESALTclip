using ClipForge.Capture;
static void Check(bool ok,string message){if(!ok)throw new Exception(message);Console.WriteLine("PASS "+message);}
Check(AmdReplayHealth.CheckProbe("frame=30\r\nframe=90\r\ndup_frames=2\r\nprogress=end\r\n",90,4.2)==null,"Sustained 30 FPS accepted");
Check(AmdReplayHealth.CheckProbe("frame=90\nprogress=end\n",90,7.2)!=null,"Slow encoder rejected");
Check(AmdReplayHealth.CheckProbe("frame=8\nprogress=end\n",90,1)!=null,"Short false positive rejected");
Check(AmdReplayHealth.CheckProbe("",90,1)!=null,"No frame evidence rejected");
Check(AmdReplayHealth.CheckProbe("frame=90\ndup_frames=89\n",90,3.8)==null,"Static desktop does not imply failure");
Check(!AmdReplayHealth.IsStalled(11999,0),"No premature stall");
Check(AmdReplayHealth.IsStalled(12000,0),"12 second stall");
Check(!AmdReplayHealth.IsStalled(16000,10000),"New segment resets health deadline");

var dxgi=new CaptureTarget(true);
var wgc=new CaptureTarget(false);
var original=new EncoderProfile("h264_nvenc","NVIDIA",true,null);
var compact=original with { CompactReplay=true };
var compactArgs=compact.Arguments(60,22,true,dxgi).ToArray();
Check(compactArgs.Contains("-surfaces") && compactArgs[Array.IndexOf(compactArgs,"-surfaces")+1]=="4","Compact native DXGI 60 FPS replay");
Check(compactArgs.Where((_,i)=>i!=Array.IndexOf(compactArgs,"-surfaces")&&i!=Array.IndexOf(compactArgs,"-surfaces")+1).SequenceEqual(original.Arguments(60,22,true,dxgi)),"Only surfaces differ from reference");
Check(!compact.Arguments(60,22,false,dxgi).Contains("-surfaces"),"Manual capture unchanged");
Check(!compact.Arguments(144,22,true,dxgi).Contains("-surfaces"),"Other frame rates unchanged");
Check(!compact.Arguments(60,22,true,wgc).Contains("-surfaces"),"WGC unchanged");
Check(!(compact with { Filter="scale_d3d11" }).Arguments(60,22,true,dxgi).Contains("-surfaces"),"Scaling unchanged");
Check(!(compact with { Codec="h264_amf" }).Arguments(60,22,true,dxgi).Contains("-surfaces"),"AMD unchanged");
Check(!(compact with { Direct=false }).Arguments(60,22,true,dxgi).Contains("-surfaces"),"Transfer path unchanged");
