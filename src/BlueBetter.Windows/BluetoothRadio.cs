using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Devices.Bluetooth;

namespace BlueBetter.Windows;

/// <summary>
/// Drops the connection at the radio, without unpairing. Asking the audio driver is not enough:
/// tested with Intel Smart Sound, it answered "ok" and the device stayed connected.
/// </summary>
internal static class BluetoothRadio
{
    public static unsafe void Disconnect(ulong address, uint disconnectIoctl)
    {
        Span<byte> input = stackalloc byte[sizeof(ulong)];
        BinaryPrimitives.WriteUInt64LittleEndian(input, address);

        var parameters = new BLUETOOTH_FIND_RADIO_PARAMS { dwSize = (uint)sizeof(BLUETOOTH_FIND_RADIO_PARAMS) };
        using var search = PInvoke.BluetoothFindFirstRadio(parameters, out var radio);
        if (search.IsInvalid)
        {
            var error = Marshal.GetLastPInvokeError();
            radio.Dispose();
            throw new Win32Exception(error);
        }

        // With more than one adapter, only the radio that owns the connection accepts the command.
        int lastError;
        do
        {
            using (radio)
            {
                if (PInvoke.DeviceIoControl(radio, disconnectIoctl, input, default, out _, null))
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
