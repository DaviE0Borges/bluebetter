using System.Runtime.InteropServices;
using Windows.Win32.Media.Audio;

namespace Spike.Cli.Audio;

/// <summary>
/// Sets the default device through IPolicyConfig, an undocumented Windows COM interface.
/// It is not in CsWin32, so its identity and the method's vtable slot come from the settings.
/// </summary>
internal static class PolicyConfig
{
    // Slots 0 to 2 belong to IUnknown in every COM interface.
    private const int FirstOwnVtableSlot = 3;

    /// <returns>HRESULT of the call. Success does not guarantee the switch: read the default back.</returns>
    public static unsafe int SetDefault(string deviceId, AudioRole role, PolicyConfigSettings settings)
    {
        if (settings.SetDefaultEndpointSlot < FirstOwnVtableSlot)
        {
            throw new InvalidDataException("setDefaultEndpointSlot points to an IUnknown method.");
        }

        var type = Type.GetTypeFromCLSID(settings.ClassId, throwOnError: true)!;
        var instance = Activator.CreateInstance(type)
            ?? throw new InvalidOperationException("Windows did not create PolicyConfig.");
        var unknown = Marshal.GetIUnknownForObject(instance);
        try
        {
            var interfaceId = settings.InterfaceId;
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(unknown, in interfaceId, out var policy));
            try
            {
                var vtable = *(nint**)policy;
                var setDefault = (delegate* unmanaged[Stdcall]<nint, char*, ERole, int>)vtable[settings.SetDefaultEndpointSlot];
                fixed (char* id = deviceId)
                {
                    return setDefault(policy, id, AudioDevices.ToNative(role));
                }
            }
            finally
            {
                Marshal.Release(policy);
            }
        }
        finally
        {
            Marshal.Release(unknown);
            Marshal.FinalReleaseComObject(instance);
        }
    }
}
