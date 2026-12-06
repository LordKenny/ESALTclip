#pragma warning disable CS0618
// Legacy WASAPI capture retained for compatibility.

using System.IO;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace ClipForge.Audio;

public sealed class AudioCaptureService
{
    private sealed class AudioTrack
    {
        public required MMDevice Device { get; init; }
        public required WasapiCapture Capture { get; init; }
        public required string RawPath { get; init; }
        public required string OutputPath { get; init; }
        public required float Volume { get; init; }

        public required WaveFileWriter Writer { get; init; }

        public TaskCompletionSource<bool> Stopped { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private readonly List<AudioTrack> _tracks = new();

    public bool IsRecording { get; private set; }

    public async Task StartAsync(
        string outputDirectory,
        string? microphoneId,
        string? speakerId,
        bool microphoneEnabled,
        bool gameAudioEnabled,
        float microphoneVolume,
        float gameAudioVolume)
    {
        if (IsRecording)
            throw new InvalidOperationException(
                "Un enregistrement est déjà en cours.");

        Directory.CreateDirectory(outputDirectory);

        try
        {
            if (microphoneEnabled)
            {
                if (string.IsNullOrWhiteSpace(microphoneId))
                    throw new InvalidOperationException(
                        "Aucun microphone sélectionné.");

                StartTrack(
                    microphoneId,
                    false,
                    outputDirectory,
                    "microphone",
                    microphoneVolume);
            }

            if (gameAudioEnabled)
            {
                if (string.IsNullOrWhiteSpace(speakerId))
                    throw new InvalidOperationException(
                        "Aucune sortie audio sélectionnée.");

                StartTrack(
                    speakerId,
                    true,
                    outputDirectory,
                    "game",
                    gameAudioVolume);
            }

            IsRecording = true;
        }
        catch
        {
            await StopAsync();
            throw;
        }
    }

    private void StartTrack(
        string deviceId,
        bool loopback,
        string directory,
        string name,
        float volume)
    {
        using var enumerator = new MMDeviceEnumerator();

        var device = enumerator.GetDevice(deviceId);

        WasapiCapture capture = loopback
            ? new WasapiLoopbackCapture(device)
            : new WasapiCapture(device);

        string rawPath = Path.Combine(
            directory, $"{name}.raw.wav");

        string outputPath = Path.Combine(
            directory, $"{name}.wav");

        var writer = new WaveFileWriter(
            rawPath, capture.WaveFormat);

        var track = new AudioTrack
        {
            Device = device,
            Capture = capture,
            Writer = writer,
            RawPath = rawPath,
            OutputPath = outputPath,
            Volume = Math.Clamp(volume, 0f, 1f)
        };

        capture.DataAvailable += (_, e) =>
        {
            writer.Write(e.Buffer, 0, e.BytesRecorded);
        };

        capture.RecordingStopped += (_, e) =>
        {
            writer.Dispose();

            if (e.Exception is not null)
                track.Stopped.TrySetException(e.Exception);
            else
                track.Stopped.TrySetResult(true);
        };

        try
        {
            capture.StartRecording();
            _tracks.Add(track);
        }
        catch
        {
            writer.Dispose();
            capture.Dispose();
            device.Dispose();
            throw;
        }
    }

    public async Task StopAsync()
    {
        var tracks = _tracks.ToArray();
        _tracks.Clear();

        try
        {
            foreach (var track in tracks)
            {
                try { track.Capture.StopRecording(); }
                catch (Exception ex) { track.Stopped.TrySetException(ex); }
            }
            await Task.WhenAll(tracks.Select(t => t.Stopped.Task))
                .WaitAsync(TimeSpan.FromSeconds(10));

            await Task.Run(() =>
            {
                foreach (var track in tracks)
                {
                    using (var reader =
                        new AudioFileReader(track.RawPath))
                    {
                        var volumeProvider =
                            new VolumeSampleProvider(reader)
                            {
                                Volume = track.Volume
                            };

                        WaveFileWriter.CreateWaveFile16(
                            track.OutputPath,
                            volumeProvider);
                    }

                    File.Delete(track.RawPath);
                }
            });
        }
        finally
        {
            foreach (var track in tracks)
            {
                try { track.Capture.Dispose(); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
                try { track.Writer.Dispose(); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
                try { track.Device.Dispose(); } catch (Exception ex) { System.Diagnostics.Debug.WriteLine(ex); }
            }

            IsRecording = false;
        }
    }
}

#pragma warning restore CS0618
