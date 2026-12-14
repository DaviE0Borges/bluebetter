using System.Globalization;
using BlueBetter.Core;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Storage.Streams;

namespace BlueBetter.Windows;

/// <param name="reportProblem">A device could not be fully read: it stays on the list, just without that detail.</param>
public sealed class WindowsWireless(WindowsSettings settings, Action<Exception?, string> reportProblem) : IWirelessSystem
{
    private const string AepContainerId = "System.Devices.Aep.ContainerId";
    private const string AepIsConnected = "System.Devices.Aep.IsConnected";
    private const string AepAddress = "System.Devices.Aep.DeviceAddress";
    private const string NodeContainerId = "System.Devices.ContainerId";

    private static readonly TimeSpan DeviceTimeout = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan BatteryTimeout = TimeSpan.FromSeconds(5);

    private sealed record Pairing(
        string Key, Guid? ContainerId, string Name, DeviceKind Kind, bool IsConnected, ulong? ClassicAddress, int? Battery);

    public async Task<IReadOnlyList<WirelessDevice>> ReadDevicesAsync(CancellationToken ct)
    {
        var pairings = await ReadPairingsAsync(ct);
        var facts = await ReadNodeFactsAsync(ct);
        var audioContainers = ReadAudioContainers();

        return
        [
            .. pairings
                .GroupBy(p => p.Key)
                .Select(group =>
                {
                    var hasAudio = group.First().ContainerId is { } id && audioContainers.Contains(id);
                    var kind = group.Select(p => p.Kind).FirstOrDefault(k => k != DeviceKind.Other, DeviceKind.Other);
                    var known = group.First().ContainerId is { } key ? facts.GetValueOrDefault(key) : null;
                    return new WirelessDevice(
                        group.Key,
                        group.First().Name,
                        kind == DeviceKind.Other && hasAudio ? DeviceKind.Speaker : kind,
                        group.Any(p => p.IsConnected),
                        hasAudio && group.Any(p => p.ClassicAddress is not null),
                        group.Select(p => p.Battery).FirstOrDefault(b => b is not null) ?? known?.Battery,
                        known?.LastConnected);
                })
                .OrderByDescending(d => d.IsConnected)
                .ThenBy(d => d.Name, StringComparer.CurrentCulture),
        ];
    }

    public async Task RequestConnectionAsync(WirelessDevice device, bool isConnected, CancellationToken ct)
    {
        var pairing = await FindClassicAsync(device.Id, ct)
            ?? throw new InvalidOperationException("The device is no longer paired.");

        if (!isConnected)
        {
            var address = pairing.ClassicAddress
                ?? throw new InvalidOperationException("Windows did not report the device's address.");
            BluetoothRadio.Disconnect(address, settings.BluetoothDisconnectIoctl);
            return;
        }

        BluetoothAudio.RequestConnect(pairing.ContainerId
            ?? throw new InvalidOperationException("Windows did not report the device's ContainerId."), reportProblem);
    }

    public async Task<bool> IsSettledAsync(WirelessDevice device, bool isConnected, CancellationToken ct)
    {
        var pairing = await FindClassicAsync(device.Id, ct);
        if (pairing?.IsConnected != isConnected)
        {
            return false;
        }

        // The link comes up before the audio; it is only really connected once it can play sound.
        return !isConnected || (pairing.ContainerId is { } id && BluetoothAudio.HasActiveOutput(id, reportProblem));
    }

    /// <summary>The audio endpoints share the device's ContainerId, which is also its id here.</summary>
    public IReadOnlyList<AudioDevice> FindAudio(WirelessDevice device, IReadOnlyList<AudioDevice> audio)
    {
        if (!Guid.TryParse(device.Id, out var containerId))
        {
            return [];
        }

        var ids = BluetoothAudio.ReadActiveEndpointIds(containerId, reportProblem);
        return [.. audio.Where(a => ids.Contains(a.Id))];
    }

    private async Task<Pairing?> FindClassicAsync(string key, CancellationToken ct) =>
        (await ReadClassicAsync(ct)).FirstOrDefault(p => p.Key == key);

    private async Task<List<Pairing>> ReadPairingsAsync(CancellationToken ct) =>
        [.. await ReadClassicAsync(ct), .. await ReadLowEnergyAsync(ct)];

