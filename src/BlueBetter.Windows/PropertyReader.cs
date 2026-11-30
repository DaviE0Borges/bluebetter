using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Variant;
using Windows.Win32.UI.Shell.PropertiesSystem;

namespace BlueBetter.Windows;

/// <summary>Lê valores de um IPropertyStore já liberando a memória nativa.</summary>
internal static class PropertyReader
{
    public static unsafe Guid? ReadGuid(IPropertyStore store, PROPERTYKEY key)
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

    public static unsafe string? ReadString(IPropertyStore store, PROPERTYKEY key)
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
