namespace BlueBetter.Core;

public sealed record NearbyDevice(string Id, string Name, DeviceKind Kind);

public sealed record Discovery(bool IsSearching, IReadOnlyList<NearbyDevice> Devices);

/// <param name="NeedsAnswer">True: confirm that the code matches. False: type the code on the device.</param>
public sealed record PairingPrompt(string DeviceName, string Pin, bool NeedsAnswer);

public enum PairingOutcome
{
    Paired,
    Refused,
    NotSupported,
    Unreachable,
}

/// <summary>Pairs and removes devices. One implementation per platform.</summary>
public interface IPairingSystem
{
    event EventHandler? DiscoveryChanged;

    event EventHandler<PairingPrompt>? Prompted;

    Discovery Discovery { get; }

    void StartDiscovery();

    void StopDiscovery();

    Task<PairingOutcome> PairAsync(NearbyDevice device, CancellationToken ct);

    void AnswerPrompt(bool isAccepted);

    Task RequestUnpairAsync(WirelessDevice device, CancellationToken ct);
}