    private async Task<List<Pairing>> ReadClassicAsync(CancellationToken ct)
    {
        var pairings = new List<Pairing>();
        foreach (var info in await FindPairedAsync(BluetoothDevice.GetDeviceSelectorFromPairingState(true), ct))
        {
            pairings.Add(await ReadOrDescribeAsync(
                info, () => ReadClassicAsync(info, ct), ReadAddress(info), "Failed to read a paired Bluetooth device.", ct));
        }

        return pairings;
    }

    private static async Task<Pairing> ReadClassicAsync(DeviceInformation info, CancellationToken ct)
    {
        using var device = await BluetoothDevice.FromIdAsync(info.Id).AsTask(ct)
            ?? throw new InvalidOperationException("Windows could not open the device.");
        return new Pairing(
            ReadKey(info), ReadContainer(info), device.Name, ToKind(device.ClassOfDevice),
            device.ConnectionStatus == BluetoothConnectionStatus.Connected, device.BluetoothAddress, null);
    }

    private async Task<List<Pairing>> ReadLowEnergyAsync(CancellationToken ct)
    {
        var pairings = new List<Pairing>();
        foreach (var info in await FindPairedAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true), ct))
        {
            pairings.Add(await ReadOrDescribeAsync(
                info, () => ReadLowEnergyAsync(info, ct), null, "Failed to read a paired Bluetooth LE device.", ct));
        }

        return pairings;
    }

    private async Task<Pairing> ReadLowEnergyAsync(DeviceInformation info, CancellationToken ct)
    {
        using var device = await BluetoothLEDevice.FromIdAsync(info.Id).AsTask(ct)
            ?? throw new InvalidOperationException("Windows could not open the device.");
        return new Pairing(
            ReadKey(info), ReadContainer(info), device.Name, ToKind(device.Appearance),
            device.ConnectionStatus == BluetoothConnectionStatus.Connected, null, await ReadGattBatteryAsync(device, ct));
    }

    /// <summary>A device that cannot be read is still listed: leaving it out would look like it was removed.</summary>
    private Task<Pairing> ReadOrDescribeAsync(
        DeviceInformation info, Func<Task<Pairing>> read, ulong? address, string problem, CancellationToken ct) =>
        Tolerant.ReadAsync(
            read,
            () => new Pairing(
                ReadKey(info), ReadContainer(info), info.Name, DeviceKind.Other,
                info.Properties.TryGetValue(AepIsConnected, out var value) && value is true, address, null),
            DeviceTimeout, TimeProvider.System, exception => reportProblem(exception, problem), ct);

    private static ulong? ReadAddress(DeviceInformation info) =>
        info.Properties.TryGetValue(AepAddress, out var value) && value is string text
        && ulong.TryParse(text.Replace(":", string.Empty), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var address)
            ? address
            : null;

    private HashSet<Guid> ReadAudioContainers()
    {
        try
        {
            return BluetoothAudio.ReadContainers(reportProblem);
        }
        catch (Exception exception)
        {
            reportProblem(exception, "Failed to read which devices have audio.");
            return [];
        }
    }

    internal static async Task<DeviceInformationCollection> FindPairedAsync(string selector, CancellationToken ct) =>
        await DeviceInformation.FindAllAsync(selector, [AepContainerId, AepIsConnected, AepAddress], DeviceInformationKind.AssociationEndpoint).AsTask(ct);

    /// <summary>Classic and BLE sides of the same device share a key.</summary>
    internal static string ReadKey(DeviceInformation info) => ReadContainer(info)?.ToString() ?? info.Id;

    private static Guid? ReadContainer(DeviceInformation info) =>
        info.Properties.TryGetValue(AepContainerId, out var value) && value is Guid id ? id : null;

    /// <summary>What Windows stores on each part of a device, gathered per device.</summary>
    private sealed record NodeFacts(int? Battery, DateTimeOffset? LastConnected);

    private async Task<Dictionary<Guid, NodeFacts>> ReadNodeFactsAsync(CancellationToken ct)
    {
        var facts = new Dictionary<Guid, NodeFacts>();
        try
        {
            var nodes = await DeviceInformation
                .FindAllAsync(
                    string.Empty,
                    [NodeContainerId, settings.LastConnectedProperty, .. settings.BatteryProperties],
                    DeviceInformationKind.Device)
                .AsTask(ct);
            foreach (var node in nodes)
            {
                if (!node.Properties.TryGetValue(NodeContainerId, out var container) || container is not Guid id)
                {
                    continue;
                }

                var known = facts.GetValueOrDefault(id) ?? new NodeFacts(null, null);
                facts[id] = new NodeFacts(
                    known.Battery ?? ReadBattery(node), Latest(known.LastConnected, ReadLastConnected(node)));
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            reportProblem(exception, "Failed to read what Windows stores about the devices.");
        }

        return facts;
    }

    private int? ReadBattery(DeviceInformation node)
    {
        foreach (var property in settings.BatteryProperties)
        {
            if (node.Properties.TryGetValue(property, out var value) && value is byte percent && percent <= 100)
            {
                return percent;
            }
        }

        return null;
    }

    private DateTimeOffset? ReadLastConnected(DeviceInformation node)
    {
        if (!node.Properties.TryGetValue(settings.LastConnectedProperty, out var value) || value is not DateTimeOffset raw)
        {
            return null;
        }

        // The driver writes local time as if it were UTC; converting again would shift it.
        return new DateTimeOffset(DateTime.SpecifyKind(raw.UtcDateTime, DateTimeKind.Local));
    }

    // Classic and BLE sides have separate dates; the latest one wins.
    private static DateTimeOffset? Latest(DateTimeOffset? first, DateTimeOffset? second) =>
        first is null || second > first ? second ?? first : first;

    private Task<int?> ReadGattBatteryAsync(BluetoothLEDevice device, CancellationToken ct) =>
        Tolerant.ReadAsync(
            () => RequestGattBatteryAsync(device, ct),
            () => null,
            BatteryTimeout, TimeProvider.System,
            exception => reportProblem(exception, "Failed to read the battery over GATT."), ct);

    private static async Task<int?> RequestGattBatteryAsync(BluetoothLEDevice device, CancellationToken ct)
    {
        // Uncached, the read would try to wake a disconnected device.
        var mode = device.ConnectionStatus == BluetoothConnectionStatus.Connected
            ? BluetoothCacheMode.Uncached
            : BluetoothCacheMode.Cached;
        var services = await device.GetGattServicesForUuidAsync(GattServiceUuids.Battery, mode).AsTask(ct);
        try
        {
            foreach (var service in services.Services)
            {
                var found = await service.GetCharacteristicsForUuidAsync(GattCharacteristicUuids.BatteryLevel, mode).AsTask(ct);
                foreach (var characteristic in found.Characteristics)
                {
                    var read = await characteristic.ReadValueAsync(mode).AsTask(ct);
                    if (read.Status == GattCommunicationStatus.Success && read.Value.Length > 0
                        && DataReader.FromBuffer(read.Value).ReadByte() is <= 100 and var percent)
                    {
                        return percent;
                    }
                }
            }
        }
        finally
        {
            foreach (var service in services.Services)
            {
                service.Dispose();
            }
        }

        return null;
    }

    private static DeviceKind ToKind(BluetoothClassOfDevice type) => (type.MajorClass, type.MinorClass) switch
    {
        (BluetoothMajorClass.Phone, _) => DeviceKind.Phone,
        (BluetoothMajorClass.AudioVideo, BluetoothMinorClass.AudioVideoLoudspeaker) => DeviceKind.Speaker,
        (BluetoothMajorClass.AudioVideo, _) => DeviceKind.Headphones,
        (BluetoothMajorClass.Peripheral, BluetoothMinorClass.PeripheralGamepad) => DeviceKind.Gamepad,
        (BluetoothMajorClass.Peripheral, BluetoothMinorClass.PeripheralJoystick) => DeviceKind.Gamepad,
        _ => DeviceKind.Other,
    };

    private static DeviceKind ToKind(BluetoothLEAppearance appearance)
    {
        if (appearance.Category == BluetoothLEAppearanceCategories.Phone)
        {
            return DeviceKind.Phone;
        }

        if (appearance.Category != BluetoothLEAppearanceCategories.HumanInterfaceDevice)
        {
            return DeviceKind.Other;
        }

        return appearance.SubCategory switch
        {
            var s when s == BluetoothLEAppearanceSubcategories.Mouse => DeviceKind.Mouse,
            var s when s == BluetoothLEAppearanceSubcategories.Keyboard => DeviceKind.Keyboard,
            var s when s == BluetoothLEAppearanceSubcategories.Gamepad => DeviceKind.Gamepad,
            _ => DeviceKind.Other,
        };
    }
}
