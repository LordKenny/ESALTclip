using System.Diagnostics;
using System.IO;
using System.Text;
using ClipForge.Configuration;
using ClipForge.Helpers;

namespace ClipForge.Capture;

// Native process isolation keeps a driver fault out of the WPF host.
internal sealed class NativeReplayService
{
    private Process? _process;
    private volatile bool _failed;
    private readonly object _log = new();
    private string _lastError = "";
    private readonly SemaphoreSlim _commands = new(1,1);
    public bool IsRunning => _process is { HasExited: false } && !_failed;
    public bool HasFailed => _failed || _process is { HasExited: true };
    public string LastError { get { lock (_log) return _lastError; } }
    internal static string? Incompatible(CaptureSettings s,CaptureTarget t)
    {
        if (!t.Gpu || t.Key != "gpu") return "Source DXGI requise";
        if (s.Encoder is not ("auto" or "nvenc")) return "Encodeur NVIDIA requis";
        if (s.FPS != 60 || s.ReplaySeconds is < 5 or > 60) return "Profil natif : 60 FPS et 5–60 s";
        if (s.SeparateApplicationAudio) return "Pistes par application non prises en charge";
        return null;
    }
    private void Log(string message)
    {
        lock (_log)
        {
            _lastError += message + Environment.NewLine;
            if (_lastError.Length > 8192) _lastError = _lastError[^8192..];
        }
        Debug.WriteLine(message);
    }
    public async Task StartAsync(CaptureSettings settings)
    {
        var file = Path.Combine(AppContext.BaseDirectory,"NativeCore","EsaltCoreWorker.exe");
        if (!File.Exists(file)) throw new FileNotFoundException("ESALT Core non installé.");
        var psi = new ProcessStartInfo(file)
        {
            UseShellExecute=false, CreateNoWindow=true, RedirectStandardInput=true,
            RedirectStandardOutput=true, RedirectStandardError=true,
            StandardInputEncoding=new UTF8Encoding(false),StandardOutputEncoding=Encoding.UTF8,
            StandardErrorEncoding=Encoding.UTF8, WorkingDirectory=Path.GetDirectoryName(file)!
        };
        foreach (var a in new[] {
            settings.ReplaySeconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Math.Clamp(settings.Quality,15,35).ToString(System.Globalization.CultureInfo.InvariantCulture),
            settings.GameAudioEnabled ? settings.SpeakerId ?? "" : "-",
            settings.MicrophoneEnabled ? settings.MicrophoneId ?? "" : "-",
            ((int)Math.Clamp(settings.GameAudioVolume,0,100)).ToString(System.Globalization.CultureInfo.InvariantCulture),
            ((int)Math.Clamp(settings.MicrophoneVolume,0,100)).ToString(System.Globalization.CultureInfo.InvariantCulture)
        }) psi.ArgumentList.Add(a);
        _process=Process.Start(psi) ?? throw new InvalidOperationException("Démarrage ESALT Core impossible.");
        _process.ErrorDataReceived += (_,e) =>
        {
            if (e.Data is not { } line) return;
            Log(line);
            if (line.StartsWith("FATAL",StringComparison.Ordinal)) _failed=true;
        };
        _process.BeginErrorReadLine();
        var response=await _process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(15));
        if (response!="READY" || !IsRunning)
            throw new InvalidOperationException("ESALT Core : " + (LastError.Length == 0 ? "initialisation échouée" : LastError.Trim()));
    }
    public async Task<string> SaveAsync(string? gameName)
    {
        await _commands.WaitAsync();
        string? path=null;
        try
        {
            if (!IsRunning || _process is null) throw new InvalidOperationException("Replay natif indisponible.");
            string dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),"ClipForge");
            Directory.CreateDirectory(dir);
            path=Path.Combine(dir,$"Replay_{GameDetectionRules.FilePrefix(gameName)}{DateTime.Now:yyyy-MM-dd_HH-mm-ss-fff}.mp4");
            await _process.StandardInput.WriteLineAsync("SAVE " + path);
            await _process.StandardInput.FlushAsync();
            var response=await _process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromMinutes(2));
            if (response!="SAVED" || !File.Exists(path)) throw new InvalidOperationException("Export ESALT Core : " + response + " " + LastError);
            return path;
        }
        catch (TimeoutException)
        {
            _failed=true;
            if (_process is { HasExited:false } p) { try { p.Kill(true); await p.WaitForExitAsync(); } catch(Exception ex){Log(ex.Message);} }
            throw;
        }
        finally
        {
            if (path is not null) {try {File.Delete(path+".partial.mp4");}catch(IOException){}catch(UnauthorizedAccessException){}}
            _commands.Release();
        }
    }
    public async Task StopAsync()
    {
        await _commands.WaitAsync();
        try
        {
            if (_process is not { } p) return;
            try
            {
                if (!p.HasExited)
                {
                    try { await p.StandardInput.WriteLineAsync("STOP"); await p.StandardInput.FlushAsync();
                        await p.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5)); }
                    catch { if (!p.HasExited) { p.Kill(true); await p.WaitForExitAsync(); } }
                }
            }
            finally { p.Dispose(); _process=null; }
        }
        finally { _commands.Release(); }
    }
}
