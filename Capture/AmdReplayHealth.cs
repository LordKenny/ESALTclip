namespace ClipForge.Capture;

internal static class AmdReplayHealth
{
    // A three-second sample includes FFmpeg initialization. Allow 2.5 seconds
    // extra; reject slow paths rather than letting a backlog grow indefinitely.
    internal static string? CheckProbe(string progress,int expected,double elapsedSeconds)
    {
        int frames=0,duplicates=0;
        foreach(string line in progress.Split('\n'))
        {
            if(line.StartsWith("frame=")&&int.TryParse(line.AsSpan(6).Trim(),out int n))frames=n;
            if(line.StartsWith("dup_frames=")&&int.TryParse(line.AsSpan(11).Trim(),out int d))duplicates=d;
        }
        if(frames<expected)return $"Test incomplet ({frames}/{expected} images).";
        if(elapsedSeconds>5.5)return $"Cadence insuffisante ({elapsedSeconds:0.0}s pour 3s de vidéo).";
        // Duplicates are useful diagnostics but a static desktop may legitimately
        // repeat frames. Do not infer motion or reject solely on duplicates.
        return null;
    }
    internal static bool IsStalled(long now,long lastAdvance) => now-lastAdvance>=12000;
}
