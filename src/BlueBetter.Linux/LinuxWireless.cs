using BlueBetter.Core;
using Tmds.DBus.Protocol;

namespace BlueBetter.Linux;

public sealed class LinuxWireless(Bluez bluez, LinuxAudio audio, Action<Exception?, string> reportProblem) : IWirelessSystem
{
    private const string AddressPrefix = "dev_";

    public async Task<IReadOnlyList<WirelessDevice>> ReadDevicesAsync(CancellationToken ct) =>
    [
        .. (await bluez.ReadDevicesAsync(ct))
            .Where(d => d.IsPaired)
            .Select(d => new WirelessDevice(d.Path, d.Alias, d.Kind, d.IsConnected, CanToggle: true, d.Battery))
            .OrderByDescending(d => d.IsConnected)
            .ThenBy(d => d.Name, StringComparer.CurrentCulture),
    ];

    public async Task RequestConnectionAsync(WirelessDevice device, bool isConnected, CancellationToken ct)
    {
        try
        {
            await bluez.CallAsync(device.Id, Bluez.DeviceInterface, isConnected ? "Connect" : "Disconnect", ct);
        }
        catch (DBusErrorReplyException exception)
        {
            // Not fatal: BlueZ also answers with an error while the device is already on its way. The state decides.
            reportProblem(exception, "BlueZ answered a connection request with an error.");
        }
    }

    /// <summary>
    /// BlueZ ends the device's path with its address (dev_AA_BB_...), and both audio servers put that
    /// same address, with underscores, in the names of its outputs and microphones.
    /// </summary>
    public IReadOnlyList<AudioDevice> FindAudio(WirelessDevice device, IReadOnlyList<AudioDevice> audio)
    {
        var name = device.Id[(device.Id.LastIndexOf('/') + 1)..];
        if (!name.StartsWith(AddressPrefix, StringComparison.Ordinal) || name.Length == AddressPrefix.Length)
        {
            return [];
        }

        var key = name[AddressPrefix.Length..];
        return [.. audio.Where(a => a.Id.Contains(key, StringComparison.OrdinalIgnoreCase))];
    }

    public async Task<bool> IsSettledAsync(WirelessDevice device, bool isConnected, CancellationToken ct)
    {
        var current = (await bluez.ReadDevicesAsync(ct)).FirstOrDefault(d => d.Path == device.Id);
        if (current?.IsConnected != isConnected)
        {
            return false;
        }

        // The link comes up before the audio; it is only really connected once it can play sound.
        return !isConnected || !current.IsAudio || audio.HasOutputOf(current.Address);
    }
}
