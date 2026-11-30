using AppBandeja.Core;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Devices.Enumeration;
using Windows.Storage.Streams;

namespace AppBandeja.Windows;

/// <param name="reportProblem">Falha ao ler um aparelho: ele continua na lista, só sem aquela informação.</param>
public sealed class WindowsWireless(WindowsSettings settings, Action<Exception?, string> reportProblem) : IWirelessSystem
{
    private const string AepContainerId = "System.Devices.Aep.ContainerId";
    private const string NodeContainerId = "System.Devices.ContainerId";

    private sealed record Pairing(
        string Key, Guid? ContainerId, string Name, DeviceKind Kind, bool IsConnected, ulong? ClassicAddress, int? Battery);

    public async Task<IReadOnlyList<WirelessDevice>> ReadDevicesAsync(CancellationToken ct)
    {
        var pairings = await ReadPairingsAsync(ct);
        var facts = await ReadNodeFactsAsync(ct);
        var audioContainers = BluetoothAudio.ReadContainers();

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
            ?? throw new InvalidOperationException("O aparelho não está mais pareado.");

        if (!isConnected)
        {
            BluetoothRadio.Disconnect(pairing.ClassicAddress!.Value, settings.BluetoothDisconnectIoctl);
            return;
        }

        BluetoothAudio.RequestConnect(pairing.ContainerId
            ?? throw new InvalidOperationException("O Windows não informou o ContainerId do aparelho."));
    }

    public async Task<bool> IsSettledAsync(WirelessDevice device, bool isConnected, CancellationToken ct)
    {
        var pairing = await FindClassicAsync(device.Id, ct);
        if (pairing?.IsConnected != isConnected)
        {
            return false;
        }

        // O link sobe antes do áudio; conectado de verdade é quando já dá para tocar som.
        return !isConnected || (pairing.ContainerId is { } id && BluetoothAudio.HasActiveOutput(id));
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
            using var device = await BluetoothDevice.FromIdAsync(info.Id).AsTask(ct);
            if (device is null)
            {
                reportProblem(null, "O Windows não abriu um aparelho Bluetooth pareado.");
                continue;
            }

            var containerId = ReadContainer(info);
            pairings.Add(new Pairing(
                ReadKey(info), containerId, device.Name, ToKind(device.ClassOfDevice),
                device.ConnectionStatus == BluetoothConnectionStatus.Connected, device.BluetoothAddress, null));
        }

        return pairings;
    }

    private async Task<List<Pairing>> ReadLowEnergyAsync(CancellationToken ct)
    {
        var pairings = new List<Pairing>();
        foreach (var info in await FindPairedAsync(BluetoothLEDevice.GetDeviceSelectorFromPairingState(true), ct))
        {
            using var device = await BluetoothLEDevice.FromIdAsync(info.Id).AsTask(ct);
            if (device is null)
            {
                reportProblem(null, "O Windows não abriu um aparelho Bluetooth LE pareado.");
                continue;
            }

            var containerId = ReadContainer(info);
            pairings.Add(new Pairing(
                ReadKey(info), containerId, device.Name, ToKind(device.Appearance),
                device.ConnectionStatus == BluetoothConnectionStatus.Connected, null, await ReadGattBatteryAsync(device, ct)));
        }

        return pairings;
    }

    internal static async Task<DeviceInformationCollection> FindPairedAsync(string selector, CancellationToken ct) =>
        await DeviceInformation.FindAllAsync(selector, [AepContainerId], DeviceInformationKind.AssociationEndpoint).AsTask(ct);

    /// <summary>Clássico e BLE do mesmo aparelho têm a mesma chave.</summary>
    internal static string ReadKey(DeviceInformation info) => ReadContainer(info)?.ToString() ?? info.Id;

    private static Guid? ReadContainer(DeviceInformation info) =>
        info.Properties.TryGetValue(AepContainerId, out var value) && value is Guid id ? id : null;

    /// <summary>O que o Windows guarda em cada parte do aparelho, reunido por aparelho.</summary>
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
            reportProblem(exception, "Falha ao ler o que o Windows guarda sobre os aparelhos.");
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

        // O driver grava a hora local como se fosse UTC; converter de novo deslocaria o fuso.
        return new DateTimeOffset(DateTime.SpecifyKind(raw.UtcDateTime, DateTimeKind.Local));
    }

    // Clássico e BLE do mesmo aparelho têm datas separadas; vale a mais recente.
    private static DateTimeOffset? Latest(DateTimeOffset? first, DateTimeOffset? second) =>
        first is null || second > first ? second ?? first : first;

    private async Task<int?> ReadGattBatteryAsync(BluetoothLEDevice device, CancellationToken ct)
    {
        // Sem cache, a leitura tentaria acordar um aparelho desconectado.
        var mode = device.ConnectionStatus == BluetoothConnectionStatus.Connected
            ? BluetoothCacheMode.Uncached
            : BluetoothCacheMode.Cached;
        try
        {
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
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            reportProblem(exception, "Falha ao ler a bateria por GATT.");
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
