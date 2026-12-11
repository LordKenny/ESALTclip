#pragma warning disable CS0618
// Legacy WASAPI capture retained for compatibility.

using ClipForge.Audio;
using ClipForge.Helpers;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using ClipForge.Configuration;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace ClipForge.Capture;

public sealed class ReplayCaptureService
{
    private Process? _process;
    private NativeReplayService? _native;
    internal string NativeFallbackReason { get; private set; } = "";
    internal bool IsNative => _native is not null && _native.IsRunning;
    internal NativeReplayService? NativeBenchmarkTarget => IsNative?_native:null;
    internal EncoderProfile? ActiveEncoder { get; private set; }
    private CancellationTokenSource? _cts;
    private NamedPipeServerStream? _pipe;
    private Task? _audioTask;
    private Task? _cleanupTask;

    private string? _directory;
    private int _seconds;

    private bool _multiTrack;
    private int _automaticGamePid;
    internal void SetAutomaticGame(int pid) => Volatile.Write(ref _automaticGamePid, Math.Max(0,pid));
    internal IntPtr ActiveCaptureWindow { get; private set; }
    private int AutomaticGamePid() => Volatile.Read(ref _automaticGamePid);

    private readonly List<ProcessAudioTrack> _processTracks = new();
    private readonly List<Task> _processTasks = new();

    private string[] _trackNames =
    [
        "Jeu",
        "Discord",
        "Spotify",
        "Microphone"
    ];

    private float _gameTrackVolume = 1f;
    private string _lastError = "";
    private readonly object _logLock = new();
    private volatile bool _hasBufferedClip;
    public bool HasBufferedClip => _native is not null ? _native.HasBufferedClip : _hasBufferedClip && IsRunning;
    internal bool IsRecovering => _native?.IsRecovering == true;
    public bool HasWorkerFailure => _native is not null ? _native.HasFailed : IsRunning && (_audioTask is { IsCompleted: true } || _cleanupTask is { IsCompleted: true });
    public string LastError { get { if (_native is not null) return _native.LastError; lock (_logLock) return _lastError; } }

    private void AppendError(string message)
    {
        lock (_logLock)
        {
            _lastError += message + Environment.NewLine;
            if (_lastError.Length > 8192)
                _lastError = _lastError[^8192..];
        }
        Debug.WriteLine(message);
    }

    private readonly object _fileLock = new();
    private readonly List<AudioInput> _inputs = new();

    public bool IsRunning =>
        _native is not null ? _native.IsRunning : _process is { HasExited: false };

    private sealed class AudioInput
    {
        public required MMDevice Device { get; init; }
        public required WasapiCapture Capture { get; init; }
        public required BufferedWaveProvider Buffer { get; init; }
        public required ISampleProvider Samples { get; init; }
        public required float Volume { get; init; }
        public byte[] Scratch { get; set; } = [];
        public AudioBufferPolicy Policy { get; } = new();
    }

    private sealed class StereoProvider : ISampleProvider
    {
        private readonly ISampleProvider _source;
        private float[] _buffer = [];

        public WaveFormat WaveFormat { get; }

        public StereoProvider(ISampleProvider source)
        {
            _source = source;

            WaveFormat = WaveFormat.CreateIeeeFloatWaveFormat(
                source.WaveFormat.SampleRate, 2);
        }

        public int Read(float[] buffer, int offset, int count) =>
            Read(buffer.AsSpan(offset, count));

        public int Read(Span<float> buffer)
        {
            int channels = _source.WaveFormat.Channels;
            int frames = buffer.Length / 2;
            int required = frames * channels;

            if (_buffer.Length < required)
                _buffer = new float[required];

            int read = _source.Read(_buffer.AsSpan(0, required));
            int available = read / channels;

            for (int i = 0; i < available; i++)
            {
                int start = i * channels;

                float left = _buffer[start];
                float right = channels > 1
                    ? _buffer[start + 1]
                    : left;

                if (channels >= 3)
                {
                    float center = _buffer[start + 2] * 0.707f;
                    left += center;
                    right += center;
                }

                if (channels >= 6)
                {
                    left += _buffer[start + 4] * 0.707f;
                    right += _buffer[start + 5] * 0.707f;
                }

                if (channels >= 8)
                {
                    left += _buffer[start + 6] * 0.707f;
                    right += _buffer[start + 7] * 0.707f;
                }

                buffer[i * 2] =
                    Math.Clamp(left, -1f, 1f);

                buffer[i * 2 + 1] =
                    Math.Clamp(right, -1f, 1f);
            }

            return available * 2;
        }
    }

