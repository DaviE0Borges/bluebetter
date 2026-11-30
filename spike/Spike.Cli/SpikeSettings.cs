using System.Text.Json;

namespace Spike.Cli;

/// <param name="DisconnectIoctl">IOCTL_BTH_DISCONNECT_DEVICE (bthioctl.h), ausente do metadado do CsWin32.</param>
internal sealed record BluetoothSettings(uint DisconnectIoctl);

internal sealed record BatterySettings(IReadOnlyList<string> PnpProperties);

/// <summary>Identidade da IPolicyConfig e posição de SetDefaultEndpoint na vtable (contando IUnknown).</summary>
internal sealed record PolicyConfigSettings(Guid ClassId, Guid InterfaceId, int SetDefaultEndpointSlot);

/// <param name="StaleAfterDays">Sem uso há mais dias que isso, vira candidato.</param>
/// <param name="LastConnectedProperty">Última conexão Bluetooth; propriedade ausente do metadado do CsWin32.</param>
internal sealed record CleanupSettings(int StaleAfterDays, string LastConnectedProperty);

/// <summary>Valores do Windows que o metadado do CsWin32 não fornece; por isso ficam em configuração.</summary>
internal sealed record SpikeSettings(BluetoothSettings Bluetooth, BatterySettings Battery, PolicyConfigSettings PolicyConfig, CleanupSettings Cleanup)
{
    private const string FileName = "spike.settings.json";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    public static async Task<SpikeSettings> LoadAsync(CancellationToken ct)
    {
        await using var stream = File.OpenRead(Path.Combine(AppContext.BaseDirectory, FileName));
        return await JsonSerializer.DeserializeAsync<SpikeSettings>(stream, JsonOptions, ct)
            ?? throw new InvalidDataException($"{FileName} está vazio.");
    }
}
