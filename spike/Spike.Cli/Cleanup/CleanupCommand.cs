using System.Globalization;

namespace Spike.Cli.Cleanup;

internal static class CleanupCommand
{
    public static async Task<int> ListAsync(CleanupSettings settings, int? days, CancellationToken ct)
    {
        var staleAfterDays = days ?? settings.StaleAfterDays;
        var report = await CleanupScanner.ScanAsync(settings, staleAfterDays, ct);

        Console.WriteLine($"candidates: unused for more than {staleAfterDays} days. nothing will be removed.\n");
        Print("PAIRED BLUETOOTH (last connected)", report.PairedBluetooth);
        Print("ABSENT AUDIO (last present)", report.AbsentAudio);
        Console.WriteLine($"ORPHAN AUDIO: {report.OrphanAudioIds.Count} records with no device behind them");
        return 0;
    }

    private static void Print(string title, IReadOnlyList<CleanupItem> items)
    {
        Console.WriteLine($"{title}: {items.Count(i => i.KeepReason is null)} of {items.Count} are candidates");
        foreach (var item in items)
        {
            var date = item.LastSeen?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "no date";
            Console.WriteLine($"  {(item.KeepReason is null ? "[x]" : "[ ]")} {date,-10}  {item.Name}{(item.KeepReason is null ? "" : $"  ({item.KeepReason})")}");
            Console.WriteLine($"                  {item.Id}");
        }

        Console.WriteLine();
    }
}
