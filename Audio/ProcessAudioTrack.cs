using System.Diagnostics;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using ClipForge.Helpers;

namespace ClipForge.Audio;

public sealed class ProcessAudioTrack
{
    private readonly BufferedWaveProvider _buffer;
    private readonly AudioBufferPolicy _policy = new();
    private int _generation, _readGeneration;
    private int _connections;
    private int _connected;
    internal bool IsConnected => Volatile.Read(ref _connected)!=0;
    internal string DiagnosticSummary => $"Audio piste {ProcessName}: connexions={Volatile.Read(ref _connections)}, sous-alimentations={_policy.Underruns}, octets écartés={_policy.DiscardedBytes}";

    public string ProcessName { get; }
    private readonly Func<int>? _dynamicPid;
    private readonly Func<int>? _excludedPid;

    public ProcessAudioTrack(string processName, Func<int>? dynamicPid = null, Func<int>? excludedPid = null)
    {
        ProcessName = processName;
        _dynamicPid = dynamicPid;
        _excludedPid = excludedPid;

        _buffer = new BufferedWaveProvider(
            WaveFormat.CreateIeeeFloatWaveFormat(48000, 2),
            TimeSpan.FromMilliseconds(AudioBufferPolicy.CapacityMs))
        {
            ReadFully = false,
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
        Interlocked.Increment(ref _generation);
    }

    public int Read(float[] samples)
    {
        var bytes=System.Runtime.InteropServices.MemoryMarshal.AsBytes(samples.AsSpan());
        int generation=Volatile.Read(ref _generation);
        if(generation!=_readGeneration){_readGeneration=generation;_policy.Reset();}
        // Always zero the unwritten tail, including when a process is silent.
        bytes.Clear();
        if(!_policy.Prepare(_buffer.BufferedBytes,48000*8,8,bytes.Length,out int discard))return 0;
        Span<byte> scratch=stackalloc byte[4096];
        while(discard>0)
        {
            int read=_buffer.Read(scratch[..Math.Min(discard,scratch.Length)]);
            if(read<=0)break;
            _policy.RecordDiscard(read);
            discard-=read;
        }
        int received=_buffer.Read(bytes);
        if(received<bytes.Length)_policy.ShortRead();
        if(generation!=Volatile.Read(ref _generation))
        {
            bytes.Clear();
            _policy.Reset();
            return 0;
        }
        return received/sizeof(float);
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

                ClearBuffer();

                recorder.DataAvailable +=
                    (buffer, flags, device, qpc) =>
                    {
                        _buffer.AddSamples(buffer);
                    };

                recorder.StartRecording();
                Volatile.Write(ref _connected,1);
                Interlocked.Increment(ref _connections);
                CaptureDiagnostics.Write($"Audio piste {ProcessName}: connectée PID={pid}");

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
                    Volatile.Write(ref _connected,0);
                    recorder.StopRecording();
                    ClearBuffer();
                    CaptureDiagnostics.Write($"Audio piste {ProcessName}: déconnectée PID={pid}");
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


