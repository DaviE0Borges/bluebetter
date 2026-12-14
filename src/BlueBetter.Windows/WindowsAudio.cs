using System.Runtime.InteropServices;
using BlueBetter.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Media.Audio;
using Windows.Win32.System.Com;

namespace BlueBetter.Windows;

public sealed class WindowsAudio : IAudioSystem, IDisposable
{
    private readonly WindowsSettings _settings;
    private readonly IMMDeviceEnumerator _notifier = (IMMDeviceEnumerator)new MMDeviceEnumerator();
    private readonly ChangeListener _listener;

    public WindowsAudio(WindowsSettings settings)
    {
        _settings = settings;
        _listener = new ChangeListener(() => Changed?.Invoke(this, EventArgs.Empty));
        _notifier.RegisterEndpointNotificationCallback(_listener);
    }

    public event EventHandler? Changed;

    public IReadOnlyList<AudioUsage> Usages { get; } = [AudioUsage.General, AudioUsage.Communications];

    public IReadOnlyList<AudioDevice> ReadDevices()
    {
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        var devices = new List<AudioDevice>();
        foreach (var flow in Enum.GetValues<AudioFlow>())
        {
            var defaults = Enum.GetValues<AudioUsage>().ToDictionary(u => u, u => ReadDefaultId(enumerator, flow, u));
            foreach (var endpoint in Enumerate(enumerator, ToNative(flow), DEVICE_STATE.DEVICE_STATE_ACTIVE))
            {
                var id = ReadId(endpoint);
                devices.Add(new AudioDevice(
                    id, ReadName(endpoint), flow, [.. defaults.Where(d => d.Value == id).Select(d => d.Key)]));
            }
        }

        return devices;
    }

    public void RequestDefault(AudioDevice device, AudioUsage usage)
    {
        ERole[] roles = usage == AudioUsage.Communications
            ? [ERole.eCommunications]
            : [ERole.eConsole, ERole.eMultimedia];
        foreach (var role in roles)
        {
            PolicyConfig.SetDefault(device.Id, role, _settings.PolicyConfig);
        }
    }

    public void Dispose() => _notifier.UnregisterEndpointNotificationCallback(_listener);

    internal static IEnumerable<IMMDevice> Enumerate(IMMDeviceEnumerator enumerator, EDataFlow flow, DEVICE_STATE states)
    {
        enumerator.EnumAudioEndpoints(flow, states, out var endpoints);
        endpoints.GetCount(out var count);
        for (uint i = 0; i < count; i++)
        {
            endpoints.Item(i, out var endpoint);
            yield return endpoint;
        }
    }

    private static string ReadName(IMMDevice endpoint)
    {
        endpoint.OpenPropertyStore(STGM.STGM_READ, out var properties);
        return PropertyReader.ReadString(properties, PInvoke.PKEY_Device_FriendlyName) ?? "Unnamed device";
    }

    private static string? ReadDefaultId(IMMDeviceEnumerator enumerator, AudioFlow flow, AudioUsage usage)
    {
        try
        {
            var role = usage == AudioUsage.Communications ? ERole.eCommunications : ERole.eConsole;
            enumerator.GetDefaultAudioEndpoint(ToNative(flow), role, out var endpoint);
            return ReadId(endpoint);
        }
        catch (COMException exception) when (exception.HResult == PInvoke.HRESULT_FROM_WIN32(WIN32_ERROR.ERROR_NOT_FOUND))
        {
            return null;
        }
    }

    private static EDataFlow ToNative(AudioFlow flow) =>
        flow == AudioFlow.Output ? EDataFlow.eRender : EDataFlow.eCapture;

    internal static unsafe string ReadId(IMMDevice endpoint)
    {
        endpoint.GetId(out var id);
        try
        {
            return id.ToString();
        }
        finally
        {
            PInvoke.CoTaskMemFree(id.Value);
        }
    }

    private sealed class ChangeListener(Action onChange) : IMMNotificationClient
    {
        public void OnDeviceStateChanged(PCWSTR pwstrDeviceId, DEVICE_STATE dwNewState) => onChange();

        public void OnDeviceAdded(PCWSTR pwstrDeviceId) => onChange();

        public void OnDeviceRemoved(PCWSTR pwstrDeviceId) => onChange();

        public void OnDefaultDeviceChanged(EDataFlow flow, ERole role, PCWSTR pwstrDefaultDeviceId) => onChange();

        // Fires on every volume change; nothing in the panel depends on it.
        public void OnPropertyValueChanged(PCWSTR pwstrDeviceId, PROPERTYKEY key)
        {
        }
    }
}
