namespace BlueBetter.Core;

public enum AudioFlow
{
    Output,
    Input,
}

/// <summary>General includes multimedia: Windows changes both together.</summary>
public enum AudioUsage
{
    General,
    Communications,
}

public enum DeviceKind
{
    Headphones,
    Speaker,
    Mouse,
    Keyboard,
    Gamepad,
    Phone,
    Other,
}

public sealed record AudioDevice(string Id, string Name, AudioFlow Flow, IReadOnlyList<AudioUsage> DefaultFor);

/// <param name="CanToggle">The computer can connect and disconnect it; some devices only connect on their own.</param>
/// <param name="LastConnected">Null when the system does not report it.</param>
public sealed record WirelessDevice(
    string Id,
    string Name,
    DeviceKind Kind,
    bool IsConnected,
    bool CanToggle,
    int? BatteryPercent,
    DateTimeOffset? LastConnected = null);

/// <summary>The operating system's audio. One implementation per platform.</summary>
public interface IAudioSystem
{
    event EventHandler? Changed;

    /// <summary>Uses that have a default of their own on this platform.</summary>
    IReadOnlyList<AudioUsage> Usages { get; }

    /// <returns>Active devices only.</returns>
    IReadOnlyList<AudioDevice> ReadDevices();

    void RequestDefault(AudioDevice device, AudioUsage usage);
}

/// <summary>The operating system's wireless devices. One implementation per platform.</summary>
public interface IWirelessSystem
{
    Task<IReadOnlyList<WirelessDevice>> ReadDevicesAsync(CancellationToken ct);

    Task RequestConnectionAsync(WirelessDevice device, bool isConnected, CancellationToken ct);

    /// <summary>The device really is in the requested state, including ready to play sound if it is an audio device.</summary>
    Task<bool> IsSettledAsync(WirelessDevice device, bool isConnected, CancellationToken ct);

    /// <summary>The device's own endpoints among the ones given; none for a device without audio.</summary>
    IReadOnlyList<AudioDevice> FindAudio(WirelessDevice device, IReadOnlyList<AudioDevice> audio);
}
