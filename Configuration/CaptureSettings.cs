using System.IO;
using System.Text.Json;

namespace ClipForge.Configuration;

public sealed class CaptureSettings
{
    public bool AutoCheckUpdates { get; set; } = true;
    public bool MenuAnimationsEnabled { get; set; } = true;
    public bool StartupAnimationEnabled { get; set; } = true;
    public bool ChristmasSnowEnabled { get; set; }
    public string CaptureSourceKey { get; set; } = "gpu";
    public bool VoiceEnabled { get; set; } = false;
    public string VoicePhrase { get; set; } = "Esalt clip that";
    public string VoiceRecognizerId { get; set; } = "";
    public string Encoder { get; set; } = "auto";
    public string Resolution { get; set; } = "native";
    public int FPS { get; set; } = 60;
    public int Quality { get; set; } = 23;
    public int AudioBitrate { get; set; } = 320;
    public int ReplaySeconds { get; set; } = 60;
    public bool AutoStartReplay { get; set; } = true;
    public bool ExperimentalNativeReplay { get; set; }
    public string NativeBufferMode { get; set; } = "auto";
    public int NativeBufferLimitMiB { get; set; } = 512;
    public string Hotkey { get; set; } = "F8";

    public bool OverlayEnabled { get; set; } = true;
    public string OverlayCorner { get; set; } = "top-right";
    public int OverlaySeconds { get; set; } = 3;
    public bool OverlayAnimations { get; set; } = true;

    public bool NotificationEnabled { get; set; } = true;
    public string NotificationSoundPath { get; set; } = "";
    public double NotificationVolume { get; set; } = 50;

    public bool MicrophoneEnabled { get; set; } = true;
    public bool GameAudioEnabled { get; set; } = true;

    public bool SeparateApplicationAudio { get; set; } = false;
    public bool AutoDetectGame { get; set; } = true;
    public bool DiscordPresenceEnabled { get; set; } = false;
    public bool Cs2MatchPresenceEnabled { get; set; }
    public string Cs2GsiToken { get; set; } = "";
    public int GameDetectionSettingsVersion { get; set; }

    public List<string> TrackedApplications { get; set; } =
        new List<string>
        {
            "Discord",
            "Spotify"
        };

    public double MicrophoneVolume { get; set; } = 100;
    public double GameAudioVolume { get; set; } = 100;

    public string? MicrophoneId { get; set; }
    public string? SpeakerId { get; set; }
}

public static class SettingsService
{
    private static readonly string DirectoryPath =
        Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData),
            "ClipForge");

    private static readonly string FilePath =
        Path.Combine(DirectoryPath, "settings.json");

    public static CaptureSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var settings = JsonSerializer.Deserialize<CaptureSettings>(File.ReadAllText(FilePath))
                    ?? new CaptureSettings();
                settings.Encoder = ClipForge.Capture.VideoEncoder.Normalize(settings.Encoder);
                settings.TrackedApplications ??= [];
                // Only migrate the original stock three-app profile. Other
                // custom selections are preserved, in manual mode if necessary.
                if (settings.GameDetectionSettingsVersion == 0)
                {
                    if (settings.TrackedApplications.Count == 3 &&
                        settings.TrackedApplications.SequenceEqual(new[]{"cs2","Discord","Spotify"},StringComparer.OrdinalIgnoreCase))
                        settings.TrackedApplications.RemoveAt(0);
                    else if (settings.TrackedApplications.Count > 2)
                        settings.AutoDetectGame = false;
                    settings.GameDetectionSettingsVersion = 1;
                }
                settings.CaptureSourceKey = string.IsNullOrWhiteSpace(settings.CaptureSourceKey) ? "gpu" : settings.CaptureSourceKey;
                settings.VoicePhrase = string.IsNullOrWhiteSpace(settings.VoicePhrase) ? "Esalt clip that" : settings.VoicePhrase;
                settings.VoiceRecognizerId ??= "";
                settings.Hotkey = string.IsNullOrWhiteSpace(settings.Hotkey) ? "F8" : settings.Hotkey;
                settings.NotificationSoundPath ??= "";
                settings.OverlaySeconds = Math.Clamp(settings.OverlaySeconds, 1, 8);
                if (settings.OverlayCorner is not ("top-left" or "top-right" or "bottom-left" or "bottom-right"))
                    settings.OverlayCorner = "top-right";
                settings.ReplaySeconds = Math.Clamp(settings.ReplaySeconds, 5, 600);
                if(settings.NativeBufferMode is not ("auto" or "economy" or "custom"))settings.NativeBufferMode="auto";
                settings.NativeBufferLimitMiB=Math.Clamp(settings.NativeBufferLimitMiB,128,2048);
                settings.Quality = Math.Clamp(settings.Quality, 15, 35);
                if (settings.Resolution is not ("native" or "720" or "1080" or "1440"))
                    settings.Resolution = "native";
                return settings;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            // Preserve a malformed settings file before the defaults are saved.
            try
            {
                if (File.Exists(FilePath))
                    File.Copy(FilePath, FilePath + ".invalid-" + DateTime.Now.ToString("yyyyMMdd-HHmmssfff"));
            }
            catch (Exception backupError) { System.Diagnostics.Debug.WriteLine(backupError); }
        }

        return new CaptureSettings();
    }

    public static void Save(CaptureSettings settings)
    {
        Directory.CreateDirectory(DirectoryPath);

        string temporary = FilePath + ".tmp";
        File.WriteAllText(
            temporary,
            JsonSerializer.Serialize(
                settings,
                new JsonSerializerOptions
                {
                    WriteIndented = true
                }));
        File.Move(temporary, FilePath, overwrite: true);
    }
}


