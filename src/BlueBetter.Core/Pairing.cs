namespace BlueBetter.Core;

public sealed record NearbyDevice(string Id, string Name, DeviceKind Kind);

public sealed record Discovery(bool IsSearching, IReadOnlyList<NearbyDevice> Devices);

/// <param name="NeedsAnswer">True: confirmar que o código é igual. False: digitar o código no aparelho.</param>
public sealed record PairingPrompt(string DeviceName, string Pin, bool NeedsAnswer);

public enum PairingOutcome
{
    Paired,
    Refused,
    NotSupported,
    Unreachable,
}

/// <summary>Parear e remover aparelhos. Uma implementação por plataforma.</summary>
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