    private static string FindFFmpeg() => ClipForge.Helpers.FFmpegLocator.Find("ffmpeg.exe");

    private void AddAudio(
        string? id,
        bool loopback,
        float volume)
    {
        if (string.IsNullOrWhiteSpace(id))
            throw new InvalidOperationException(
                "Aucun périphérique audio sélectionné.");

        using var enumerator = new MMDeviceEnumerator();

        var device = enumerator.GetDevice(id);

        WasapiCapture capture = loopback
            ? new WasapiLoopbackCapture(device)
            : new WasapiCapture(device);

        try
        {
            var buffer = new BufferedWaveProvider(
                capture.WaveFormat,
                TimeSpan.FromMilliseconds(AudioBufferPolicy.CapacityMs))
            {
                DiscardOnBufferOverflow = true,
                ReadFully = true
            };

            ISampleProvider samples =
                buffer.ToSampleProvider();

            if (samples.WaveFormat.Channels != 2)
                samples = new StereoProvider(samples);

            if (samples.WaveFormat.SampleRate != 48000)
            {
                samples = new WdlResamplingSampleProvider(
                    samples, 48000);
            }

            capture.DataAvailable += (_, e) =>
            {
                buffer.AddSamples(
                    e.Buffer, 0, e.BytesRecorded);
            };

            capture.StartRecording();

            _inputs.Add(new AudioInput
            {
                Device = device,
                Capture = capture,
                Buffer = buffer,
                Samples = samples,
                Volume = Math.Clamp(volume, 0f, 1f)
            });
        }
        catch
        {
            capture.Dispose();
            device.Dispose();
            throw;
        }
    }

