using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace Spike.Cli.Bluetooth;

/// <summary>
/// Lista os dispositivos pareados, clássicos e BLE.
/// Um dispositivo "dual mode" pode aparecer duas vezes, uma por transporte; isso é esperado.
/// </summary>
public static class PairedDeviceScanner
{
    private const string ContainerIdProperty = "System.Devices.Aep.ContainerId";
    private static readonly string[] RequestedProperties = [ContainerIdProperty];

    public static async Task<IReadOnlyList<PairedDevice>> ScanAsync(CancellationToken ct)
    {
        var classic = await ScanClassicAsync(ct);
        var lowEnergy = await ScanLowEnergyAsync(ct);

        return [.. classic.Concat(lowEnergy).OrderByDescending(d => d.IsConnected).ThenBy(d => d.Name)];
    }

    private static async Task<List<PairedDevice>> ScanClassicAsync(CancellationToken ct)
    {
        var selector = BluetoothDevice.GetDeviceSelectorFromPairingState(true);
        var infos = await DeviceInformation
            .FindAllAsync(selector, RequestedProperties, DeviceInformationKind.AssociationEndpoint)
            .AsTask(ct);

        var devices = new List<PairedDevice>(infos.Count);
        foreach (var info in infos)
        {
            using var device = await BluetoothDevice.FromIdAsync(info.Id).AsTask(ct);
            if (device is null)
            {
                // O Windows lista o pareamento, mas não consegue abrir o dispositivo (driver ausente, por ex.).
                Console.Error.WriteLine($"aviso: não foi possível abrir '{info.Name}' ({info.Id})");
                continue;
            }

            devices.Add(new PairedDevice(
                Id: device.DeviceId,
                Name: device.Name,
                Address: FormatAddress(device.BluetoothAddress),
                Transport: BluetoothTransport.Classic,
                Category: DescribeClassOfDevice(device.ClassOfDevice),
                IsConnected: device.ConnectionStatus == BluetoothConnectionStatus.Connected,
                ContainerId: ReadContainerId(info)));
        }

        return devices;
    }

    private static async Task<List<PairedDevice>> ScanLowEnergyAsync(CancellationToken ct)
    {
        var selector = BluetoothLEDevice.GetDeviceSelectorFromPairingState(true);
        var infos = await DeviceInformation
            .FindAllAsync(selector, RequestedProperties, DeviceInformationKind.AssociationEndpoint)
            .AsTask(ct);

        var devices = new List<PairedDevice>(infos.Count);
        foreach (var info in infos)
        {
            using var device = await BluetoothLEDevice.FromIdAsync(info.Id).AsTask(ct);
            if (device is null)
            {
                Console.Error.WriteLine($"aviso: não foi possível abrir '{info.Name}' ({info.Id})");
                continue;
            }

            devices.Add(new PairedDevice(
                Id: device.DeviceId,
                Name: device.Name,
                Address: FormatAddress(device.BluetoothAddress),
                Transport: BluetoothTransport.LowEnergy,
                Category: DescribeAppearance(device.Appearance),
                IsConnected: device.ConnectionStatus == BluetoothConnectionStatus.Connected,
                ContainerId: ReadContainerId(info)));
        }

        return devices;
    }

    /// <summary>Estado atual de conexão de um dispositivo clássico, lido de novo do Windows.</summary>
    public static async Task<bool> IsClassicConnectedAsync(string deviceId, CancellationToken ct)
    {
        using var device = await BluetoothDevice.FromIdAsync(deviceId).AsTask(ct);
        return device?.ConnectionStatus == BluetoothConnectionStatus.Connected;
    }

    private static Guid? ReadContainerId(DeviceInformation info) =>
        info.Properties.TryGetValue(ContainerIdProperty, out var value) && value is Guid id ? id : null;

    private static string DescribeClassOfDevice(BluetoothClassOfDevice cod)
    {
        // O nome do MinorClass já carrega o MajorClass como prefixo (ex.: "AudioVideoHeadphones").
        var minor = cod.MinorClass.ToString();
        var major = cod.MajorClass.ToString();
        return minor.StartsWith(major, StringComparison.Ordinal) && minor.Length > major.Length
            ? minor[major.Length..]
            : major;
    }

    private static string DescribeAppearance(BluetoothLEAppearance appearance)
    {
        // Valores da especificação Bluetooth "Assigned Numbers" (categoria 0x0F = HID).
        if (appearance.Category != BluetoothLEAppearanceCategories.HumanInterfaceDevice)
        {
            return $"appearance 0x{appearance.RawValue:X4}";
        }

        return appearance.SubCategory switch
        {
            var s when s == BluetoothLEAppearanceSubcategories.Keyboard => "Keyboard",
            var s when s == BluetoothLEAppearanceSubcategories.Mouse => "Mouse",
            var s when s == BluetoothLEAppearanceSubcategories.Gamepad => "Gamepad",
            var s when s == BluetoothLEAppearanceSubcategories.Joystick => "Joystick",
            _ => "HID",
        };
    }

    private static string FormatAddress(ulong address) =>
        string.Join(':', Enumerable.Range(0, 6).Select(i => ((address >> (8 * (5 - i))) & 0xFF).ToString("X2", System.Globalization.CultureInfo.InvariantCulture)));
}
