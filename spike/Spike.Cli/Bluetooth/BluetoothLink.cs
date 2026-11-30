using System.Buffers.Binary;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Devices.Bluetooth;

namespace Spike.Cli.Bluetooth;

/// <summary>
/// Derruba a conexão de um dispositivo direto no rádio, sem desparear. Vale para qualquer tipo clássico.
/// Necessário porque drivers de áudio com offload (ex.: Intel Smart Sound) aceitam o pedido
/// de desconexão do Kernel Streaming sem encerrar a conexão.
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
            throw new Win32Exception(error, "Nenhum rádio Bluetooth disponível.");
        }

        // Com mais de um adaptador, só o rádio dono da conexão aceita o comando.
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
