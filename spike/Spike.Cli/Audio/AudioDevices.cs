using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Media.Audio;
using Windows.Win32.System.Com;

namespace Spike.Cli.Audio;

internal enum AudioFlow
{
    Output,
    Input,
}

/// <summary>Windows keeps one default device per role.</summary>
internal enum AudioRole
{
    General,
    Multimedia,
    Communications,
}

internal sealed record AudioDevice(string Id, string Name, AudioFlow Flow, bool IsActive, bool IsAbsent);

/// <summary>Reads audio devices and which ones are the defaults.</summary>
internal static class AudioDevices
{
    private const DEVICE_STATE AllStates =
        DEVICE_STATE.DEVICE_STATE_ACTIVE | DEVICE_STATE.DEVICE_STATE_DISABLED |
        DEVICE_STATE.DEVICE_STATE_NOTPRESENT | DEVICE_STATE.DEVICE_STATE_UNPLUGGED;

    public static IReadOnlyList<AudioDevice> List()
    {
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        var nameKey = PInvoke.PKEY_Device_FriendlyName;
        var devices = new List<AudioDevice>();

        foreach (var flow in Enum.GetValues<AudioFlow>())
        {
            // Includes inactive ones to explain why they cannot become the default, instead of "not found".
            enumerator.EnumAudioEndpoints(ToNative(flow), AllStates, out var endpoints);
            endpoints.GetCount(out var count);
            for (uint i = 0; i < count; i++)
            {
                endpoints.Item(i, out var endpoint);
                endpoint.GetState(out var state);
                devices.Add(new AudioDevice(
                    ReadId(endpoint),
                    ReadName(endpoint, state, nameKey) ?? "(unnamed)",
                    flow,
                    state == DEVICE_STATE.DEVICE_STATE_ACTIVE,
                    state == DEVICE_STATE.DEVICE_STATE_NOTPRESENT));
            }
        }

        return devices;
    }

    /// <returns>The default's id, or null when Windows has none for that role.</returns>
    public static string? GetDefaultId(AudioFlow flow, AudioRole role)
    {
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        try
        {
            enumerator.GetDefaultAudioEndpoint(ToNative(flow), ToNative(role), out var endpoint);
            return ReadId(endpoint);
        }
        catch (COMException ex) when (ex.HResult == PInvoke.HRESULT_FROM_WIN32(WIN32_ERROR.ERROR_NOT_FOUND))
        {
            return null;
        }
    }

    public static ERole ToNative(AudioRole role) => role switch
    {
        AudioRole.General => ERole.eConsole,
        AudioRole.Multimedia => ERole.eMultimedia,
        AudioRole.Communications => ERole.eCommunications,
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, null),
    };

    private static EDataFlow ToNative(AudioFlow flow) =>
        flow == AudioFlow.Output ? EDataFlow.eRender : EDataFlow.eCapture;

    private static string? ReadName(IMMDevice endpoint, DEVICE_STATE state, PROPERTYKEY nameKey)
    {
        try
        {
            endpoint.OpenPropertyStore(STGM.STGM_READ, out var properties);
            return PropertyReader.ReadString(properties, nameKey);
        }
        catch (COMException) when (state != DEVICE_STATE.DEVICE_STATE_ACTIVE)
        {
            // Orphan endpoint: Windows still lists it, but the device behind it is gone.
            return null;
        }
    }

    private static unsafe string ReadId(IMMDevice device)
    {
        device.GetId(out var id);
        try
        {
            return id.ToString();
        }
        finally
        {
            PInvoke.CoTaskMemFree(id.Value);
        }
    }
}
