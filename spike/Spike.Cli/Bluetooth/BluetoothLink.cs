using System.Buffers.Binary;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Devices.Bluetooth;

namespace Spike.Cli.Bluetooth;

/// <summary>
/// Drops a device's connection at the radio, without unpairing. Works for any classic device.
/// Needed because offloaded audio drivers (e.g. Intel Smart Sound) accept the Kernel
/// Streaming disconnect request without ending the connection.
/// </summary>
internal static class BluetoothLink
{
    public static unsafe void Disconnect(PairedDevice device, BluetoothSettings settings)
    {
        Span<byte> address = stackalloc byte[sizeof(ulong)];
        BinaryPrimitives.WriteUInt64LittleEndian(
            address,
            ulong.Parse(device.Address.Replace(":", "", StringComparison.Ordinal), NumberStyles.HexNumber, CultureInfo.InvariantCulture));

        var parameters = new BLUETOOTH_FIND_RADIO_PARAMS { dwSize = (uint)sizeof(BLUETOOTH_FIND_RADIO_PARAMS) };
        using var search = PInvoke.BluetoothFindFirstRadio(parameters, out var radio);
        if (search.IsInvalid)
        {
            var error = Marshal.GetLastPInvokeError();
            radio.Dispose();
            throw new Win32Exception(error, "No Bluetooth radio available.");
        }

        // With more than one adapter, only the radio that owns the connection accepts the command.
        int lastError;
        do
        {
            using (radio)
            {
                if (PInvoke.DeviceIoControl(radio, settings.DisconnectIoctl, address, default, out _, null))
                {
                    return;
                }

                lastError = Marshal.GetLastPInvokeError();
            }
        }
        while (PInvoke.BluetoothFindNextRadio(search, out radio));

        throw new Win32Exception(lastError);
    }
}
