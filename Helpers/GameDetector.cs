using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Forms = System.Windows.Forms;

namespace ClipForge.Helpers;

internal sealed record DetectedGame(int Pid,string Name,bool LikelyGame,bool Manual=false);

internal static class GameDetector
{
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left,Top,Right,Bottom; }
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint pid);
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool GetWindowRect(IntPtr hwnd,out Rect rect);
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool IsIconic(IntPtr hwnd);
    [DllImport("user32.dll")] [return:MarshalAs(UnmanagedType.Bool)] private static extern bool IsWindowVisible(IntPtr hwnd);

    internal static int WindowPid(IntPtr hwnd)
    {
        if(hwnd==IntPtr.Zero)return 0;
        GetWindowThreadProcessId(hwnd,out uint pid);
        return (int)pid;
    }

    internal static bool IsAlive(int pid)
    {
        if(pid<=0)return false;
        try{using var process=Process.GetProcessById(pid);return !process.HasExited;}
        catch{return false;}
    }

    internal static DetectedGame? Inspect(IntPtr hwnd)
    {
        int pid=WindowPid(hwnd);
        if(pid<=0||pid==Environment.ProcessId||IsIconic(hwnd)||!IsWindowVisible(hwnd))return null;
        bool full=false;
        try
        {
            if(GetWindowRect(hwnd,out var rect))
            {
                var screen=Forms.Screen.FromHandle(hwnd).Bounds;
                full=screen.Width>0&&screen.Height>0&&rect.Right-rect.Left>=screen.Width*.92&&rect.Bottom-rect.Top>=screen.Height*.88;
            }
        }
        catch{ }
        return InspectProcess(pid,full,false);
    }

    internal static DetectedGame? InspectProcess(int pid,bool coversMonitor,bool manual)
    {
        if(pid<=0||pid==Environment.ProcessId)return null;
        try
        {
            using var process=Process.GetProcessById(pid);
            if(process.HasExited)return null;
            string exe=process.ProcessName,path="",description="",product="";
            try{path=process.MainModule?.FileName??"";}catch{ }
            if(!manual&&GameDetectionRules.IsIgnored(exe,path))return null;
            if(path.Length>0)
            {
                try
                {
                    var v=FileVersionInfo.GetVersionInfo(path);
                    product=v.ProductName??"";description=v.FileDescription??"";
                }catch{ }
            }
            bool likely=manual||GameDetectionRules.LooksLikeGame(path,coversMonitor,description);
            // Do not store arbitrary window titles (documents, chat names).
            string name=!string.IsNullOrWhiteSpace(product)?product.Trim():
                !string.IsNullOrWhiteSpace(description)?description.Trim():exe;
            if(name.Length>96)name=name[..96];
            return new DetectedGame(pid,name,likely,manual);
        }
        catch{return null;}
    }
}
