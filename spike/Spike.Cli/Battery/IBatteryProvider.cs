using Spike.Cli.Bluetooth;

namespace Spike.Cli.Battery;

/// <param name="Device">Device the reading belongs to.</param>
/// <param name="Percent">0 to 100.</param>
/// <param name="Source">Where the value came from (GATT, Windows...).</param>
internal sealed record BatteryReading(PairedDevice Device, int Percent, string Source);

/// <summary>A battery source. Supporting a new kind of device means a new implementation.</summary>
internal interface IBatteryProvider
{
    Task<IReadOnlyList<BatteryReading>> ReadAsync(IReadOnlyList<PairedDevice> devices, CancellationToken ct);
}
