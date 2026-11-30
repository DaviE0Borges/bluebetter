using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Devices.DeviceAndDriverInstallation;
using Windows.Win32.Devices.Properties;
using Windows.Win32.Foundation;

namespace Spike.Cli.Cleanup;

/// <summary>Registro PnP de um endpoint de áudio, inclusive de aparelhos que não estão mais conectados.</summary>
internal sealed record AudioDeviceNode(string? Name, DateTime? LastArrival, Guid? ContainerId)
{
    private const string InstancePrefix = @"SWD\MMDEVAPI\";

    /// <returns>Null quando o Windows não tem mais o registro do aparelho (endpoint órfão).</returns>
    public static unsafe AudioDeviceNode? Find(string endpointId)
    {
        uint node;
        fixed (char* id = InstancePrefix + endpointId)
        {
            var result = PInvoke.CM_Locate_DevNode(&node, new PWSTR(id), CM_LOCATE_DEVNODE_FLAGS.CM_LOCATE_DEVNODE_PHANTOM);
            if (result == CONFIGRET.CR_NO_SUCH_DEVNODE)
            {
                return null;
            }

            Check(result);
        }

        var name = Read(node, PInvoke.DEVPKEY_Device_FriendlyName, DEVPROPTYPE.DEVPROP_TYPE_STRING);
        var arrival = Read(node, PInvoke.DEVPKEY_Device_LastArrivalDate, DEVPROPTYPE.DEVPROP_TYPE_FILETIME);
        var container = Read(node, PInvoke.DEVPKEY_Device_ContainerId, DEVPROPTYPE.DEVPROP_TYPE_GUID);

        return new AudioDeviceNode(
            name is null ? null : MemoryMarshal.Cast<byte, char>(name).TrimEnd('\0').ToString(),
            arrival is null ? null : DateTime.FromFileTime(BitConverter.ToInt64(arrival)),
            container is null ? null : new Guid(container));
    }

    private static unsafe byte[]? Read(uint node, DEVPROPKEY key, DEVPROPTYPE expected)
    {
        DEVPROPTYPE type;
        uint size = 0;
        var result = PInvoke.CM_Get_DevNode_Property(node, &key, &type, null, &size, 0);
        if (result == CONFIGRET.CR_NO_SUCH_VALUE)
        {
            return null;
        }

        if (result != CONFIGRET.CR_BUFFER_SMALL)
        {
            Check(result);
        }

        var buffer = new byte[size];
        fixed (byte* pointer = buffer)
        {
            Check(PInvoke.CM_Get_DevNode_Property(node, &key, &type, pointer, &size, 0));
        }

        return type == expected ? buffer : null;
    }

    private static void Check(CONFIGRET result)
    {
        if (result != CONFIGRET.CR_SUCCESS)
        {
            throw new InvalidOperationException($"O Windows recusou a leitura do dispositivo: {result}");
        }
    }
}
