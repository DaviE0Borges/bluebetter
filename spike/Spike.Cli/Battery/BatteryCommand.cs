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
                // One broken source does not hide the others, but the command ends with an error.
                failed = true;
                Console.Error.WriteLine($"error in {provider.GetType().Name}: {ex}");
            }
        }

        // A dual-mode device is paired twice (classic and BLE) with the same ContainerId.
        foreach (var group in devices.GroupBy(d => d.ContainerId?.ToString() ?? d.Id))
        {
            var device = group.First();
            var connected = group.Any(d => d.IsConnected);
            var values = string.Join(", ", readings
                .Where(r => group.Any(d => d.Id == r.Device.Id))
                .Select(r => $"{r.Percent}% ({r.Source})")
                .Distinct());

            var state = connected ? "connected" : "paired";
            var text = values.Length > 0 ? values : "—";
            var note = values.Length > 0 && !connected ? "  [last known]" : "";
            Console.WriteLine($"{state,-10} {device.Address}  {device.Name}: {text}{note}");
        }

        return failed ? 1 : 0;
    }
}
