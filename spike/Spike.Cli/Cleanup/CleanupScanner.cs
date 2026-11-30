using Spike.Cli.Audio;
using Spike.Cli.Bluetooth;
using Windows.Devices.Enumeration;

namespace Spike.Cli.Cleanup;

/// <param name="LastSeen">Null when Windows does not report it; in that case it never becomes a candidate.</param>
/// <param name="KeepReason">Reason not to suggest removal, or null if it is a candidate.</param>
internal sealed record CleanupItem(string Name, string Id, DateTime? LastSeen, string? KeepReason);

internal sealed record CleanupReport(
    IReadOnlyList<CleanupItem> AbsentAudio,
    IReadOnlyList<CleanupItem> PairedBluetooth,
    IReadOnlyList<string> OrphanAudioIds);

/// <summary>Finds what could be cleaned up. Read-only; removes nothing.</summary>
internal static class CleanupScanner
{
    private const string ContainerIdProperty = "System.Devices.ContainerId";

    public static async Task<CleanupReport> ScanAsync(CleanupSettings settings, int staleAfterDays, CancellationToken ct)
    {
        var limit = DateTime.Now.AddDays(-staleAfterDays);
        var paired = await PairedDeviceScanner.ScanAsync(ct);
        var pairedByContainer = paired
            .Where(d => d.ContainerId is not null)
            .GroupBy(d => d.ContainerId!.Value)
            .ToDictionary(g => g.Key, g => g.First().Name);

        var absent = new List<CleanupItem>();
        var orphans = new List<string>();
        foreach (var endpoint in AudioDevices.List().Where(d => d.IsAbsent))
        {
            if (AudioDeviceNode.Find(endpoint.Id) is not { } node)
            {
                orphans.Add(endpoint.Id);
                continue;
            }

            var keep = node.ContainerId is { } id && pairedByContainer.TryGetValue(id, out var owner)
                ? $"belongs to '{owner}', which is paired"
                : KeepByDate(node.LastArrival, limit);
            absent.Add(new CleanupItem(node.Name ?? endpoint.Name, endpoint.Id, node.LastArrival, keep));
        }

        var lastConnected = await ReadLastConnectedAsync(settings, ct);

        // Classic and BLE sides of one device count together: a recent one protects the other.
        var bluetooth = paired
            .GroupBy(d => d.ContainerId?.ToString() ?? d.Id)
            .Select(group =>
            {
                var device = group.First();
                DateTime? seen = device.ContainerId is { } id && lastConnected.TryGetValue(id, out var date) ? date : null;
                var keep = group.Any(d => d.IsConnected) ? "connected now" : KeepByDate(seen, limit);
                return new CleanupItem(device.Name, device.Address, seen, keep);
            });

        return new CleanupReport(
            [.. absent.OrderBy(i => i.LastSeen)],
            [.. bluetooth.OrderBy(i => i.LastSeen)],
            orphans);
    }

    private static string? KeepByDate(DateTime? seen, DateTime limit) => seen switch
    {
        null => "no usage date",
        { } date when date > limit => "used recently",
        _ => null,
    };

    private static async Task<Dictionary<Guid, DateTime>> ReadLastConnectedAsync(CleanupSettings settings, CancellationToken ct)
    {
        var nodes = await DeviceInformation
            .FindAllAsync(string.Empty, [ContainerIdProperty, settings.LastConnectedProperty], DeviceInformationKind.Device)
            .AsTask(ct);

        var latest = new Dictionary<Guid, DateTime>();
        foreach (var node in nodes)
        {
            if (!node.Properties.TryGetValue(ContainerIdProperty, out var container) || container is not Guid id
                || !node.Properties.TryGetValue(settings.LastConnectedProperty, out var value) || value is not DateTimeOffset raw)
            {
                continue;
            }

            // The driver writes local time as if it were UTC; converting again would shift it.
            var local = DateTime.SpecifyKind(raw.UtcDateTime, DateTimeKind.Local);
            if (!latest.TryGetValue(id, out var current) || local > current)
            {
                latest[id] = local;
            }
        }

        return latest;
    }
}
