using System.Text.Json;
using System.Text.Json.Serialization;

namespace AppBandeja.Core;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(ReadPanel), "readPanel")]
[JsonDerivedType(typeof(SwitchDefault), "switchDefault")]
[JsonDerivedType(typeof(SetConnected), "setConnected")]
public abstract record BridgeRequest(string RequestId);

public sealed record ReadPanel(string RequestId) : BridgeRequest(RequestId);

public sealed record SwitchDefault(string RequestId, string DeviceId, AudioUsage Usage) : BridgeRequest(RequestId);

public sealed record SetConnected(string RequestId, string DeviceId, bool IsConnected) : BridgeRequest(RequestId);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(PanelRead), "panel")]
[JsonDerivedType(typeof(ChangeDone), "done")]
[JsonDerivedType(typeof(RequestFailed), "failed")]
[JsonDerivedType(typeof(DevicesChanged), "changed")]
public abstract record BridgeMessage;

public sealed record Panel(IReadOnlyList<AudioDevice> Audio, IReadOnlyList<WirelessDevice> Wireless);

public sealed record PanelRead(string RequestId, Panel Panel) : BridgeMessage;

public sealed record ChangeDone(string RequestId) : BridgeMessage;

public sealed record RequestFailed(string RequestId, BridgeFailure Reason) : BridgeMessage;

public sealed record DevicesChanged : BridgeMessage;

public enum BridgeFailure
{
    DeviceUnavailable,
    NotSupported,
    NotConfirmed,
    Unexpected,
}

public static class BridgeJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        AllowOutOfOrderMetadataProperties = true,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    public static string Write(BridgeMessage message) => JsonSerializer.Serialize(message, Options);

    public static BridgeRequest ReadRequest(string json) =>
        JsonSerializer.Deserialize<BridgeRequest>(json, Options) ?? throw new JsonException("Pedido vazio.");
}

/// <summary>Atende os pedidos do painel. Não conhece janela, WebView nem sistema operacional.</summary>
public sealed class Bridge(
    IAudioSystem audio, IWirelessSystem wireless, DeviceControl control, Action<Exception, BridgeRequest> reportError)
{
    public async Task<BridgeMessage> HandleAsync(BridgeRequest request, CancellationToken ct)
    {
        try
        {
            return request switch
            {
                ReadPanel => new PanelRead(
                    request.RequestId, new Panel(audio.ReadDevices(), await wireless.ReadDevicesAsync(ct))),
                SwitchDefault change => ToMessage(
                    change, await control.SwitchDefaultAsync(change.DeviceId, change.Usage, ct)),
                SetConnected change => ToMessage(
                    change, await control.SetConnectedAsync(change.DeviceId, change.IsConnected, ct)),
                _ => throw new NotSupportedException(request.GetType().Name),
            };
        }
        catch (Exception exception) when (!ct.IsCancellationRequested)
        {
            reportError(exception, request);
            return new RequestFailed(request.RequestId, BridgeFailure.Unexpected);
        }
    }

    private static BridgeMessage ToMessage(BridgeRequest request, ChangeResult result) => result switch
    {
        ChangeResult.Done => new ChangeDone(request.RequestId),
        ChangeResult.DeviceUnavailable => new RequestFailed(request.RequestId, BridgeFailure.DeviceUnavailable),
        ChangeResult.NotSupported => new RequestFailed(request.RequestId, BridgeFailure.NotSupported),
        ChangeResult.NotConfirmed => new RequestFailed(request.RequestId, BridgeFailure.NotConfirmed),
        _ => throw new NotSupportedException(result.ToString()),
    };
}
