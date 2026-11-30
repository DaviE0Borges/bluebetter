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

/// <summary>Resultado do comando enviado a um driver de áudio Bluetooth (um por perfil: A2DP, HFP...).</summary>
/// <param name="FilterId">ID do driver (filtro KS) que recebeu o comando.</param>
/// <param name="EndpointNames">Saídas/entradas de áudio do Windows que usam esse driver.</param>
/// <param name="HResult">0 = aceito pelo driver. Qualquer outro valor é erro.</param>
public sealed record FilterCommandResult(string FilterId, IReadOnlyList<string> EndpointNames, int HResult)
{
    public bool Succeeded => HResult >= 0;
}

/// <summary>
/// Conecta dispositivos de áudio Bluetooth já pareados, pedindo ao driver de áudio
/// Bluetooth do Windows (KSPROPSETID_BtAudio) um "one-shot reconnect".
/// Para desconectar, ver BluetoothLink.
///
/// Caminho: endpoint de áudio → topologia → ID do driver ligado ao conector → driver como IMMDevice → IKsControl → propriedade KS.
/// Todas as interfaces, GUIDs e constantes vêm do CsWin32 (NativeMethods.txt), nada escrito à mão.
/// </summary>
internal static class BluetoothAudioConnector
{
    public static IReadOnlyList<FilterCommandResult> RequestConnect(Guid containerId) =>
        [.. FindFiltersForContainer(containerId).Select(f => new FilterCommandResult(
            f.FilterId,
            f.EndpointNames,
            SendProperty(f.KsControl, KSPROPERTY_BTAUDIO.KSPROPERTY_ONESHOT_RECONNECT)))];

    /// <summary>O link Bluetooth sobe antes do áudio; só há som quando existe uma saída ativa.</summary>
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
            if (ReadGuid(properties, containerIdKey) == containerId)
            {
                return true;
            }
        }

        return false;
    }

    private sealed record FilterHandle(string FilterId, List<string> EndpointNames, IKsControl KsControl);

    /// <summary>
    /// Endpoints de um dispositivo desconectado ficam "Unplugged", não somem; por isso buscamos os dois estados.
    /// Saída e microfone do mesmo perfil podem apontar para o mesmo driver: agrupamos para mandar um comando só.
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
            if (ReadGuid(properties, containerIdKey) != containerId)
            {
                continue;
            }

            var endpointName = ReadString(properties, friendlyNameKey) ?? "(sem nome)";

            endpoint.Activate(typeof(IDeviceTopology).GUID, CLSCTX.CLSCTX_ALL, null, out var topologyObject);
            var topology = (IDeviceTopology)topologyObject;

            // O endpoint tem um conector que liga no driver (filtro KS) do dispositivo.
            topology.GetConnector(0, out var connector);
            var filterId = TakeCoTaskString(connector);

            if (filtersById.TryGetValue(filterId, out var existing))
            {
                existing.EndpointNames.Add(endpointName);
                continue;
            }

            // O IKsControl não sai da topologia: abrimos o próprio driver como dispositivo pelo ID dele.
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

    /// <summary>O ID do driver vem alocado pelo COM; copiamos para string e liberamos.</summary>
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

    private static unsafe Guid? ReadGuid(IPropertyStore store, PROPERTYKEY key)
    {
        store.GetValue(&key, out var value);
        try
        {
            return value.vt == VARENUM.VT_CLSID && value.puuid is not null ? *value.puuid : null;
        }
        finally
        {
            _ = PInvoke.PropVariantClear(ref value);
        }
    }

    private static unsafe string? ReadString(IPropertyStore store, PROPERTYKEY key)
    {
        store.GetValue(&key, out var value);
        try
        {
            if (value.vt == VARENUM.VT_EMPTY || PInvoke.PropVariantToStringAlloc(value, out var text).Failed)
            {
                return null;
            }

            try
            {
                return text.ToString();
            }
            finally
            {
                PInvoke.CoTaskMemFree(text.Value);
            }
        }
        finally
        {
            _ = PInvoke.PropVariantClear(ref value);
        }
    }
}
