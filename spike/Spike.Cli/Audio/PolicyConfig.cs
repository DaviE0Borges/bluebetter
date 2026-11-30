using System.Runtime.InteropServices;
using Windows.Win32.Media.Audio;

namespace Spike.Cli.Audio;

/// <summary>
/// Define o dispositivo padrão pela IPolicyConfig, interface COM não documentada do Windows.
/// Como ela não está no CsWin32, a identidade e a posição do método na vtable vêm da configuração.
/// </summary>
internal static class PolicyConfig
{
    // Posições 0 a 2 são de IUnknown em qualquer interface COM.
    private const int FirstOwnVtableSlot = 3;

    /// <returns>HRESULT da chamada. Sucesso não garante a troca: releia o padrão.</returns>
    public static unsafe int SetDefault(string deviceId, AudioRole role, PolicyConfigSettings settings)
    {
        if (settings.SetDefaultEndpointSlot < FirstOwnVtableSlot)
        {
            throw new InvalidDataException("setDefaultEndpointSlot aponta para um método de IUnknown.");
        }

        var type = Type.GetTypeFromCLSID(settings.ClassId, throwOnError: true)!;
        var instance = Activator.CreateInstance(type)
            ?? throw new InvalidOperationException("O Windows não criou o PolicyConfig.");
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
