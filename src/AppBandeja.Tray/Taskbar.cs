using Windows.Win32;
using Windows.Win32.Foundation;

namespace AppBandeja.Tray;

/// <param name="Bounds">Faixa da barra de tarefas principal.</param>
/// <param name="TrayLeft">Onde começa a área do relógio e dos ícones.</param>
internal sealed record Taskbar(Rectangle Bounds, int TrayLeft)
{
    /// <returns>Null quando a barra não existe no momento (Explorer reiniciando).</returns>
    public static Taskbar? Find()
    {
        var bar = PInvoke.FindWindowEx(HWND.Null, HWND.Null, "Shell_TrayWnd", null);
        var tray = PInvoke.FindWindowEx(bar, HWND.Null, "TrayNotifyWnd", null);
        if (bar.IsNull || tray.IsNull
            || !PInvoke.GetWindowRect(bar, out var barRect) || !PInvoke.GetWindowRect(tray, out var trayRect))
        {
            return null;
        }

        // Com ocultação automática a barra sai da tela; a caixa fica onde a barra apareceria.
        Rectangle bounds = barRect;
        var screen = Screen.FromRectangle(bounds).Bounds;
        bounds.Y = Math.Clamp(bounds.Y, screen.Top, Math.Max(screen.Top, screen.Bottom - bounds.Height));
        return new Taskbar(bounds, trayRect.left);
    }
}
