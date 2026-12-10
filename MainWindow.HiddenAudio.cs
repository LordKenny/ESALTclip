using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using ClipForge.Helpers;

namespace ClipForge;

public partial class MainWindow
{
    private static readonly Key[] HiddenSequence =
        [Key.O, Key.R, Key.N, Key.E, Key.L, Key.L, Key.A];
    private int _hiddenSequencePosition;
    private long _hiddenLastKey;
    private bool _hiddenAudioLoading;
    private bool _hiddenAudioClosed;
    private MediaPlayer? _hiddenAudioPlayer;
    private string? _hiddenTemporaryWave;

    private void InitializeHiddenAudio()
    {
        PreviewKeyDown += HiddenAudioKeyDown;
        Deactivated += (_, _) => _hiddenSequencePosition = 0;
        IsVisibleChanged += (_, _) => { if (!IsVisible) _hiddenSequencePosition = 0; };
        Closed += (_, _) =>
        {
            _hiddenAudioClosed = true;
            PreviewKeyDown -= HiddenAudioKeyDown;
            CloseHiddenAudio();
        };
    }

    private async void HiddenAudioKeyDown(object sender, KeyEventArgs e)
    {
        // Only ordinary keys routed to our active window. No global keyboard hook,
        // no recording of key text, and no trigger while editing an input field.
        if (!IsActive || !IsVisible || WindowState == WindowState.Minimized ||
            _shutdownInProgress || _closeRequested ||
            Keyboard.FocusedElement is TextBoxBase or PasswordBox ||
            (Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt | ModifierKeys.Windows)) != 0)
        {
            _hiddenSequencePosition = 0;
            return;
        }
        if (e.IsRepeat || e.Key is Key.LeftShift or Key.RightShift) return;
        long now = Stopwatch.GetTimestamp();
        if (_hiddenSequencePosition > 0 &&
            Stopwatch.GetElapsedTime(_hiddenLastKey, now) > TimeSpan.FromSeconds(4))
            _hiddenSequencePosition = 0;
        _hiddenLastKey = now;
        if (e.Key == Key.Space && _hiddenSequencePosition > 0) return;

        if (e.Key == HiddenSequence[_hiddenSequencePosition]) _hiddenSequencePosition++;
        else _hiddenSequencePosition = e.Key == HiddenSequence[0] ? 1 : 0;
        if (_hiddenSequencePosition != HiddenSequence.Length) return;
        _hiddenSequencePosition = 0;
        // Don't consume ordinary keyboard events or modify capture preferences.
        if (_hiddenAudioLoading || _hiddenAudioPlayer is not null) return;
        _hiddenAudioLoading = true;
        try { await PlayHiddenAudioAsync(); }
        catch (Exception ex) { Debug.WriteLine("Hidden audio: " + ex.Message); CloseHiddenAudio(); }
        finally { _hiddenAudioLoading = false; }
    }

    private async Task PlayHiddenAudioAsync()
    {
        string local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClipForge");
        string assets = Path.Combine(AppContext.BaseDirectory, "Assets");
        string? path = new[]
        {
            Path.Combine(local, "easteregg.wav"), Path.Combine(local, "easteregg.ogg"),
            Path.Combine(assets, "easteregg.wav"), Path.Combine(assets, "easteregg.ogg")
        }.FirstOrDefault(File.Exists);
        if (path is null) return;

        // Ogg/Opus support varies between Windows installations. Decode only on
        // demand; the packaged WAV plays without FFmpeg or additional codecs.
        if (string.Equals(Path.GetExtension(path), ".ogg", StringComparison.OrdinalIgnoreCase))
        {
            string wave = Path.Combine(Path.GetTempPath(), "ESALT-egg-" + Guid.NewGuid().ToString("N") + ".wav");
            _hiddenTemporaryWave = wave;
            var psi = new ProcessStartInfo(FFmpegLocator.Find("ffmpeg.exe"))
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true
            };
            foreach (var arg in new[] { "-nostdin", "-hide_banner", "-loglevel", "error", "-n",
                "-i", path, "-map", "0:a:0", "-vn", "-t", "15", "-ac", "2", "-ar", "48000",
                "-c:a", "pcm_s16le", wave })
                psi.ArgumentList.Add(arg);
            using var process = Process.Start(psi) ?? throw new InvalidOperationException("Audio decoder unavailable.");
            BackgroundProcessPriority.TryLower(process);
            var errors = BoundedToolOutput.ReadAsync(process.StandardError, 4096, keepTail: true);
            try { await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10)); }
            catch (TimeoutException)
            {
                if (!process.HasExited) process.Kill(true);
                await process.WaitForExitAsync();
                await errors;
                throw;
            }
            var detail = (await errors).Text;
            _hiddenTemporaryWave = wave;
            if (process.ExitCode != 0 || !File.Exists(wave))
                throw new InvalidOperationException(detail);
            path = wave;
        }

        if (_hiddenAudioClosed || _shutdownInProgress || !IsActive)
        {
            CloseHiddenAudio();
            return;
        }

        var player = new MediaPlayer { Volume = 0.65 };
        _hiddenAudioPlayer = player;
        player.MediaEnded += (_, _) => { if (ReferenceEquals(_hiddenAudioPlayer, player)) CloseHiddenAudio(); };
        player.MediaFailed += (_, _) => { if (ReferenceEquals(_hiddenAudioPlayer, player)) CloseHiddenAudio(); };
        player.Open(new Uri(path, UriKind.Absolute));
        player.Play();
    }

    private void CloseHiddenAudio()
    {
        var player = _hiddenAudioPlayer;
        _hiddenAudioPlayer = null;
        player?.Close();
        if (_hiddenTemporaryWave is { } path)
        {
            _hiddenTemporaryWave = null;
            try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
