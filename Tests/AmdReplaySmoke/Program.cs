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
