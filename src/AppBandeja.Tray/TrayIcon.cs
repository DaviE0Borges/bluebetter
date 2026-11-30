using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace AppBandeja.Tray;

internal sealed partial class TrayIcon : IDisposable
{
    private const int IconSize = 32;

    private readonly NotifyIcon _icon;
    private readonly nint _iconHandle;

    public TrayIcon(PanelWindow panel)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Abrir", null, (_, _) => panel.Open());
        menu.Items.Add("Sair", null, (_, _) => Application.Exit());

        _iconHandle = DrawCables();
        _icon = new NotifyIcon
        {
            Icon = Icon.FromHandle(_iconHandle),
            Text = "Dispositivos",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _icon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                panel.Toggle();
            }
        };
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.ContextMenuStrip?.Dispose();
        _icon.Dispose();
        DestroyIcon(_iconHandle);
    }

    private static nint DrawCables()
    {
        using var bitmap = new Bitmap(IconSize, IconSize);
        using var graphics = Graphics.FromImage(bitmap);
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        DrawCable(graphics, Color.FromArgb(0xF5, 0xB8, 0x41), 20, 8);
        DrawCable(graphics, Color.FromArgb(0xFF, 0x8F, 0xA3), 27, 22);
        return bitmap.GetHicon();
    }

    private static void DrawCable(Graphics graphics, Color color, int fromY, int toY)
    {
        using var pen = new Pen(color, 4) { StartCap = LineCap.Round };
        using var brush = new SolidBrush(color);
        graphics.DrawBezier(pen, 3, fromY, 14, fromY, 12, toY, 23, toY);
        graphics.FillEllipse(brush, 19, toY - 6, 12, 12);
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint handle);
}
