namespace Spike.Cli.Bluetooth;

public enum BluetoothTransport
{
    /// <summary>Classic Bluetooth (BR/EDR): headphones, speakers, gamepads.</summary>
    Classic,

    /// <summary>Bluetooth Low Energy: most modern mice and keyboards.</summary>
    LowEnergy,
}

/// <summary>A device paired with the PC, as Windows sees it now.</summary>
/// <param name="Id">Windows id, used by the other commands (connect, battery).</param>
/// <param name="Address">MAC address formatted as AA:BB:CC:DD:EE:FF.</param>
/// <param name="Category">Readable kind (e.g. "Headphones", "Gamepad"), or the raw code if unknown.</param>
/// <param name="ContainerId">Groups everything Windows knows about one device (Bluetooth, audio, HID).</param>
public sealed record PairedDevice(
    string Id,
    string Name,
    string Address,
    BluetoothTransport Transport,
    string Category,
    bool IsConnected,
    Guid? ContainerId);
