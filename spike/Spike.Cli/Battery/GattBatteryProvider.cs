using Spike.Cli.Bluetooth;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.GenericAttributeProfile;
using Windows.Storage.Streams;

namespace Spike.Cli.Battery;

/// <summary>Serviço de bateria padrão do Bluetooth LE.</summary>
internal sealed class GattBatteryProvider : IBatteryProvider
{
    public async Task<IReadOnlyList<BatteryReading>> ReadAsync(IReadOnlyList<PairedDevice> devices, CancellationToken ct)
    {
        var readings = new List<BatteryReading>();
        foreach (var device in devices.Where(d => d.Transport == BluetoothTransport.LowEnergy))
        {
            if (await ReadPercentAsync(device, ct) is { } percent)
            {
                readings.Add(new BatteryReading(device, percent, "GATT"));
            }
        }

        return readings;
    }

    private static async Task<int?> ReadPercentAsync(PairedDevice paired, CancellationToken ct)
    {
        // Leitura sem cache tentaria acordar um dispositivo desconectado.
        var mode = paired.IsConnected ? BluetoothCacheMode.Uncached : BluetoothCacheMode.Cached;

        using var device = await BluetoothLEDevice.FromIdAsync(paired.Id).AsTask(ct);
        if (device is null)
        {
            return null;
        }

        var services = await device.GetGattServicesForUuidAsync(GattServiceUuids.Battery, mode).AsTask(ct);
        if (services.Status != GattCommunicationStatus.Success)
        {
            Console.Error.WriteLine($"aviso: GATT de '{paired.Name}' respondeu {services.Status}");
            return null;
        }

        try
        {
            foreach (var service in services.Services)
            {
                var found = await service.GetCharacteristicsForUuidAsync(GattCharacteristicUuids.BatteryLevel, mode).AsTask(ct);
                if (found.Status != GattCommunicationStatus.Success)
                {
                    Console.Error.WriteLine($"aviso: bateria GATT de '{paired.Name}' respondeu {found.Status}");
                    continue;
                }

                foreach (var characteristic in found.Characteristics)
                {
                    var read = await characteristic.ReadValueAsync(mode).AsTask(ct);
                    if (read.Status != GattCommunicationStatus.Success)
                    {
                        Console.Error.WriteLine($"aviso: leitura GATT de '{paired.Name}' respondeu {read.Status}");
                        continue;
                    }

                    if (read.Value.Length == 0)
                    {
                        continue;
                    }

                    var value = DataReader.FromBuffer(read.Value).ReadByte();
                    if (value <= 100)
                    {
                        return value;
                    }
                }
            }

            return null;
        }
        finally
        {
            foreach (var service in services.Services)
            {
                service.Dispose();
            }
        }
    }
}
