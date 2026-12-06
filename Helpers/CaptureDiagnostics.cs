using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace ClipForge.Helpers;

// Local, bounded diagnostic log. No image, audio or network transmission.
internal static class CaptureDiagnostics
{
    private static readonly object Gate = new();
    private static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ClipForge", "Diagnostics");
    internal static string LogPath => Path.Combine(Folder, "capture.log");

    internal static void Reset(string mode)
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllText(LogPath, $"ESALT Clip {typeof(CaptureDiagnostics).Assembly.GetName().Version?.ToString(3)} | {DateTime.Now:O} | {mode}\n");
            }
            catch (Exception ex) { Debug.WriteLine(ex); }
        }
    }

    internal static void Write(string line)
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                if (File.Exists(LogPath) && new FileInfo(LogPath).Length >= 512 * 1024) return;
                if (line.Length > 16384) line = line[..16384];
                File.AppendAllText(LogPath, $"{DateTime.Now:HH:mm:ss.fff} {line}{Environment.NewLine}");
            }
            catch (Exception ex) { Debug.WriteLine(ex); }
        }
    }

    internal static void Command(string stage, ProcessStartInfo info) =>
        Write(stage + " " + JsonSerializer.Serialize(new {
            executable = info.FileName, arguments = info.ArgumentList.ToArray()
        }));
}
