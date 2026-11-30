using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Media.Audio;
using Windows.Win32.Media.KernelStreaming;
using Windows.Win32.System.Com;
using Windows.Win32.System.Com.StructuredStorage;
using Windows.Win32.System.Variant;
using Windows.Win32.UI.Shell.PropertiesSystem;

namespace Spike.Cli.Audio;

public enum BluetoothAudioAction
{
    Connect,
    Disconnect,
}

/// <summary>Result of the command sent to a Bluetooth audio driver (one per profile: A2DP, HFP...).</summary>
/// <param name="FilterId">Id of the driver (KS filter) that received the command.</param>
/// <param name="EndpointNames">Windows audio outputs/inputs that use this driver.</param>
/// <param name="HResult">0 means accepted by the driver. Any other value is an error.</param>
public sealed record FilterCommandResult(string FilterId, IReadOnlyList<string> EndpointNames, int HResult)
{
    public bool Succeeded => HResult >= 0;
}

/// <summary>
/// Connects already paired Bluetooth audio devices by asking the Windows Bluetooth
/// audio driver (KSPROPSETID_BtAudio) for a "one-shot reconnect".
/// To disconnect, see BluetoothLink.
///
/// Path: audio endpoint → topology → id of the driver behind the connector → driver as IMMDevice → IKsControl → KS property.
/// Every interface, GUID and constant comes from CsWin32 (NativeMethods.txt), none written by hand.
/// </summary>
internal static class BluetoothAudioConnector
{
    public static IReadOnlyList<FilterCommandResult> RequestConnect(Guid containerId) =>
        [.. FindFiltersForContainer(containerId).Select(f => new FilterCommandResult(
            f.FilterId,
            f.EndpointNames,
            SendProperty(f.KsControl, KSPROPERTY_BTAUDIO.KSPROPERTY_ONESHOT_RECONNECT)))];

    /// <summary>The Bluetooth link comes up before the audio; there is only sound once an output is active.</summary>
    public static bool HasActiveOutput(Guid containerId)
    {
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        enumerator.EnumAudioEndpoints(EDataFlow.eRender, DEVICE_STATE.DEVICE_STATE_ACTIVE, out var endpoints);

        var containerIdKey = ToPropertyKey(PInvoke.DEVPKEY_Device_ContainerId);
        endpoints.GetCount(out var count);
        for (uint i = 0; i < count; i++)
        {
            endpoints.Item(i, out var endpoint);
            endpoint.OpenPropertyStore(STGM.STGM_READ, out var properties);
            if (PropertyReader.ReadGuid(properties, containerIdKey) == containerId)
            {
                return true;
            }
        }

        return false;
    }

    private sealed record FilterHandle(string FilterId, List<string> EndpointNames, IKsControl KsControl);

    /// <summary>
    /// A disconnected device's endpoints become "Unplugged" instead of disappearing, so both states are searched.
    /// Output and microphone of one profile may share a driver: grouped so only one command is sent.
    /// </summary>
    private static List<FilterHandle> FindFiltersForContainer(Guid containerId)
    {
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        enumerator.EnumAudioEndpoints(
            EDataFlow.eAll,
            DEVICE_STATE.DEVICE_STATE_ACTIVE | DEVICE_STATE.DEVICE_STATE_UNPLUGGED,
            out var endpoints);

        var containerIdKey = ToPropertyKey(PInvoke.DEVPKEY_Device_ContainerId);
        var friendlyNameKey = PInvoke.PKEY_Device_FriendlyName;

        var filtersById = new Dictionary<string, FilterHandle>(StringComparer.OrdinalIgnoreCase);
        endpoints.GetCount(out var count);
        for (uint i = 0; i < count; i++)
        {
            endpoints.Item(i, out var endpoint);
            endpoint.OpenPropertyStore(STGM.STGM_READ, out var properties);
            if (PropertyReader.ReadGuid(properties, containerIdKey) != containerId)
            {
                continue;
            }

            var endpointName = PropertyReader.ReadString(properties, friendlyNameKey) ?? "(unnamed)";

            endpoint.Activate(typeof(IDeviceTopology).GUID, CLSCTX.CLSCTX_ALL, null, out var topologyObject);
            var topology = (IDeviceTopology)topologyObject;

            // The endpoint has a connector that leads to the device's driver (KS filter).
            topology.GetConnector(0, out var connector);
            var filterId = TakeCoTaskString(connector);

            if (filtersById.TryGetValue(filterId, out var existing))
            {
                existing.EndpointNames.Add(endpointName);
                continue;
            }

            // The topology does not expose IKsControl: the driver itself is opened as a device by its id.
            enumerator.GetDevice(filterId, out var filterDevice);
            filterDevice.Activate(typeof(IKsControl).GUID, CLSCTX.CLSCTX_ALL, null, out var ksControlObject);

            filtersById[filterId] = new FilterHandle(filterId, [endpointName], (IKsControl)ksControlObject);
        }

        return [.. filtersById.Values];
    }

    private static unsafe int SendProperty(IKsControl ksControl, KSPROPERTY_BTAUDIO property)
    {
        var request = new KSIDENTIFIER();
        request.Set = typeof(KSPROPSETID_BtAudio).GUID;
        request.Id = (uint)property;
        request.Flags = PInvoke.KSPROPERTY_TYPE_GET;

        return ksControl.KsProperty(&request, (uint)sizeof(KSIDENTIFIER), null, 0, out _).Value;
    }

    private static PROPERTYKEY ToPropertyKey(DEVPROPKEY key) => new() { fmtid = key.fmtid, pid = key.pid };

    /// <summary>The driver id is allocated by COM; copied to a string and freed.</summary>
    private static unsafe string TakeCoTaskString(IConnector connector)
    {
        connector.GetDeviceIdConnectedTo(out var value);
        try
        {
            return value.ToString();
        }
        finally
        {
            PInvoke.CoTaskMemFree(value.Value);
        }
    }
}
