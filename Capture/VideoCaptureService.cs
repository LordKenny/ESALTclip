using System.Diagnostics;
using System.IO;

namespace ClipForge.Capture;

public sealed class VideoCaptureService
{
    private Process? _process;

    public bool IsRecording =>
        _process is { HasExited: false };

    private static string FindFFmpeg() => ClipForge.Helpers.FFmpegLocator.Find("ffmpeg.exe");

    internal EncoderProfile? ActiveEncoder { get; private set; }

    internal void Start(string outputPath, int fps, int quality, EncoderProfile profile, CaptureTarget target)
    {
        if (_process is not null)
            throw new InvalidOperationException("Capture déjà démarrée.");

        fps = profile.EffectiveFps(Math.Clamp(fps, 30, 144));
        var info = new ProcessStartInfo
        {
            FileName = FindFFmpeg(), UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardError = true
        };
        foreach (string argument in new[] { "-y", "-hide_banner", "-loglevel", "warning" })
            info.ArgumentList.Add(argument);
        foreach (string argument in target.Arguments(fps))
            info.ArgumentList.Add(argument);
        foreach (string argument in target.VideoMappingArguments(fps, profile.Filter))
            info.ArgumentList.Add(argument);
        foreach (string argument in profile.Arguments(fps, quality, replay: false, target: target))
            info.ArgumentList.Add(argument);
        info.ArgumentList.Add("-an");
        info.ArgumentList.Add(outputPath);

        ClipForge.Helpers.CaptureDiagnostics.Command("Manual video command", info);
        _process = Process.Start(info)
            ?? throw new InvalidOperationException("Impossible de démarrer FFmpeg.");
        _process.ErrorDataReceived += (_, e) => { if (e.Data is not null) Debug.WriteLine(e.Data); };
        _process.BeginErrorReadLine();
        ActiveEncoder = profile;
    }

    public async Task StopAsync()
    {
        if (_process is null)
            return;

        var process = _process;

        try
        {
            if (!process.HasExited)
            {
                await process.StandardInput.WriteLineAsync("q");
                await process.StandardInput.FlushAsync();

                try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10)); }
                catch (TimeoutException) { if (!process.HasExited) process.Kill(true); await process.WaitForExitAsync(); throw; }
            }

            if (process.ExitCode != 0)
                throw new InvalidOperationException(
                    $"FFmpeg : erreur {process.ExitCode}.");
        }
        finally
        {
            process.Dispose();
            _process = null;
            ActiveEncoder = null;
        }
    }

    public async Task MergeAsync(
        string directory,
        string outputPath, int audioBitrate = 320)
    {
        string video = Path.Combine(directory, "video.mp4");
        string microphone = Path.Combine(directory, "microphone.wav");
        string game = Path.Combine(directory, "game.wav");

        var arguments = new List<string>
        {
            "-y", "-hide_banner", "-loglevel", "error",
            "-i", video
        };

        bool hasMicrophone = File.Exists(microphone);
        bool hasGame = File.Exists(game);

        if (hasMicrophone)
            arguments.AddRange(["-i", microphone]);

        if (hasGame)
            arguments.AddRange(["-i", game]);

        arguments.AddRange(["-map", "0:v:0"]);

        if (hasMicrophone && hasGame)
        {
            arguments.AddRange([
                "-filter_complex",
                "[1:a]aformat=sample_rates=48000:channel_layouts=stereo[m];[2:a]aformat=sample_rates=48000:channel_layouts=stereo[g];[m][g]amix=inputs=2:duration=longest:normalize=0,alimiter=limit=0.95:level=0:latency=1,apad[a]",
                "-map", "[a]"
            ]);
        }
        else if (hasMicrophone || hasGame)
        {
            arguments.AddRange([
                "-map", "1:a:0"
            ]);
        }

        arguments.AddRange(["-c:v", "copy"]);

        if (hasMicrophone || hasGame)
        {
            arguments.AddRange([
                "-c:a", "aac", "-profile:a", "aac_low", "-ac", "2", "-ar", "48000",
                "-b:a", $"{audioBitrate}k",
                "-af", "apad",
                "-shortest"
            ]);

            // Le mixage utilise déjà un filtre complexe.
            if (hasMicrophone && hasGame)
            {
                arguments.Remove("-af");
                arguments.Remove("apad");
                // Conserver la duree de la video.
            }
        }

        string pendingPath = outputPath + ".partial";
        arguments.AddRange([
            "-movflags", "+faststart", "-f", "mp4",
            pendingPath
        ]);

        var info = new ProcessStartInfo
        {
            FileName = FindFFmpeg(),
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true
        };

        foreach (string argument in arguments)
            info.ArgumentList.Add(argument);

        try
        {
            using var process = Process.Start(info)
                ?? throw new InvalidOperationException("Impossible de démarrer le mixage.");
            ClipForge.Helpers.BackgroundProcessPriority.TryLower(process);
            var errorTask = ClipForge.Helpers.BoundedToolOutput.ReadAsync(process.StandardError, 8192, keepTail: true);
            try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(10)); }
            catch (TimeoutException) { if (!process.HasExited) process.Kill(true); await process.WaitForExitAsync(); await errorTask; throw; }
            string errors = (await errorTask).Text;
            if (process.ExitCode != 0) throw new InvalidOperationException(errors);
            File.Move(pendingPath, outputPath);
        }
        finally
        {
            try { File.Delete(pendingPath); } catch (IOException) { }
        }
    }
}
