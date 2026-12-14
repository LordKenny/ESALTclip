using System.Diagnostics;
using System.Runtime.InteropServices;
using ClipForge.Configuration;

namespace ClipForge.Capture;

// A source is resolved again at start, never silently replaced by the desktop.
internal sealed record CaptureTarget(string Key, string Label, bool Gpu, string ProcessName = "", IntPtr Handle = default, int X = 0, int Y = 0, int Width = 0, int Height = 0, bool SoftwareDesktop = false, bool CaptureCursor = true)
{
    public override string ToString() => Label;
    public string[] Arguments(int fps)
    {
        if (Gpu)
            return ["-f", "lavfi", "-i", $"ddagrab=output_idx=0:framerate={fps}"];
        if (SoftwareDesktop)
            return ["-f","gdigrab","-framerate",fps.ToString(),"-offset_x",X.ToString(),"-offset_y",Y.ToString(),"-video_size",$"{Width}x{Height}","-draw_mouse","1","-i","desktop"];
        // WGC is a source in a complex filtergraph, not a lavfi demuxer input.
        return [];
    }

    public int AudioInputIndex => Gpu || SoftwareDesktop ? 1 : 0;

    public string[] VideoMappingArguments(int fps, string? filter)
    {
        if (Gpu || SoftwareDesktop)
            return ["-map", "0:v:0"];
        if (Handle == IntPtr.Zero)
            throw new InvalidOperationException("Source WGC indisponible. Actualise la liste.");
        string selector = Key.StartsWith("screen:", StringComparison.Ordinal)
            ? "hmonitor" : "hwnd";
        ulong handle = unchecked((ulong)Handle.ToInt64());
        string graph = $"gfxcapture={selector}={handle}:max_framerate={fps}:output_fmt=bgra:capture_cursor={(CaptureCursor ? 1 : 0)}";
        if (filter is not null) graph += "," + filter;
        return ["-filter_complex", graph + "[capture_video]", "-map", "[capture_video]"];
    }
}

internal static class CaptureTargets
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Monitor, Work;
        public int Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string Device;
    }
    private delegate bool MonitorCallback(IntPtr monitor, IntPtr dc, ref Rect rect, IntPtr data);
    [DllImport("user32.dll")] private static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorCallback callback, IntPtr data);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    public static List<CaptureTarget> List()
    {
        var result = new List<CaptureTarget> { new("gpu", "Écran GPU direct (sortie DXGI 0, recommandé)", true) };
        EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr monitor, IntPtr dc, ref Rect rect, IntPtr data) =>
        {
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>(), Device = "" };
            if (GetMonitorInfo(monitor, ref info))
            {
                var r = info.Monitor;
                string name = info.Device;
                result.Add(new("screen:" + name, $"Écran {name} · {r.Right-r.Left}×{r.Bottom-r.Top}" + ((info.Flags & 1) != 0 ? " (principal)" : ""), false, Handle:monitor, X:r.Left, Y:r.Top, Width:r.Right-r.Left, Height:r.Bottom-r.Top));
            }
            return true;
        }, IntPtr.Zero);
        // Explicit alternative only: never replace a selected WGC window or DXGI screen.
        var primary = System.Windows.Forms.Screen.PrimaryScreen;
        if(primary is not null)
        {
            var b=primary.Bounds;
            result.Add(new("compat:primary","Écran principal · compatibilité GDI (fenêtré)",false,X:b.X,Y:b.Y,Width:b.Width,Height:b.Height,SoftwareDesktop:true));
        }
        var windows = new List<CaptureTarget>();
        foreach (var p in Process.GetProcesses())
        {
            using (p)
            {
                try
                {
                    if (p.Id == Environment.ProcessId || p.MainWindowHandle == IntPtr.Zero || string.IsNullOrWhiteSpace(p.MainWindowTitle)) continue;
                    string name = p.ProcessName;
                    string title = p.MainWindowTitle;
                    windows.Add(new("window:" + name + "|" + title, $"Fenêtre · [{name}.exe] {title}", false, name, p.MainWindowHandle));
                }
                catch (Exception ex) { Debug.WriteLine(ex.Message); }
            }
        }
        result.AddRange(windows.OrderBy(w => w.Label, StringComparer.CurrentCultureIgnoreCase));
        return result;
    }

    public static CaptureTarget Resolve(CaptureSettings settings)
    {
        if (settings.CaptureSourceKey == "gpu")
            return new CaptureTarget("gpu", "Écran GPU direct (sortie DXGI 0, recommandé)", true);
        var sources = List();
        return sources.FirstOrDefault(x => x.Key == settings.CaptureSourceKey)
            ?? throw new InvalidOperationException("Source vidéo indisponible. Actualise la liste et sélectionne une fenêtre ou un écran actif. Aucun écran de remplacement ne sera enregistré.");
    }
}
