using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Devices.Bluetooth;

namespace AppBandeja.Windows;

/// <summary>
/// Derruba a conexão direto no rádio, sem desparear. O pedido pelo driver de áudio não serve:
/// no teste com Intel Smart Sound ele respondia "ok" e o aparelho continuava conectado.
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

        // Com mais de um adaptador, só o rádio dono da conexão aceita o comando.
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
