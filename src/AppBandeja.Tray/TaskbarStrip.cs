using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using AppBandeja.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.WindowsAndMessaging;

namespace AppBandeja.Tray;

/// <summary>
/// Caixa sobre a barra de tarefas com os aparelhos conectados e a bateria. Nunca some.
/// Fica por cima da barra em vez de dentro dela: o Windows 11 não aceita mais faixas de terceiros,
/// e se anexar à janela do Explorer poderia travá-lo junto com este aplicativo.
/// </summary>
internal sealed class TaskbarStrip : Form
{
    private const int FollowIntervalMs = 400;
    private const int LowBatteryPercent = 20;

    // Medidas em pixels lógicos (100%).
    private const int Gap = 6;
    private const int Padding96 = 14;
    private const int IconWidth = 23;
    private const int DeviceGap = 12;
    private const int VerticalInset = 5;
    private const int CornerRadius = 14;
    private const float OutlineWidth = 1.5f;
    private const string IconFamily = "Segoe Fluent Icons";
    private const string TextFamily = "Segoe UI Variable Text";
    private const int IconSize = 16;
    private const int TextSize = 13;

    private readonly DeviceMonitor _monitor;
    private readonly PanelWindow _panel;
    private readonly System.Windows.Forms.Timer _follow = new() { Interval = FollowIntervalMs };
    private readonly ToolTip _tip = new();
    private readonly WINEVENTPROC _onForeground;
    private readonly HWINEVENTHOOK _hook;
    private Size _paintedSize;
    private bool _isHovered;

