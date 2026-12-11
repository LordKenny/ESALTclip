namespace ClipForge.Highlights;

internal static class DemoCaptureValidation
{
    // Reject missing tail; allow only a few frames for clock/rounding jitter.
    internal static bool EnoughVideo(int frames,int fps,double start,double duration)=>
        fps>0&&double.IsFinite(start)&&double.IsFinite(duration)&&start>=0&&duration>0&&
        frames>=Math.Ceiling((start+duration)*fps)-3;
    internal static bool EnoughAudio(long bytes,double start,double duration)=>
        double.IsFinite(start)&&double.IsFinite(duration)&&start>=0&&duration>0&&
        bytes/384000.0>=start+duration-0.02;
}
