using System.Text.Json;

namespace AppBandeja.Windows;

/// <summary>Identidade da IPolicyConfig e posição de SetDefaultEndpoint na vtable (contando IUnknown).</summary>
public sealed record PolicyConfigSettings(Guid ClassId, Guid InterfaceId, int SetDefaultEndpointSlot);

/// <summary>Valores do Windows que o metadado do CsWin32 não fornece; por isso ficam em configuração.</summary>
public sealed record WindowsSettings(
    uint BluetoothDisconnectIoctl, IReadOnlyList<string> BatteryProperties, string LastConnectedProperty, PolicyConfigSettings PolicyConfig)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    public static WindowsSettings Load() =>
        JsonSerializer.Deserialize<WindowsSettings>(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "windows.settings.json")), JsonOptions)
        ?? throw new InvalidDataException("windows.settings.json está vazio.");
}