    public TaskbarStrip(DeviceMonitor monitor, PanelWindow panel)
    {
        _monitor = monitor;
        _panel = panel;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Cursor = Cursors.Hand;
        Text = "Aparelhos conectados";
        AccessibleRole = AccessibleRole.PushButton;

        ContextMenuStrip = new ContextMenuStrip();
        ContextMenuStrip.Items.Add("Abrir", null, (_, _) => _panel.Open(Bounds));
        ContextMenuStrip.Items.Add("Sair", null, (_, _) => Application.Exit());

        _monitor.Changed += OnDevicesChanged;
        _follow.Tick += (_, _) => Follow();
        _follow.Start();

        // Clicar na barra a traz para a frente; o gancho devolve a caixa ao topo na hora, sem piscar.
        _onForeground = (_, _, _, _, _, _, _) => Follow();
        _hook = PInvoke.SetWinEventHook(
            PInvoke.EVENT_SYSTEM_FOREGROUND, PInvoke.EVENT_SYSTEM_FOREGROUND, HMODULE.Null, _onForeground, 0, 0,
            PInvoke.WINEVENT_OUTOFCONTEXT);

        Show();
        OnDevicesChanged(this, EventArgs.Empty);
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var parameters = base.CreateParams;
            parameters.ExStyle |= (int)(WINDOW_EX_STYLE.WS_EX_NOACTIVATE
                | WINDOW_EX_STYLE.WS_EX_TOOLWINDOW
                | WINDOW_EX_STYLE.WS_EX_TOPMOST
                | WINDOW_EX_STYLE.WS_EX_LAYERED);
            return parameters;
        }
    }

    protected override void OnMouseEnter(EventArgs e)
    {
        base.OnMouseEnter(e);
        SetHovered(true);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        SetHovered(false);
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button == MouseButtons.Left)
        {
            _panel.Toggle(Bounds);
        }
    }

    protected override void OnDpiChanged(DpiChangedEventArgs e)
    {
        base.OnDpiChanged(e);
        Follow();
        Render();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            PInvoke.UnhookWinEvent(_hook);
            _monitor.Changed -= OnDevicesChanged;
            _follow.Dispose();
            _tip.Dispose();
            ContextMenuStrip?.Dispose();
        }

        base.Dispose(disposing);
    }

    private void SetHovered(bool isHovered)
    {
        _isHovered = isHovered;
        Render();
    }

    private void OnDevicesChanged(object? sender, EventArgs e)
    {
        var description = _monitor.Connected.Count == 0
            ? "Nenhum aparelho conectado"
            : string.Join("\n", _monitor.Connected.Select(d => Describe(d) is { } percent ? $"{d.Name}: {percent}" : d.Name));
        AccessibleName = description;
        _tip.SetToolTip(this, description);
        Follow();
        Render();
    }

    private void Follow()
    {
        // Sem barra (Explorer reiniciando), a caixa espera visível onde estava.
        if (IsDisposed)
        {
            return;
        }

        var taskbar = Taskbar.Find();
        var flags = SET_WINDOW_POS_FLAGS.SWP_NOACTIVATE | SET_WINDOW_POS_FLAGS.SWP_SHOWWINDOW;
        if (taskbar is null)
        {
            PInvoke.SetWindowPos(
                (HWND)Handle, HWND.HWND_TOPMOST, 0, 0, 0, 0,
                flags | SET_WINDOW_POS_FLAGS.SWP_NOMOVE | SET_WINDOW_POS_FLAGS.SWP_NOSIZE);
            return;
        }

        var inset = Scale(VerticalInset);
        var size = new Size(ContentWidth(), taskbar.Bounds.Height - (2 * inset));
        var left = taskbar.TrayLeft - Scale(Gap) - size.Width;
        PInvoke.SetWindowPos(
            (HWND)Handle, HWND.HWND_TOPMOST,
            left, taskbar.Bounds.Top + inset, size.Width, size.Height, flags);

        if (size != _paintedSize)
        {
            Render();
        }
    }

    private int ContentWidth()
    {
        if (_monitor.Connected.Count == 0)
        {
            return Scale((2 * Padding96) + IconWidth);
        }

        using var font = CreateFont(TextFamily, TextSize, FontStyle.Bold);
        var devices = _monitor.Connected.Sum(d => Scale(IconWidth) + (Describe(d) is { } text ? Measure(text, font) : 0));
        return devices + (Scale(DeviceGap) * (_monitor.Connected.Count - 1)) + (2 * Scale(Padding96));
    }

    /// <summary>Janela com transparência por pixel: é o que permite cantos redondos sem serrilhado.</summary>
    private void Render()
    {
        if (IsDisposed || Width <= 0 || Height <= 0)
        {
            return;
        }

        using var bitmap = new Bitmap(Width, Height, PixelFormat.Format32bppPArgb);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            DrawBox(graphics);
            DrawDevices(graphics);
        }

        Present(bitmap);
        _paintedSize = bitmap.Size;
    }

    private void DrawBox(Graphics graphics)
    {
        var stroke = OutlineWidth * DeviceDpi / 96;
        var box = new RectangleF(stroke / 2, stroke / 2, Width - stroke, Height - stroke);
        var diameter = Math.Min(2 * Scale(CornerRadius), box.Height);

        using var path = new GraphicsPath();
        path.AddArc(box.Left, box.Top, diameter, diameter, 180, 90);
        path.AddArc(box.Right - diameter, box.Top, diameter, diameter, 270, 90);
        path.AddArc(box.Right - diameter, box.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(box.Left, box.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();

        using var fill = new SolidBrush(_isHovered ? Theme.Raised : Theme.Graphite);
        using var outline = new Pen(Theme.Orange, stroke);
        graphics.FillPath(fill, path);
        graphics.DrawPath(outline, path);
    }

    private void DrawDevices(Graphics graphics)
    {
        using var iconFont = CreateFont(IconFamily, IconSize, FontStyle.Regular);
        using var textFont = CreateFont(TextFamily, TextSize, FontStyle.Bold);
        var x = Scale(Padding96);

        if (_monitor.Connected.Count == 0)
        {
            Draw(graphics, ToGlyph(DeviceKind.Other), iconFont, Theme.Quiet, x);
            return;
        }

        foreach (var device in _monitor.Connected)
        {
            var isLow = device.BatteryPercent <= LowBatteryPercent;
            Draw(graphics, ToGlyph(device.Kind), iconFont, isLow ? Theme.Alert : Theme.Orange, x);
            x += Scale(IconWidth);
            if (Describe(device) is { } percent)
            {
                Draw(graphics, percent, textFont, isLow ? Theme.Alert : Theme.Ink, x);
                x += Measure(percent, textFont);
            }

            x += Scale(DeviceGap);
        }
    }

    private void Draw(Graphics graphics, string text, Font font, Color color, int x)
    {
        using var brush = new SolidBrush(color);
        using var format = new StringFormat(StringFormat.GenericTypographic) { LineAlignment = StringAlignment.Center };
        graphics.DrawString(text, font, brush, new RectangleF(x, 0, Width - x, Height), format);
    }

    private unsafe void Present(Bitmap bitmap)
    {
        var screen = PInvoke.GetDC(HWND.Null);
        var memory = PInvoke.CreateCompatibleDC(screen);
        var image = (HGDIOBJ)bitmap.GetHbitmap(Color.FromArgb(0));
        var previous = PInvoke.SelectObject(memory, image);
        try
        {
            var size = new SIZE(bitmap.Width, bitmap.Height);
            var origin = Point.Empty;
            var blend = new BLENDFUNCTION
            {
                BlendOp = (byte)PInvoke.AC_SRC_OVER,
                SourceConstantAlpha = byte.MaxValue,
                AlphaFormat = (byte)PInvoke.AC_SRC_ALPHA,
            };
            if (!PInvoke.UpdateLayeredWindow(
                (HWND)Handle, screen, null, &size, memory, &origin, (COLORREF)0, &blend,
                UPDATE_LAYERED_WINDOW_FLAGS.ULW_ALPHA))
            {
                Serilog.Log.Warning(new Win32Exception(), "A caixa da barra não foi desenhada");
            }
        }
        finally
        {
            _ = PInvoke.SelectObject(memory, previous);
            PInvoke.DeleteObject(image);
            PInvoke.DeleteDC(memory);
            _ = PInvoke.ReleaseDC(HWND.Null, screen);
        }
    }

    private Font CreateFont(string family, int size, FontStyle style) =>
        new(family, Scale(size), style, GraphicsUnit.Pixel);

    private int Scale(int logical) => LogicalToDeviceUnits(logical);

    private static int Measure(string text, Font font) =>
        TextRenderer.MeasureText(text, font, Size.Empty, TextFormatFlags.NoPadding).Width;

    private static string? Describe(WirelessDevice device) =>
        device.BatteryPercent?.ToString(CultureInfo.InvariantCulture) is { } percent ? $"{percent}%" : null;

    // Códigos da fonte Segoe Fluent Icons, que acompanha o Windows 11.
    private static string ToGlyph(DeviceKind kind) => kind switch
    {
        DeviceKind.Headphones => "",
        DeviceKind.Speaker => "",
        DeviceKind.Mouse => "",
        DeviceKind.Keyboard => "",
        DeviceKind.Gamepad => "",
        DeviceKind.Phone => "",
        _ => "",
    };
}
