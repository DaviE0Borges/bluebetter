using System.Text.Json;
using System.Text.Json.Serialization;

namespace BlueBetter.Core;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(ReadPanel), "readPanel")]
[JsonDerivedType(typeof(SwitchDefault), "switchDefault")]
[JsonDerivedType(typeof(SetConnected), "setConnected")]
[JsonDerivedType(typeof(SavePreferences), "savePreferences")]
[JsonDerivedType(typeof(SetDiscovery), "setDiscovery")]
[JsonDerivedType(typeof(Pair), "pair")]
[JsonDerivedType(typeof(AnswerPairing), "answerPairing")]
[JsonDerivedType(typeof(Unpair), "unpair")]
[JsonDerivedType(typeof(InstallUpdate), "installUpdate")]
[JsonDerivedType(typeof(Reconnect), "reconnect")]
[JsonDerivedType(typeof(RenameDevice), "renameDevice")]
[JsonDerivedType(typeof(SetSwitchOnConnect), "setSwitchOnConnect")]
[JsonDerivedType(typeof(SetAudioHidden), "setAudioHidden")]
public abstract record BridgeRequest(string RequestId);

public sealed record ReadPanel(string RequestId) : BridgeRequest(RequestId);

public sealed record SwitchDefault(string RequestId, string DeviceId, AudioUsage Usage) : BridgeRequest(RequestId);

public sealed record SetConnected(string RequestId, string DeviceId, bool IsConnected) : BridgeRequest(RequestId);

public sealed record SavePreferences(string RequestId, Preferences Preferences) : BridgeRequest(RequestId);

public sealed record SetDiscovery(string RequestId, bool IsSearching) : BridgeRequest(RequestId);

public sealed record Pair(string RequestId, string DeviceId) : BridgeRequest(RequestId);

public sealed record AnswerPairing(string RequestId, bool IsAccepted) : BridgeRequest(RequestId);

public sealed record Unpair(string RequestId, string DeviceId) : BridgeRequest(RequestId);

public sealed record InstallUpdate(string RequestId) : BridgeRequest(RequestId);

public sealed record Reconnect(string RequestId, string DeviceId) : BridgeRequest(RequestId);

/// <param name="Name">Null brings back the name the system gives it.</param>
public sealed record RenameDevice(string RequestId, string DeviceId, string? Name) : BridgeRequest(RequestId);

public sealed record SetSwitchOnConnect(string RequestId, string DeviceId, bool IsOn) : BridgeRequest(RequestId);

/// <param name="DeviceId">An audio endpoint, not a wireless device.</param>
public sealed record SetAudioHidden(string RequestId, string DeviceId, bool IsHidden) : BridgeRequest(RequestId);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(PanelRead), "panel")]
[JsonDerivedType(typeof(ChangeDone), "done")]
[JsonDerivedType(typeof(RequestFailed), "failed")]
[JsonDerivedType(typeof(DevicesChanged), "changed")]
[JsonDerivedType(typeof(DiscoveryChanged), "discovery")]
[JsonDerivedType(typeof(PairingPrompted), "pairingPrompt")]
public abstract record BridgeMessage;

/// <summary>What the panel must know about where it runs, to offer only what works there.</summary>
public sealed record PlatformInfo(string Name, IReadOnlyList<AudioUsage> AudioUsages, bool HasTaskbarStrip);

/// <param name="ReadyVersion">New version waiting for a restart, if any.</param>
public sealed record Panel(
    IReadOnlyList<AudioDevice> Audio,
    IReadOnlyList<WirelessDevice> Wireless,
    Preferences Preferences,
    DeviceSettings DeviceSettings,
    PlatformInfo Platform,
    string? ReadyVersion);

public sealed record PanelRead(string RequestId, Panel Panel) : BridgeMessage;

public sealed record ChangeDone(string RequestId) : BridgeMessage;

public sealed record RequestFailed(string RequestId, BridgeFailure Reason) : BridgeMessage;

public sealed record DevicesChanged : BridgeMessage;

public sealed record DiscoveryChanged(Discovery Discovery) : BridgeMessage;

/// <param name="Prompt">Null closes the code prompt.</param>
public sealed record PairingPrompted(PairingPrompt? Prompt) : BridgeMessage;

public enum BridgeFailure
{
    DeviceUnavailable,
    NotSupported,
    NotConfirmed,
    Refused,
    Unreachable,
    Invalid,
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
        JsonSerializer.Deserialize<BridgeRequest>(json, Options) ?? throw new JsonException("Empty request.");
}

