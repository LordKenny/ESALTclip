namespace ClipForge.Capture;

// A checked ESALT Core setting is an engine selection, not a preference.
internal static class NativeReplayPolicy
{
    internal static bool RequiresNative(bool selected,bool restoringNative) => selected||restoringNative;
}
