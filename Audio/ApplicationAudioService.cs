using System.Diagnostics;
using System.IO;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace ClipForge.Audio;

public sealed class ApplicationAudioSource
{
    public int ProcessId { get; init; }
    public string Name { get; init; } = "";
    public string ProcessName { get; init; } = "";

    public override string ToString()
    {
        return $"{Name} ({ProcessId})";
    }
}

public sealed class ApplicationAudioService
{
    public IReadOnlyList<ApplicationAudioSource> GetApplications()
    {
        var applications = new List<ApplicationAudioSource>();

        foreach (var process in Process.GetProcesses())
        {
            using (process)
            {
                try
                {
                    if (process.Id == Environment.ProcessId)
                        continue;

                    if (string.IsNullOrWhiteSpace(
                        process.MainWindowTitle))
                        continue;

                    applications.Add(new ApplicationAudioSource
                    {
                        ProcessId = process.Id,
                        Name = process.MainWindowTitle,
                        ProcessName = process.ProcessName
                    });
                }
                catch
                {
                    // Processus inaccessible ou termine.
                }
            }
        }

        return applications
            .OrderBy(x => x.ProcessName)
            .ToList();
    }

    public async Task RecordTestAsync(
        int processId,
        string outputPath,
        TimeSpan duration)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(
                10, 0, 19041))
        {
            throw new PlatformNotSupportedException(
                "La capture par processus necessite une version recente de Windows.");
        }

        using var process =
            Process.GetProcessById(processId);

        var format =
            WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);

        await using var recorder =
            await new WasapiRecorderBuilder()
                .WithProcessLoopback(
                    (uint)processId,
                    ProcessLoopbackMode.IncludeTargetProcessTree)
                .WithFormat(format)
                .BuildAsync();

        using var writer =
            new WaveFileWriter(outputPath, format);

        object sync = new();

        bool accepting = true;

        recorder.DataAvailable += (buffer, flags, devicePosition, qpcPosition) =>
        {
            lock (sync)
            {
                if (!accepting)
                    return;

                writer.Write(buffer.ToArray(), 0, buffer.Length);
            }
        };

        recorder.StartRecording();

        try
        {
            await Task.Delay(duration);
        }
        finally
        {
            lock (sync)
            {
                accepting = false;
            }

            recorder.StopRecording();
        }
    }
}
