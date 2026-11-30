using Spike.Cli.Audio;
using Spike.Cli.Bluetooth;
using Windows.Devices.Enumeration;

namespace Spike.Cli.Cleanup;

/// <param name="LastSeen">Null quando o Windows não informa; nesse caso nunca vira candidato.</param>
/// <param name="KeepReason">Motivo para não sugerir a remoção, ou null se for candidato.</param>
internal sealed record CleanupItem(string Name, string Id, DateTime? LastSeen, string? KeepReason);

internal sealed record CleanupReport(
    IReadOnlyList<CleanupItem> AbsentAudio,
    IReadOnlyList<CleanupItem> PairedBluetooth,
    IReadOnlyList<string> OrphanAudioIds);

/// <summary>Levanta o que poderia ser limpo. Só lê; não remove nada.</summary>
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
                ? $"pertence a '{owner}', que está pareado"
                : KeepByDate(node.LastArrival, limit);
            absent.Add(new CleanupItem(node.Name ?? endpoint.Name, endpoint.Id, node.LastArrival, keep));
        }

        var lastConnected = await ReadLastConnectedAsync(settings, ct);

        // Clássico e BLE do mesmo aparelho contam juntos: um recente protege o outro.
        var bluetooth = paired
            .GroupBy(d => d.ContainerId?.ToString() ?? d.Id)
            .Select(group =>
            {
                var device = group.First();
                DateTime? seen = device.ContainerId is { } id && lastConnected.TryGetValue(id, out var date) ? date : null;
                var keep = group.Any(d => d.IsConnected) ? "conectado agora" : KeepByDate(seen, limit);
                return new CleanupItem(device.Name, device.Address, seen, keep);
            });

        return new CleanupReport(
            [.. absent.OrderBy(i => i.LastSeen)],
            [.. bluetooth.OrderBy(i => i.LastSeen)],
            orphans);
    }

    private static string? KeepByDate(DateTime? seen, DateTime limit) => seen switch
    {
        null => "sem data de uso",
        { } date when date > limit => "uso recente",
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

            // O driver grava a hora local como se fosse UTC; converter de novo deslocaria o fuso.
            var local = DateTime.SpecifyKind(raw.UtcDateTime, DateTimeKind.Local);
            if (!latest.TryGetValue(id, out var current) || local > current)
            {
                latest[id] = local;
            }
        }

        return latest;
    }
}
