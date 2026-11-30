using Spike.Cli.Bluetooth;

namespace Spike.Cli.Battery;

internal static class BatteryCommand
{
    public static async Task<int> RunAsync(IReadOnlyList<IBatteryProvider> providers, CancellationToken ct)
    {
        var devices = await PairedDeviceScanner.ScanAsync(ct);
        var readings = new List<BatteryReading>();
        var failed = false;

        foreach (var provider in providers)
        {
            try
            {
                readings.AddRange(await provider.ReadAsync(devices, ct));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Uma fonte quebrada não esconde as outras, mas o comando termina com erro.
                failed = true;
                Console.Error.WriteLine($"erro em {provider.GetType().Name}: {ex}");
            }
        }

        // Um aparelho dual mode é pareado duas vezes (clássico e BLE) com o mesmo ContainerId.
        foreach (var group in devices.GroupBy(d => d.ContainerId?.ToString() ?? d.Id))
        {
            var device = group.First();
            var connected = group.Any(d => d.IsConnected);
            var values = string.Join(", ", readings
                .Where(r => group.Any(d => d.Id == r.Device.Id))
                .Select(r => $"{r.Percent}% ({r.Source})")
                .Distinct());

            var state = connected ? "conectado" : "pareado";
            var text = values.Length > 0 ? values : "—";
            var note = values.Length > 0 && !connected ? "  [última conhecida]" : "";
            Console.WriteLine($"{state,-10} {device.Address}  {device.Name}: {text}{note}");
        }

        return failed ? 1 : 0;
    }
}
