using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace ClipForge.Audio;

public sealed class ProcessAudioTrack
{
    private readonly BufferedWaveProvider _buffer;

    public string ProcessName { get; }
    private readonly Func<int>? _dynamicPid;
    private readonly Func<int>? _excludedPid;

    public ProcessAudioTrack(string processName, Func<int>? dynamicPid = null, Func<int>? excludedPid = null)
    {
        ProcessName = processName;
        _dynamicPid = dynamicPid;
        _excludedPid = excludedPid;

        _buffer = new BufferedWaveProvider(
            WaveFormat.CreateIeeeFloatWaveFormat(48000, 2))
        {
            ReadFully = true,
            DiscardOnBufferOverflow = true
        };
    }

    private static int FindProcess(string name, int excludedPid)
    {
        var processes = Process.GetProcessesByName(name);

        try
        {
            var candidates = processes
                .Where(p => !p.HasExited && p.Id != excludedPid)
                .ToArray();

            var process = candidates
                .FirstOrDefault(p =>
                    p.MainWindowHandle != IntPtr.Zero)
                ?? candidates.FirstOrDefault();

            return process?.Id ?? 0;
        }
        catch
        {
            return 0;
        }
        finally
        {
            foreach (var process in processes)
                process.Dispose();
        }
    }

    public void ClearBuffer()
    {
        _buffer.ClearBuffer();
    }

    public void TrimLatency()
    {
        const int bytesPerFrame = 8;
        const int targetBytes = 48000 * bytesPerFrame * 40 / 1000;
        const int maximumBytes = 48000 * bytesPerFrame * 80 / 1000;

        int buffered = _buffer.BufferedBytes;

        if (buffered <= maximumBytes)
            return;

        int discard = buffered - targetBytes;

        discard -= discard % bytesPerFrame;

        Span<byte> scratch = stackalloc byte[4096];

        while (discard > 0)
        {
            int length = Math.Min(discard, scratch.Length);

            int read = _buffer.Read(scratch[..length]);

            if (read <= 0)
                break;

            discard -= read;
        }
    }

    public int Read(float[] samples)
    {
        var bytes = System.Runtime.InteropServices
            .MemoryMarshal.AsBytes(samples.AsSpan());

        TrimLatency();
        return _buffer.Read(bytes) / sizeof(float);
    }

    public async Task RunAsync(CancellationToken token)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 19041))
        {
            throw new PlatformNotSupportedException(
                "Process audio capture requires Windows 10 build 19041 or newer.");
        }

        while (!token.IsCancellationRequested)
        {
            try
            {
                int pid = _dynamicPid?.Invoke() ?? FindProcess(ProcessName, _excludedPid?.Invoke() ?? 0);

                if (pid == 0)
                {
                    await Task.Delay(_dynamicPid is null ? 1000 : 350, token);
                    continue;
                }

                using var process =
                    Process.GetProcessById(pid);

                var format =
                    WaveFormat.CreateIeeeFloatWaveFormat(
                        48000, 2);

                await using var recorder =
                    await new WasapiRecorderBuilder()
                        .WithProcessLoopback(
                            (uint)pid,
                            ProcessLoopbackMode
                                .IncludeTargetProcessTree)
                        .WithFormat(format)
                        .BuildAsync();

                _buffer.ClearBuffer();

                recorder.DataAvailable +=
                    (buffer, flags, device, qpc) =>
                    {
                        _buffer.AddSamples(buffer);
                    };

                recorder.StartRecording();

                try
                {
                    while (!token.IsCancellationRequested &&
                           !process.HasExited &&
                           (_dynamicPid is null || _dynamicPid() == pid) &&
                           (_excludedPid is null || _excludedPid() != pid))
                    {
                        await Task.Delay(_dynamicPid is null ? 500 : 250, token);
                    }
                }
                finally
                {
                    recorder.StopRecording();
                    _buffer.ClearBuffer();
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                Debug.WriteLine(
                    $"Audio {ProcessName}: {ex.Message}");
                try { await Task.Delay(1500,token); }
                catch (OperationCanceledException) { break; }
            }

            try
            {
                await Task.Delay(_dynamicPid is null ? 1000 : 250, token);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}


