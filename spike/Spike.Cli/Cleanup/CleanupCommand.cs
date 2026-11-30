using System.Globalization;

namespace Spike.Cli.Cleanup;

internal static class CleanupCommand
{
    public static async Task<int> ListAsync(CleanupSettings settings, int? days, CancellationToken ct)
    {
        var staleAfterDays = days ?? settings.StaleAfterDays;
        var report = await CleanupScanner.ScanAsync(settings, staleAfterDays, ct);

        Console.WriteLine($"candidatos: sem uso há mais de {staleAfterDays} dias. nada será removido.\n");
        Print("BLUETOOTH PAREADO (última conexão)", report.PairedBluetooth);
        Print("ÁUDIO AUSENTE (última vez presente)", report.AbsentAudio);
        Console.WriteLine($"ÁUDIO ÓRFÃO: {report.OrphanAudioIds.Count} registros sem aparelho por trás");
        return 0;
    }

    private static void Print(string title, IReadOnlyList<CleanupItem> items)
    {
        Console.WriteLine($"{title}: {items.Count(i => i.KeepReason is null)} de {items.Count} são candidatos");
        foreach (var item in items)
        {
            var date = item.LastSeen?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "sem data";
            Console.WriteLine($"  {(item.KeepReason is null ? "[x]" : "[ ]")} {date,-10}  {item.Name}{(item.KeepReason is null ? "" : $"  ({item.KeepReason})")}");
            Console.WriteLine($"                  {item.Id}");
        }

        Console.WriteLine();
    }
}
