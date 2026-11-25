namespace Spike.Cli.Bluetooth;

public enum BluetoothTransport
{
    /// <summary>Bluetooth clássico (BR/EDR): fones, caixas de som, controles.</summary>
    Classic,

    /// <summary>Bluetooth Low Energy: a maioria dos mouses e teclados modernos.</summary>
    LowEnergy,
}

/// <summary>Um dispositivo pareado com o PC, como o Windows o enxerga agora.</summary>
/// <param name="Id">ID do Windows, usado pelos próximos comandos (connect, battery).</param>
/// <param name="Address">Endereço MAC no formato AA:BB:CC:DD:EE:FF.</param>
/// <param name="Category">Tipo legível (ex.: "Headphones", "Gamepad"), ou o código cru se desconhecido.</param>
/// <param name="ContainerId">Agrupa tudo que o Windows sabe do mesmo aparelho (Bluetooth, áudio, HID).</param>
public sealed record PairedDevice(
    string Id,
    string Name,
    string Address,
    BluetoothTransport Transport,
    string Category,
    bool IsConnected,
    Guid? ContainerId);
