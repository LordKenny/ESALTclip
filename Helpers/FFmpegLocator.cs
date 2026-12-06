using System.Collections.Concurrent;
using System.IO;

namespace ClipForge.Helpers;

internal static class FFmpegLocator
{
    private static readonly ConcurrentDictionary<string, string> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static string Find(string tool)
    {
        if (Cache.TryGetValue(tool, out string? cached) && File.Exists(cached)) return cached;
        string? found = Locate(tool);
        if (found is null)
            throw new FileNotFoundException($"{tool} introuvable. Installe FFmpeg (ffmpeg.exe et ffprobe.exe) ou place ses fichiers à côté de ESALTClip.exe.");
        Cache[tool] = found;
        return found;
    }

    private static string? Locate(string tool)
    {
        // A packaged installation ships a verified pair of tools and their DLLs.
        string bundled = Path.Combine(AppContext.BaseDirectory, "ffmpeg", tool);
        if (File.Exists(bundled)) return bundled;

        foreach (string entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            try
            {
                string directory = Environment.ExpandEnvironmentVariables(entry.Trim('"'));
                if (!Path.IsPathFullyQualified(directory)) continue;
                string candidate = Path.Combine(directory, tool);
                if (File.Exists(candidate)) return candidate;
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException) { }
        }

        string local = Path.Combine(AppContext.BaseDirectory, tool);
        if (File.Exists(local)) return local;

        string packages = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Packages");
        try
        {
            foreach (string folder in (Directory.Exists(packages) ? Directory.EnumerateDirectories(packages, "Gyan.FFmpeg*") : Enumerable.Empty<string>()).OrderByDescending(x => x))
            {
                string? match = Directory.EnumerateFiles(folder, tool, new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }).FirstOrDefault();
                if (match is not null) return match;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }


        return null;
    }
}
