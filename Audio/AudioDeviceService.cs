using ClipForge.Models;
using NAudio.CoreAudioApi;

namespace ClipForge.Audio;

public sealed class AudioDeviceService
{
    public IReadOnlyList<AudioDevice> GetMicrophones()
    {
        return GetDevices(
            DataFlow.Capture,
            AudioDeviceKind.Microphone);
    }

    public IReadOnlyList<AudioDevice> GetSpeakers()
    {
        return GetDevices(
            DataFlow.Render,
            AudioDeviceKind.Speaker);
    }

    public (IReadOnlyList<AudioDevice> Microphones,
            IReadOnlyList<AudioDevice> Speakers) GetAllDevices()
    {
        return (GetMicrophones(), GetSpeakers());
    }

    private static IReadOnlyList<AudioDevice> GetDevices(
        DataFlow flow,
        AudioDeviceKind kind)
    {
        using var enumerator = new MMDeviceEnumerator();

        string? defaultDeviceId = null;

        try
        {
            using var defaultDevice =
                enumerator.GetDefaultAudioEndpoint(
                    flow, Role.Multimedia);

            defaultDeviceId = defaultDevice.ID;
        }
        catch
        {
            // Aucun périphérique par défaut.
        }

        var endpoints = enumerator.EnumerateAudioEndPoints(
            flow,
            DeviceState.Active);

        var devices = new List<AudioDevice>();

        foreach (var endpoint in endpoints)
        {
            try
            {
                devices.Add(new AudioDevice
                {
                    Id = endpoint.ID,
                    Name = endpoint.FriendlyName,
                    Kind = kind,
                    IsDefault = endpoint.ID == defaultDeviceId
                });
            }
            finally
            {
                endpoint.Dispose();
            }
        }

        return devices;
    }
}