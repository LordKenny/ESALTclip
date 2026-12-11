using ClipForge.Capture;
foreach(bool selected in new[]{false,true})foreach(bool restoring in new[]{false,true})
{
    bool expected=selected||restoring;
    if(NativeReplayPolicy.RequiresNative(selected,restoring)!=expected)throw new Exception("Engine selection mismatch");
}
Console.WriteLine("Native engine selection PASS");