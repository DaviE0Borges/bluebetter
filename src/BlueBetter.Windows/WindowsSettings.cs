using System.Text.Json;

namespace BlueBetter.Windows;

/// <summary>Identity of IPolicyConfig and the vtable slot of SetDefaultEndpoint (counting IUnknown).</summary>
public sealed record PolicyConfigSettings(Guid ClassId, Guid InterfaceId, int SetDefaultEndpointSlot);

/// <summary>Windows values the CsWin32 metadata does not provide, kept in settings instead.</summary>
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
        ?? throw new InvalidDataException("windows.settings.json is empty.");
}
