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

/// <summary>O Windows guarda um dispositivo padrão para cada papel.</summary>
internal enum AudioRole
{
    General,
    Multimedia,
    Communications,
}

internal sealed record AudioDevice(string Id, string Name, AudioFlow Flow, bool IsActive, bool IsAbsent);

/// <summary>Leitura dos dispositivos de áudio e de quais são os padrões.</summary>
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
            // Inclui os inativos para explicar por que não podem virar padrão, em vez de "não encontrado".
            enumerator.EnumAudioEndpoints(ToNative(flow), AllStates, out var endpoints);
            endpoints.GetCount(out var count);
            for (uint i = 0; i < count; i++)
            {
                endpoints.Item(i, out var endpoint);
                endpoint.GetState(out var state);
                devices.Add(new AudioDevice(
                    ReadId(endpoint),
                    ReadName(endpoint, state, nameKey) ?? "(sem nome)",
                    flow,
                    state == DEVICE_STATE.DEVICE_STATE_ACTIVE,
                    state == DEVICE_STATE.DEVICE_STATE_NOTPRESENT));
            }
        }

        return devices;
    }

    /// <returns>ID do padrão, ou null quando o Windows não tem nenhum para esse papel.</returns>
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
            // Endpoint órfão: o Windows ainda o lista, mas o aparelho por trás dele não existe mais.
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
