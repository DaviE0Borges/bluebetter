using System.Text.Json;

namespace Spike.Cli;

/// <param name="DisconnectIoctl">IOCTL_BTH_DISCONNECT_DEVICE (bthioctl.h), missing from the CsWin32 metadata.</param>
internal sealed record BluetoothSettings(uint DisconnectIoctl);

internal sealed record BatterySettings(IReadOnlyList<string> PnpProperties);

/// <summary>Identity of IPolicyConfig and the vtable slot of SetDefaultEndpoint (counting IUnknown).</summary>
internal sealed record PolicyConfigSettings(Guid ClassId, Guid InterfaceId, int SetDefaultEndpointSlot);

/// <param name="StaleAfterDays">Unused for more days than this, it becomes a candidate.</param>
/// <param name="LastConnectedProperty">Last Bluetooth connection; property missing from the CsWin32 metadata.</param>
internal sealed record CleanupSettings(int StaleAfterDays, string LastConnectedProperty);

/// <summary>Windows values the CsWin32 metadata does not provide, kept in settings instead.</summary>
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
            ?? throw new InvalidDataException($"{FileName} is empty.");
    }
}
