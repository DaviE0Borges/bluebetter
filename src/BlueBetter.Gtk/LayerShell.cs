using System.Collections;
using System.Runtime.InteropServices;
using Serilog;

namespace BlueBetter.Gtk;

/// <summary>
/// Pins the panel to a corner on compositors that allow it (Hyprland, Sway, KDE). Optional: without it
/// the panel is a plain window that the compositor places.
/// </summary>
internal static partial class LayerShell
{
    private const string Library = "libgtk4-layer-shell.so.0";
    private const string Preload = "LD_PRELOAD";
    private const string Marker = "BLUEBETTER_PRELOADED";
    private const int TopLayer = 2;
    private const int RightEdge = 1;
    private const int TopEdge = 2;
    private const int KeyboardOnDemand = 2;
    private const int EdgeMargin = 8;

    /// <summary>
    /// The library only works when loaded before Wayland's own, which a managed program cannot arrange
    /// from inside: it starts itself again with the library preloaded. Does not return when that works.
    /// </summary>
    public static void EnsurePreloaded(string[] args)
    {
        var marker = Environment.GetEnvironmentVariable(Marker);
        if (marker is not null)
        {
            // Children (pactl, WebKit) must not inherit it.
            Restore(Marker, "");
            Restore(Preload, marker);
            return;
        }

        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WAYLAND_DISPLAY"))
            || Environment.ProcessPath is not { } executable
            || Path.GetFileNameWithoutExtension(executable) == "dotnet"
            || !NativeLibrary.TryLoad(Library, out _))
        {
            return;
        }

        var original = Environment.GetEnvironmentVariable(Preload) ?? "";
        var variables = new List<string?>();
        foreach (DictionaryEntry variable in Environment.GetEnvironmentVariables())
        {
            if ((string)variable.Key != Preload)
            {
                variables.Add($"{variable.Key}={variable.Value}");
            }
        }

        variables.Add($"{Preload}={(original.Length > 0 ? $"{Library}:{original}" : Library)}");
        variables.Add($"{Marker}={original}");
        variables.Add(null);
        _ = Execute(executable, [executable, .. args, null], [.. variables]);
        Log.Warning("The panel could not be pinned: restarting failed with error {Error}", Marshal.GetLastPInvokeError());
    }

    /// <returns>False when the compositor or the library does not allow it.</returns>
    public static bool TryPin(global::Gtk.Window window)
    {
        try
        {
            if (!IsSupported())
            {
                return false;
            }

            var handle = window.Handle.DangerousGetHandle();
            Initialize(handle);
            SetNamespace(handle, "bluebetter");
            SetLayer(handle, TopLayer);
            SetKeyboardMode(handle, KeyboardOnDemand);
            foreach (var edge in (ReadOnlySpan<int>)[TopEdge, RightEdge])
            {
                SetAnchor(handle, edge, true);
                SetMargin(handle, edge, EdgeMargin);
            }

            return true;
        }
        catch (DllNotFoundException)
        {
            return false;
        }
    }

    private static void Restore(string name, string value)
    {
        Environment.SetEnvironmentVariable(name, value.Length > 0 ? value : null);
        _ = value.Length > 0 ? SetVariable(name, value, 1) : UnsetVariable(name);
    }

    [LibraryImport("libc", EntryPoint = "execve", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int Execute(string path, string?[] arguments, string?[] variables);

    [LibraryImport("libc", EntryPoint = "setenv", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int SetVariable(string name, string value, int overwrite);

    [LibraryImport("libc", EntryPoint = "unsetenv", StringMarshalling = StringMarshalling.Utf8)]
    private static partial int UnsetVariable(string name);

    [LibraryImport(Library, EntryPoint = "gtk_layer_is_supported")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsSupported();

    [LibraryImport(Library, EntryPoint = "gtk_layer_init_for_window")]
    private static partial void Initialize(nint window);

    [LibraryImport(Library, EntryPoint = "gtk_layer_set_namespace", StringMarshalling = StringMarshalling.Utf8)]
    private static partial void SetNamespace(nint window, string name);

    [LibraryImport(Library, EntryPoint = "gtk_layer_set_layer")]
    private static partial void SetLayer(nint window, int layer);

    [LibraryImport(Library, EntryPoint = "gtk_layer_set_keyboard_mode")]
    private static partial void SetKeyboardMode(nint window, int mode);

    [LibraryImport(Library, EntryPoint = "gtk_layer_set_anchor")]
    private static partial void SetAnchor(nint window, int edge, [MarshalAs(UnmanagedType.Bool)] bool isAnchored);

    [LibraryImport(Library, EntryPoint = "gtk_layer_set_margin")]
    private static partial void SetMargin(nint window, int edge, int margin);
}