/// <summary>Answers the panel's requests. Knows nothing about windows, WebView or the operating system.</summary>
public sealed class Bridge(
    IAudioSystem audio,
    IWirelessSystem wireless,
    IPairingSystem pairing,
    DeviceControl control,
    PreferencesStore preferences,
    DeviceSettingsStore deviceSettings,
    PlatformInfo platform,
    Action<Exception, BridgeRequest> reportError,
    UpdateMonitor? updates = null)
{
    public async Task<BridgeMessage> HandleAsync(BridgeRequest request, CancellationToken ct)
    {
        try
        {
            return request switch
            {
                ReadPanel => new PanelRead(
                    request.RequestId,
                    new Panel(
                        audio.ReadDevices(), await wireless.ReadDevicesAsync(ct), preferences.Current,
                        deviceSettings.Current, platform, updates?.ReadyVersion)),
                SwitchDefault change => ToMessage(
                    change, await control.SwitchDefaultAsync(change.DeviceId, change.Usage, ct)),
                SetConnected change => ToMessage(
                    change, await control.SetConnectedAsync(change.DeviceId, change.IsConnected, ct)),
                Pair change => ToMessage(change, await control.PairAsync(change.DeviceId, ct)),
                Unpair change => ToMessage(change, await UnpairAsync(change.DeviceId, ct)),
                Reconnect change => ToMessage(change, await control.ReconnectAsync(change.DeviceId, ct)),
                RenameDevice change => ToMessage(change, await RenameAsync(change, ct)),
                SetSwitchOnConnect change => ToMessage(
                    change,
                    await ChangeSettingsAsync(
                        change.DeviceId, () => deviceSettings.SetSwitchOnConnect(change.DeviceId, change.IsOn), ct)),
                SetAudioHidden change => ToMessage(change, SetAudioHidden(change)),
                SavePreferences change => Do(change, () => preferences.Save(change.Preferences)),
                AnswerPairing change => Do(change, () => pairing.AnswerPrompt(change.IsAccepted)),
                SetDiscovery change => Do(change, change.IsSearching ? pairing.StartDiscovery : pairing.StopDiscovery),
                InstallUpdate => updates?.TryRestart() == true
                    ? new ChangeDone(request.RequestId)
                    : new RequestFailed(request.RequestId, BridgeFailure.NotSupported),
                _ => throw new NotSupportedException(request.GetType().Name),
            };
        }
        catch (Exception exception) when (!ct.IsCancellationRequested)
        {
            reportError(exception, request);
            return new RequestFailed(request.RequestId, BridgeFailure.Unexpected);
        }
    }

    private async Task<ChangeResult> UnpairAsync(string deviceId, CancellationToken ct)
    {
        var result = await control.UnpairAsync(deviceId, ct);
        if (result == ChangeResult.Done)
        {
            deviceSettings.Forget(deviceId);
        }

        return result;
    }

    private Task<ChangeResult> RenameAsync(RenameDevice change, CancellationToken ct) =>
        change.Name is not null && !DeviceSettings.IsValidName(change.Name)
            ? Task.FromResult(ChangeResult.Invalid)
            : ChangeSettingsAsync(change.DeviceId, () => deviceSettings.Rename(change.DeviceId, change.Name), ct);

    private ChangeResult SetAudioHidden(SetAudioHidden change)
    {
        var result = CanSetAudioHidden(change);
        if (result == ChangeResult.Done)
        {
            deviceSettings.SetAudioHidden(change.DeviceId, change.IsHidden);
        }

        return result;
    }

    /// <summary>Only an endpoint on screen can be hidden; showing one again always works, even after it left.</summary>
    private ChangeResult CanSetAudioHidden(SetAudioHidden change) =>
        !change.IsHidden || audio.ReadDevices().Any(d => d.Id == change.DeviceId)
            ? ChangeResult.Done
            : ChangeResult.DeviceUnavailable;

    /// <summary>Settings are kept only for paired devices.</summary>
    private async Task<ChangeResult> ChangeSettingsAsync(string deviceId, Action change, CancellationToken ct)
    {
        if ((await wireless.ReadDevicesAsync(ct)).All(d => d.Id != deviceId))
        {
            return ChangeResult.DeviceUnavailable;
        }

        change();
        return ChangeResult.Done;
    }

    private static ChangeDone Do(BridgeRequest request, Action action)
    {
        action();
        return new ChangeDone(request.RequestId);
    }

    private static BridgeMessage ToMessage(BridgeRequest request, ChangeResult result) => result switch
    {
        ChangeResult.Done => new ChangeDone(request.RequestId),
        ChangeResult.DeviceUnavailable => new RequestFailed(request.RequestId, BridgeFailure.DeviceUnavailable),
        ChangeResult.NotSupported => new RequestFailed(request.RequestId, BridgeFailure.NotSupported),
        ChangeResult.NotConfirmed => new RequestFailed(request.RequestId, BridgeFailure.NotConfirmed),
        ChangeResult.Refused => new RequestFailed(request.RequestId, BridgeFailure.Refused),
        ChangeResult.Unreachable => new RequestFailed(request.RequestId, BridgeFailure.Unreachable),
        ChangeResult.Invalid => new RequestFailed(request.RequestId, BridgeFailure.Invalid),
        _ => throw new NotSupportedException(result.ToString()),
    };
}
