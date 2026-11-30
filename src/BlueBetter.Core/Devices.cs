namespace BlueBetter.Core;

public enum AudioFlow
{
    Output,
    Input,
}

/// <summary>General inclui multimídia: o Windows muda os dois juntos.</summary>
public enum AudioUsage
{
    General,
    Communications,
}

public enum DeviceKind
{
    Headphones,
    Speaker,
    Mouse,
    Keyboard,
    Gamepad,
    Phone,
    Other,
}

public sealed record AudioDevice(string Id, string Name, AudioFlow Flow, IReadOnlyList<AudioUsage> DefaultFor);

/// <param name="CanToggle">O computador consegue conectar e desconectar; alguns aparelhos só conectam sozinhos.</param>
/// <param name="LastConnected">Null quando o sistema não informa.</param>
public sealed record WirelessDevice(
    string Id,
    string Name,
    DeviceKind Kind,
    bool IsConnected,
    bool CanToggle,
    int? BatteryPercent,
    DateTimeOffset? LastConnected = null);

/// <summary>Áudio do sistema operacional. Uma implementação por plataforma.</summary>
public interface IAudioSystem
{
    event EventHandler? Changed;

    /// <returns>Só os dispositivos ativos.</returns>
    IReadOnlyList<AudioDevice> ReadDevices();

    void RequestDefault(AudioDevice device, AudioUsage usage);
}

/// <summary>Aparelhos sem fio do sistema operacional. Uma implementação por plataforma.</summary>
public interface IWirelessSystem
{
    Task<IReadOnlyList<WirelessDevice>> ReadDevicesAsync(CancellationToken ct);

    Task RequestConnectionAsync(WirelessDevice device, bool isConnected, CancellationToken ct);

    /// <summary>O aparelho está mesmo no estado pedido, inclusive pronto para tocar som se for de áudio.</summary>
    Task<bool> IsSettledAsync(WirelessDevice device, bool isConnected, CancellationToken ct);
}
