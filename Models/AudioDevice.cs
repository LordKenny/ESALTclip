namespace ClipForge.Models;

public enum AudioDeviceKind
{
    Microphone,
    Speaker
}

public sealed class AudioDevice
{
    public string Id { get; init; } = string.Empty;

    public string Name { get; init; } = string.Empty;

    public AudioDeviceKind Kind { get; init; }

    public bool IsDefault { get; init; }

    public override string ToString()
    {
        return IsDefault ? $"{Name} (par défaut)" : Name;
    }
}