    public async Task StartAsync(CaptureSettings settings, bool requireNative = false)
    {
        if (_process is not null || _native is not null)
            throw new InvalidOperationException(
                "Replay déjà démarré.");

        int fps = Math.Clamp(settings.FPS, 30, 144);
        CaptureDiagnostics.Reset("Replay");
        var target = CaptureTargets.Resolve(settings);
        ActiveCaptureWindow = target.Key.StartsWith("window:",StringComparison.Ordinal) ? target.Handle : IntPtr.Zero;
        CaptureDiagnostics.Write($"Source={target.Label}; HWND/HMONITOR={target.Handle.ToInt64()}; FPS={fps}; EncoderPreference={settings.Encoder}; MultiTrack={settings.SeparateApplicationAudio}");
        NativeFallbackReason = "";
        bool nativeOnly=NativeReplayPolicy.RequiresNative(settings.ExperimentalNativeReplay,requireNative);
        CaptureDiagnostics.Write("Replay engine requested: "+(nativeOnly?"ESALT Core (strict)":"FFmpeg (explicit compatibility mode)"));
        if (nativeOnly)
        {
            string? reason = NativeReplayService.Incompatible(settings,target);
            if (reason is null)
            {
                var native = new NativeReplayService();
                try
                {
                    await native.StartAsync(settings,AutomaticGamePid);
                    _native = native;
                    ActiveEncoder = new EncoderProfile("h264_nvenc","ESALT Core (NVENC natif)",true,null);
                    CaptureDiagnostics.Write("Native replay started");
                    return;
                }
                catch (Exception ex)
                {
                    reason = ex.Message;
                    try { await native.StopAsync(); }
                    catch(Exception cleanup) { CaptureDiagnostics.Write("Native cleanup: "+cleanup.Message); }
                }
            }
            NativeFallbackReason = reason ?? "Moteur natif indisponible";
            CaptureDiagnostics.Write("Native replay unavailable: " + NativeFallbackReason);
            throw new InvalidOperationException("ESALT Core indisponible : "+NativeFallbackReason+" (FFmpeg non démarré). Désactive ESALT Core uniquement si tu souhaites utiliser FFmpeg.");
        }
        CaptureDiagnostics.Write("Starting FFmpeg replay (compatibility mode explicitly selected)");
        ActiveEncoder = await VideoEncoder.SelectAsync(settings.Encoder, fps, "native", settings.Quality, replay: true, target: target);

        fps=ActiveEncoder.EffectiveFps(fps);
        CaptureDiagnostics.Write("Selected encoder: " + ActiveEncoder.Description + $"; effective FPS={fps}");
        lock (_logLock) _lastError = "";
        _hasBufferedClip = false;

        _seconds = Math.Clamp(
            settings.ReplaySeconds, 5, 600);

        _directory = Path.Combine(
            Path.GetTempPath(),
            "ClipForgeReplay",
            Guid.NewGuid().ToString());

        Directory.CreateDirectory(_directory);

        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        _multiTrack = settings.SeparateApplicationAudio;

        _gameTrackVolume =
            (float)Math.Clamp(
                settings.GameAudioVolume / 100.0,
                0.0, 1.0);

        _processTracks.Clear();
        _processTasks.Clear();

        if (_multiTrack)
        {
            bool auto = settings.AutoDetectGame;
            string[] names = GameDetectionRules.TrackNames(auto,settings.TrackedApplications);

            _trackNames =
            [
                names.ElementAtOrDefault(0) ?? "Piste libre 1",
                names.ElementAtOrDefault(1) ?? "Piste libre 2",
                names.ElementAtOrDefault(2) ?? "Piste libre 3",
                "Microphone"
            ];

            if (settings.GameAudioEnabled)
            {
                for (int i=0;i<names.Length;i++)
                {
                    var track = auto && i==0
                        ? new ProcessAudioTrack(names[i],dynamicPid:AutomaticGamePid)
                        : new ProcessAudioTrack(names[i],excludedPid:auto ? AutomaticGamePid : null);

                    _processTracks.Add(track);

                    _processTasks.Add(
                        Task.Run(
                            () => track.RunAsync(token)));
                }
            }
        }

        string pipeName =
            "ClipForge_" + Guid.NewGuid().ToString("N");

        try
        {
            if (settings.MicrophoneEnabled)
            {
                AddAudio(
                    settings.MicrophoneId,
                    false,
                    (float)(settings.MicrophoneVolume / 100));
            }

            if (settings.GameAudioEnabled && !_multiTrack)
            {
                AddAudio(
                    settings.SpeakerId,
                    true,
                    (float)(settings.GameAudioVolume / 100));
            }

            bool audio = _multiTrack || _inputs.Count > 0;

            if (audio)
            {
                _pipe = new NamedPipeServerStream(
                    pipeName,
                    PipeDirection.Out,
                    1,
                    PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly,
                    inBufferSize:0,outBufferSize:65536);

                _audioTask = Task.Run(
                    () => _multiTrack ? StreamMultiTrackAsync(token) : StreamAudioAsync(token));
            }

            // Selected profile has passed a real screen encoding probe.

            var info = new ProcessStartInfo
            {
                FileName = FindFFmpeg(),
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardError = true,
                RedirectStandardOutput = !target.Gpu,
                WorkingDirectory = _directory
            };

            var args = info.ArgumentList;

            foreach (string value in new[]
            {
                "-y",
                "-hide_banner",
                "-loglevel", "warning", "-nostats"
            })
                args.Add(value);

            if (!target.Gpu)
                foreach (string value in new[] { "-stats_period", "10", "-progress", "pipe:1" }) args.Add(value);

            foreach (string value in target.Arguments(fps)) args.Add(value);

            if (audio)
            {
                // Raw PCM has a known format; avoid a long pre-read before WGC starts.
                if (!target.Gpu) foreach (string value in new[] { "-probesize", "32", "-analyzeduration", "1" }) args.Add(value);
                foreach (string value in new[]
                {
                    "-f", "s16le",
                    "-ar", "48000",
                    "-ac", (_multiTrack ? "8" : "2"),
                    "-i", $@"\\.\pipe\{pipeName}"
                })
                    args.Add(value);
            }

            foreach (string value in target.VideoMappingArguments(fps, ActiveEncoder!.Filter))
                args.Add(value);
            foreach (string value in ActiveEncoder!.Arguments(fps, settings.Quality, replay: true, target: target))
                args.Add(value);

            if (audio)
            {
                if (_multiTrack)
                {
                    string graph =
                        $"[{target.AudioInputIndex}:a]asplit=4[a][b][c][d];" +
                        "[a]pan=stereo|c0=c0|c1=c1[t0];" +
                        "[b]pan=stereo|c0=c2|c1=c3[t1];" +
                        "[c]pan=stereo|c0=c4|c1=c5[t2];" +
                        "[d]pan=stereo|c0=c6|c1=c7[t3];" +
                        "[t0]asplit=2[o0][m0];" +
                        "[t1]asplit=2[o1][m1];" +
                        "[t2]asplit=2[o2][m2];" +
                        "[t3]asplit=2[o3][m3];" +
                        "[m0][m1][m2][m3]amix=inputs=4:normalize=0,alimiter=limit=0.95:level=0:latency=1[mix]";

                    args.Add("-filter_complex");
                    args.Add(graph);

                    foreach (string track in new[]
                    {
                        "[mix]", "[o0]", "[o1]",
                        "[o2]", "[o3]"
                    })
                    {
                        args.Add("-map");
                        args.Add(track);
                    }
                }
                else
                {
                    args.Add("-map");
                    args.Add($"{target.AudioInputIndex}:a:0");
                }

                foreach (string value in new[]
                {
                    "-c:a", "aac",
                    "-profile:a", "aac_low",
                    "-b:a", $"{settings.AudioBitrate}k",
                    "-ar", "48000",
                    "-ac", "2"
                })
                    args.Add(value);
            }

            foreach (string value in new[]
            {
                "-f", "segment",
                "-segment_time", "2",
                "-segment_format", "mpegts",
                "-reset_timestamps", "1",
                "segment_%08d.ts"
            })
                args.Add(value);

            CaptureDiagnostics.Command("Replay command", info);
            _process = Process.Start(info)
                ?? throw new InvalidOperationException(
                    "Impossible de démarrer FFmpeg.");

            _process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data is not null)
                {
                    AppendError(e.Data);
                    CaptureDiagnostics.Write("FFmpeg: " + e.Data);
                }
            };

