using Spike.Cli.Bluetooth;
using Windows.Devices.Enumeration;

namespace Spike.Cli.Battery;

/// <summary>Bateria que o driver Bluetooth grava nos nós PnP (ex.: fones, pelo perfil Hands-Free).</summary>
internal sealed class PnpBatteryProvider(BatterySettings settings) : IBatteryProvider
{
    private const string ContainerIdProperty = "System.Devices.ContainerId";

    public async Task<IReadOnlyList<BatteryReading>> ReadAsync(IReadOnlyList<PairedDevice> devices, CancellationToken ct)
    {
        var nodes = await DeviceInformation
            .FindAllAsync(string.Empty, [ContainerIdProperty, .. settings.PnpProperties], DeviceInformationKind.Device)
            .AsTask(ct);

        var percentByContainer = new Dictionary<Guid, int>();
        foreach (var node in nodes)
        {
            if (!node.Properties.TryGetValue(ContainerIdProperty, out var container) || container is not Guid containerId)
            {
                continue;
            }

            foreach (var key in settings.PnpProperties)
            {
                if (node.Properties.TryGetValue(key, out var value) && value is byte percent && percent <= 100)
                {
                    percentByContainer.TryAdd(containerId, percent);
                }
            }
        }

        var readings = new List<BatteryReading>();
        foreach (var device in devices)
        {
            if (device.ContainerId is { } id && percentByContainer.TryGetValue(id, out var percent))
            {
                readings.Add(new BatteryReading(device, percent, "Windows"));
            }
        }

        return readings;
    }
}
