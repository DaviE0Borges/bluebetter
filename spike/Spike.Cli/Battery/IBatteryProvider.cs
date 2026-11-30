using Spike.Cli.Bluetooth;

namespace Spike.Cli.Battery;

/// <param name="Device">Dispositivo a que a leitura pertence.</param>
/// <param name="Percent">0 a 100.</param>
/// <param name="Source">De onde veio o valor (GATT, Windows...).</param>
internal sealed record BatteryReading(PairedDevice Device, int Percent, string Source);

/// <summary>Uma fonte de bateria. Suportar um tipo novo de dispositivo = uma implementação nova.</summary>
internal interface IBatteryProvider
{
    Task<IReadOnlyList<BatteryReading>> ReadAsync(IReadOnlyList<PairedDevice> devices, CancellationToken ct);
}