            _process.BeginErrorReadLine();
            if (!target.Gpu)
            {
                var progress = new System.Text.StringBuilder(256);
                _process.OutputDataReceived += (_, e) =>
                {
                    if (e.Data is not string line) return;
                    if (line.StartsWith("progress=", StringComparison.Ordinal))
                    {
                        if (progress.Length > 0) CaptureDiagnostics.Write("Progress: " + progress);
                        progress.Clear();
                    }
                    else if (line.StartsWith("frame=", StringComparison.Ordinal) ||
                             line.StartsWith("fps=", StringComparison.Ordinal) ||
                             line.StartsWith("dup_frames=", StringComparison.Ordinal) ||
                             line.StartsWith("drop_frames=", StringComparison.Ordinal) ||
                             line.StartsWith("speed=", StringComparison.Ordinal) ||
                             line.StartsWith("out_time=", StringComparison.Ordinal))
                    {
                        progress.Append(line).Append(' ');
                    }
                };
                _process.BeginOutputReadLine();
            }

            _cleanupTask = Task.Run(
                () => CleanupLoopAsync(token));

            // Do not report a live replay until a complete segment exists.
            var startup = Stopwatch.StartNew();
            while (startup.Elapsed < TimeSpan.FromSeconds(15))
            {
                if (_process.HasExited || HasWorkerFailure)
                    throw new InvalidOperationException($"FFmpeg / audio : {LastError}");
                if (_hasBufferedClip) return;
                await Task.Delay(200, token);
            }
            throw new TimeoutException("Le replay n'a produit aucun segment complet en 15 secondes. " + LastError);
        }
        catch
        {
            await StopAsync();
            throw;
        }
    }

    private static bool PrepareEndpointBuffer(AudioInput input)
    {
        int rate=input.Buffer.WaveFormat.AverageBytesPerSecond;
        int alignment=input.Buffer.WaveFormat.BlockAlign;
        if(alignment<=0||rate<=0)return false;
        int required=Math.Max(alignment,rate/50/alignment*alignment); // 20 ms
        if(!input.Policy.Prepare(input.Buffer.BufferedBytes,rate,alignment,required,out int discard))return false;
        int scratchLength=Math.Max(alignment,4096/alignment*alignment);
        if(discard>0&&input.Scratch.Length!=scratchLength)input.Scratch=new byte[scratchLength];
        while(discard>0)
        {
            int length=Math.Min(discard,input.Scratch.Length);
            int removed=input.Buffer.Read(input.Scratch.AsSpan(0,length));
            if(removed<=0)break;
            input.Policy.RecordDiscard(removed);
            discard-=removed;
        }
        return true;
    }

    private void LogAudioBufferSummary()
    {
        foreach(var track in _processTracks)CaptureDiagnostics.Write(track.DiagnosticSummary);
        for(int i=0;i<_inputs.Count;i++)
        {
            var input=_inputs[i];
            CaptureDiagnostics.Write($"Audio périphérique {i+1}: sous-alimentations={input.Policy.Underruns}, octets écartés={input.Policy.DiscardedBytes}");
        }
    }

    private async Task StreamAudioAsync(
        CancellationToken token)
    {
        try
        {
            await _pipe!.WaitForConnectionAsync(token);

            const int sampleCount = 1920;
            const int byteCount = sampleCount * 2;

            byte[] output = new byte[byteCount];

            float[] input = new float[sampleCount];
            float[] mixed = new float[sampleCount];

            foreach (var source in _inputs)
                source.Buffer.ClearBuffer();

            var clock = Stopwatch.StartNew();
            long framesSent = 0;
            while (!token.IsCancellationRequested)
            {
                double remainingMs = framesSent * 1000.0 / 48000.0 - clock.Elapsed.TotalMilliseconds;
                if (remainingMs > 0) await Task.Delay(TimeSpan.FromMilliseconds(remainingMs), token);
                Array.Clear(mixed);

                foreach (var source in _inputs)
                {
                    if(!PrepareEndpointBuffer(source))continue;

                    int read = source.Samples.Read(input.AsSpan(0, sampleCount));

                    for (int i = 0; i < read; i++)
                    {
                        mixed[i] +=
                            input[i] * source.Volume;
                    }
                }

                for (int i = 0; i < sampleCount; i++)
                {
                    float value = Math.Clamp(
                        mixed[i], -0.98f, 0.98f);

                    short sample =
                        (short)(value * 32767f);

                    output[i * 2] =
                        (byte)(sample & 255);

                    output[i * 2 + 1] =
                        (byte)(sample >> 8);
                }

                await _pipe.WriteAsync(
                    output.AsMemory(), token);
                framesSent += sampleCount / 2;
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (IOException ex)
        {
            if (!token.IsCancellationRequested) AppendError("Audio : " + ex.Message);
        }
        catch (ObjectDisposedException) { }
        catch (Exception ex) { AppendError("Audio : " + ex.Message); }
    }

    private string[] GetSegments()
    {
        if (_directory is null)
            return [];

        var files = Directory.GetFiles(_directory, "segment_*.ts");
        Array.Sort(files, StringComparer.Ordinal);
        return files;
    }

    private async Task CleanupLoopAsync(
        CancellationToken token)
    {
        try
        {
            int diskCheck = 0;
            int keep = (int)Math.Ceiling(_seconds / 2.0) + 2;
            bool guard=ActiveEncoder is {SafeMode:true} || ActiveEncoder?.Codec=="h264_amf";
            string? lastCompleted=null;
            long lastAdvance=Environment.TickCount64;
            while (!token.IsCancellationRequested)
            {
                await Task.Delay(1000, token);

                lock (_fileLock)
                {
                    var files = GetSegments();
                    _hasBufferedClip = files.Length >= 2;
                    if(guard)
                    {
                        string? completed=files.Length>=2?files[^2]:null;
                        if(completed is not null&&completed!=lastCompleted)
                        {
                            lastCompleted=completed;lastAdvance=Environment.TickCount64;
                        }
                        if(AmdReplayHealth.IsStalled(Environment.TickCount64,lastAdvance))
                        {
                            _hasBufferedClip=false;
                            const string reason="AMD/compatibilité : aucun nouveau segment complet depuis 12 secondes. Essaie le mode AMD compatibilité ou la source GDI en fenêtré sans bordure.";
                            AppendError(reason);CaptureDiagnostics.Write(reason);
                            return;
                        }
                    }

                    int expired = Math.Max(0, files.Length - keep);
                    for (int i = 0; i < expired; i++)
                    {
                        try
                        {
                            File.Delete(files[i]);
                        }
                        catch (IOException) { }
                        catch (UnauthorizedAccessException ex) { Debug.WriteLine(ex); }
                    }
                }
                if (diskCheck++ % 5 == 0 && _directory is not null)
                {
                    var root = Path.GetPathRoot(_directory);
                    if (root is not null && new DriveInfo(root).AvailableFreeSpace < 512L * 1024 * 1024)
                    {
                        AppendError("Moins de 512 Mio libres sur le disque du tampon. Replay arrêté pour protéger le système.");
                        return;
                    }
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { AppendError("Tampon : " + ex.Message); }
    }

    // Completed segments are immutable. A hard link pins the data while cleanup
    // removes the original name. If the filesystem cannot link, copy normally.
    [DllImport("kernel32.dll", EntryPoint = "CreateHardLinkW", CharSet = CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateHardLink(string newFileName, string existingFileName, IntPtr reserved);

    private static void SnapshotSegment(string source, string destination)
    {
        if (!CreateHardLink(destination, source, IntPtr.Zero))
            File.Copy(source, destination);
    }

    public Task<string> SaveClipAsync(string? gameName = null) => _native is { } native ? native.SaveAsync(gameName) : Task.Run(() => ExportClipAsync(gameName));

    private async Task<string> ExportClipAsync(string? gameName)
    {
        if (!IsRunning)
            throw new InvalidOperationException(
                "Active d'abord le replay instantané.");

        string exportDirectory = Path.Combine(
            Path.GetTempPath(),
            "ClipForgeExport",
            Guid.NewGuid().ToString());

        Directory.CreateDirectory(exportDirectory);
        string? pendingOutput = null;
        string? pendingTracks = null;
        string? publishedTracks = null;
        bool committed = false;

        try
        {
            var names = new List<string>();

            lock (_fileLock)
            {
                var files = GetSegments();

                int count =
                    (int)Math.Ceiling(_seconds / 2.0);

                int completed = Math.Max(0, files.Length - 1);
                int start = Math.Max(0, completed - count);

                if (start == completed)
                {
                    throw new InvalidOperationException(
                        "Le tampon est encore vide.");
                }

                for (int i = start; i < completed; i++)
                {
                    string file = files[i];
                    string name = Path.GetFileName(file);

                    SnapshotSegment(file, Path.Combine(exportDirectory, name));

                    names.Add($"file '{name}'");
                }
            }

            string listPath = Path.Combine(
                exportDirectory, "segments.txt");

            File.WriteAllLines(listPath, names);

            string clipsDirectory = Path.Combine(
                Environment.GetFolderPath(
                    Environment.SpecialFolder.MyVideos),
                "ClipForge");

            Directory.CreateDirectory(clipsDirectory);

            string output = Path.Combine(
                clipsDirectory,
                $"Replay_{GameDetectionRules.FilePrefix(gameName)}{DateTime.Now:yyyy-MM-dd_HH-mm-ss-fff}.mp4");

            pendingOutput = output + ".partial";
            var info = new ProcessStartInfo
            {
                FileName = FindFFmpeg(),
                WorkingDirectory = exportDirectory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardError = true
            };

            foreach (string value in new[]
            {
                "-y",
                "-hide_banner",
                "-loglevel", "error",
                "-f", "concat",
                "-safe", "0",
                "-i", listPath,
                "-map", "0:v:0", "-map", "0:a:0?", "-c", "copy",
                "-t", _seconds.ToString(),
                "-movflags", "+faststart",
                "-f", "mp4", pendingOutput
            })
                info.ArgumentList.Add(value);

            // The public MP4 has just one stereo mix; the editor reads a separate
            // audio-only MP4 container with the original independent AAC tracks.
            if (_multiTrack)
            {
                pendingTracks = output + ".tracks.m4a.partial";
                for (int i = 0; i < 4; i++)
                {
                    info.ArgumentList.Add("-map");
                    info.ArgumentList.Add($"0:a:{i + 1}");
                    info.ArgumentList.Add($"-metadata:s:a:{i}");
                    info.ArgumentList.Add($"handler_name={_trackNames[i]}");
                    info.ArgumentList.Add($"-disposition:a:{i}");
                    info.ArgumentList.Add(i == 0 ? "default" : "0");
                }
                foreach (string value in new[] { "-vn", "-c:a", "copy", "-t", _seconds.ToString(), "-movflags", "+faststart", "-f", "mp4", pendingTracks })
                    info.ArgumentList.Add(value);
            }

            CaptureDiagnostics.Command("Export command", info);
            using var process = Process.Start(info)
                ?? throw new InvalidOperationException(
                    "Impossible d'exporter le clip.");

            ClipForge.Helpers.BackgroundProcessPriority.TryLower(process);
            var errorTask = ClipForge.Helpers.BoundedToolOutput.ReadAsync(process.StandardError, 8192, keepTail: true);
            try
            {
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(3));
            }
            catch (TimeoutException)
            {
                if (!process.HasExited) process.Kill(true);
                await process.WaitForExitAsync();
                await errorTask;
                throw new TimeoutException("L’export a dépassé le délai autorisé.");
            }
            string errors = (await errorTask).Text;

            if (process.ExitCode != 0)
                throw new InvalidOperationException(errors);

            if (pendingTracks is not null)
            {
                File.Move(pendingTracks, output + ".tracks.m4a");
                publishedTracks = output + ".tracks.m4a";
            }
            File.Move(pendingOutput, output);
            committed = true;
            LogAudioBufferSummary();
            return output;
        }
        finally
        {
            try { if (pendingOutput is not null) File.Delete(pendingOutput); } catch (IOException) { }
            try { if (pendingTracks is not null) File.Delete(pendingTracks); } catch (IOException) { }
            try { if (!committed && publishedTracks is not null) File.Delete(publishedTracks); } catch (IOException) { }
            try { Directory.Delete(exportDirectory, true); } catch (IOException) { }
        }
    }

    public async Task StopAsync()
    {
        _hasBufferedClip = false;
        ActiveEncoder = null;
        if (_native is { } native)
        {
            try { await native.StopAsync(); } finally { _native = null; }
        }
        if (_process is not null)
        {
            var process = _process;

            try
            {
                if (!process.HasExited)
                {
                    try
                    {
                        await process.StandardInput
                            .WriteLineAsync("q");

                        await process.StandardInput
                            .FlushAsync();

                        await process.WaitForExitAsync()
                            .WaitAsync(TimeSpan.FromSeconds(5));
                    }
                    catch
                    {
                        if (!process.HasExited)
                        {
                            process.Kill(true);
                            await process.WaitForExitAsync();
                        }
                    }
                }
            }
            catch (Exception ex) { AppendError("Arrêt FFmpeg : " + ex.Message); }
            finally
            {
                process.Dispose();
                _process = null;
            }
        }

        _cts?.Cancel();
        _pipe?.Dispose();

        if (_audioTask is not null)
        {
            try { await _audioTask; }
            catch { }
        }

        if (_cleanupTask is not null)
        {
            try { await _cleanupTask; }
            catch { }
        }

        foreach (var source in _inputs)
        {
            try
            {
                source.Capture.StopRecording();
            }
            catch { }

            try { source.Capture.Dispose(); } catch (Exception ex) { Debug.WriteLine(ex); }
            try { source.Device.Dispose(); } catch (Exception ex) { Debug.WriteLine(ex); }
        }

        _inputs.Clear();

        foreach (var task in _processTasks)
        {
            try { await task; }
            catch { }
        }

        _processTasks.Clear();
        _processTracks.Clear();

        _cts?.Dispose();

        _cts = null;
        _pipe = null;
        _audioTask = null;
        _cleanupTask = null;

        if (_directory is not null &&
            Directory.Exists(_directory))
        {
            try { Directory.Delete(_directory, true); } catch (IOException ex) { Debug.WriteLine(ex); }
            catch (UnauthorizedAccessException ex) { Debug.WriteLine(ex); }
        }

        _directory = null;
        _hasBufferedClip = false;
    }

    private async Task StreamMultiTrackAsync(
        CancellationToken token)
    {
        try
        {
            await _pipe!.WaitForConnectionAsync(token);

            const int frames = 960;
            const int channels = 8;

            float[][] tracks =
            [
                new float[frames * 2],
                new float[frames * 2],
                new float[frames * 2],
                new float[frames * 2]
            ];

            byte[] output =
                new byte[frames * channels * 2];

            foreach (var input in _inputs)
                input.Buffer.ClearBuffer();

            foreach (var track in _processTracks)
                track.ClearBuffer();

            var clock = Stopwatch.StartNew();

            long framesSent = 0;

            while (!token.IsCancellationRequested)
            {
                double targetMs =
                    framesSent * 1000.0 / 48000.0;

                double remainingMs =
                    targetMs - clock.Elapsed.TotalMilliseconds;

                if (remainingMs > 0)
                {
                    await Task.Delay(
                        TimeSpan.FromMilliseconds(remainingMs),
                        token);
                }
                foreach (var track in tracks)
                    Array.Clear(track);

                for (int i = 0;
                     i < Math.Min(3, _processTracks.Count);
                     i++)
                {
                    _processTracks[i].Read(tracks[i]);

                    for (int s = 0; s < tracks[i].Length; s++)
                        tracks[i][s] *= _gameTrackVolume;
                }

                if (_inputs.Count > 0)
                {
                    var mic = _inputs[0];

                    int read = PrepareEndpointBuffer(mic) ? mic.Samples.Read(tracks[3].AsSpan()) : 0;

                    for (int i = 0; i < read; i++)
                    {
                        tracks[3][i] *= mic.Volume;
                    }
                }

                for (int frame = 0; frame < frames; frame++)
                {
                    for (int track = 0; track < 4; track++)
                    {
                        for (int side = 0; side < 2; side++)
                        {
                            float value = tracks[track]
                                [frame * 2 + side];

                            short sample = (short)(
                                Math.Clamp(value, -0.98f, 0.98f)
                                * 32767f);

                            int index =
                                (frame * channels +
                                 track * 2 + side) * 2;

                            output[index] =
                                (byte)(sample & 255);

                            output[index + 1] =
                                (byte)(sample >> 8);
                        }
                    }
                }

                await _pipe.WriteAsync(
                    output.AsMemory(), token);

                framesSent += frames;
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (IOException ex)
        {
            if (!token.IsCancellationRequested) AppendError("Audio multipiste : " + ex.Message);
        }
        catch (ObjectDisposedException) { }
        catch (Exception ex) { AppendError("Audio multipiste : " + ex.Message); }
    }
}









#pragma warning restore CS0618


