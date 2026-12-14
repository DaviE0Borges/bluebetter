using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Media.Audio;
using Windows.Win32.Media.KernelStreaming;
using Windows.Win32.System.Com;

namespace BlueBetter.Windows;

/// <summary>The audio side of a Bluetooth device, found by its ContainerId.</summary>
internal static class BluetoothAudio
{
    // When disconnected, the endpoint becomes "Unplugged" instead of disappearing.
    private const DEVICE_STATE Reachable = DEVICE_STATE.DEVICE_STATE_ACTIVE | DEVICE_STATE.DEVICE_STATE_UNPLUGGED;

    public static HashSet<Guid> ReadContainers(Action<Exception?, string> reportProblem) =>
        [.. Find(EDataFlow.eAll, Reachable, reportProblem).Select(e => e.ContainerId)];

    public static bool HasActiveOutput(Guid containerId, Action<Exception?, string> reportProblem) =>
        Find(EDataFlow.eRender, DEVICE_STATE.DEVICE_STATE_ACTIVE, reportProblem).Any(e => e.ContainerId == containerId);

    public static HashSet<string> ReadActiveEndpointIds(Guid containerId, Action<Exception?, string> reportProblem) =>
        Find(EDataFlow.eAll, DEVICE_STATE.DEVICE_STATE_ACTIVE, reportProblem)
            .Where(e => e.ContainerId == containerId)
            .Select(e => WindowsAudio.ReadId(e.Endpoint))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    public static void RequestConnect(Guid containerId, Action<Exception?, string> reportProblem)
    {
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        var driverIds = Find(EDataFlow.eAll, Reachable, reportProblem)
            .Where(e => e.ContainerId == containerId)
            .Select(e => ReadDriverId(e.Endpoint))
            .Distinct(StringComparer.OrdinalIgnoreCase);

        var results = driverIds.Select(id => SendReconnect(enumerator, id)).ToList();
        if (results.Count == 0)
        {
            throw new InvalidOperationException("The device has no Bluetooth audio driver.");
        }

        if (results.All(r => r < 0))
        {
            Marshal.ThrowExceptionForHR(results[0]);
        }
    }

    private static List<(IMMDevice Endpoint, Guid ContainerId)> Find(
        EDataFlow flow, DEVICE_STATE states, Action<Exception?, string> reportProblem)
    {
        var key = new PROPERTYKEY
        {
            fmtid = PInvoke.DEVPKEY_Device_ContainerId.fmtid,
            pid = PInvoke.DEVPKEY_Device_ContainerId.pid,
        };
        var found = new List<(IMMDevice, Guid)>();
        foreach (var endpoint in WindowsAudio.Enumerate((IMMDeviceEnumerator)new MMDeviceEnumerator(), flow, states))
        {
            try
            {
                endpoint.OpenPropertyStore(STGM.STGM_READ, out var properties);
                if (PropertyReader.ReadGuid(properties, key) is { } containerId)
                {
                    found.Add((endpoint, containerId));
                }
            }
            catch (Exception exception)
            {
                reportProblem(exception, "Failed to read an audio device's identity.");
            }
        }

        return found;
    }

    private static unsafe string ReadDriverId(IMMDevice endpoint)
    {
        endpoint.Activate(typeof(IDeviceTopology).GUID, CLSCTX.CLSCTX_ALL, null, out var topology);
        ((IDeviceTopology)topology).GetConnector(0, out var connector);
        connector.GetDeviceIdConnectedTo(out var id);
        try
        {
            return id.ToString();
        }
        finally
        {
            PInvoke.CoTaskMemFree(id.Value);
        }
    }

    private static unsafe int SendReconnect(IMMDeviceEnumerator enumerator, string driverId)
    {
        enumerator.GetDevice(driverId, out var driver);
        driver.Activate(typeof(IKsControl).GUID, CLSCTX.CLSCTX_ALL, null, out var control);

        var request = new KSIDENTIFIER();
        request.Set = typeof(KSPROPSETID_BtAudio).GUID;
        request.Id = (uint)KSPROPERTY_BTAUDIO.KSPROPERTY_ONESHOT_RECONNECT;
        request.Flags = PInvoke.KSPROPERTY_TYPE_GET;
        return ((IKsControl)control).KsProperty(&request, (uint)sizeof(KSIDENTIFIER), null, 0, out _).Value;
    }
}
