using System.Diagnostics;
using System.ComponentModel;

namespace ClipForge.Helpers;

internal static class BackgroundProcessPriority
{
    // Do not change the priority of real-time capture or audio workers.
    // A short-lived tool may exit before its priority can be changed.
    internal static void TryLower(Process process)
    {
        try
        {
            process.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
        {
            Debug.WriteLine("Background priority unchanged: " + ex.Message);
        }
    }
}
