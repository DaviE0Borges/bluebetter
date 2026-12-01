using System.ComponentModel;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using BlueBetter.Core;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Gdi;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.WindowsAndMessaging;

namespace BlueBetter.Tray;

/// <summary>
/// Strip over the taskbar with the connected devices and each one's battery level.
/// It sits on top of the taskbar instead of inside it: Windows 11 no longer accepts third-party bands,
/// and attaching to the Explorer window could hang it along with this app.
/// </summary>
internal sealed class TaskbarStrip : Form
{
    private const int FollowIntervalMs = 400;

    // Sizes in logical pixels (100%).
    private const int Gap = 6;
    private const int Padding96 = 14;
    private const int IconWidth = 23;
    private const int DeviceGap = 12;
    private const int VerticalInset = 5;
    private const int BatteryWidth = 20;
    private const int BatteryHeight = 10;
    private const int BatteryTip = 2;
    private const int TextGap = 5;

    // The strip is smaller than the panel: it rounds in the same proportion.
    private const double CornerRatio = 14.0 / 22;
    private const float OutlineWidth = 1.5f;
    private const string IconFamily = "Segoe Fluent Icons";
    private const string TextFamily = "Segoe UI Variable Text";
    private const int IconSize = 16;
    private const int TextSize = 13;

    private readonly DeviceMonitor _monitor;
    private readonly PanelWindow _panel;
    private Preferences _preferences;
    private Theme _theme;
    private readonly System.Windows.Forms.Timer _follow = new() { Interval = FollowIntervalMs };
    private readonly ToolTip _tip = new();
    private readonly WINEVENTPROC _onForeground;
    private readonly HWINEVENTHOOK _hook;
    private Size _paintedSize;
    private bool _isHovered;

    public TaskbarStrip(DeviceMonitor monitor, PanelWindow panel, Preferences preferences)
    {
        _monitor = monitor;
        _panel = panel;
        _preferences = preferences;
        _theme = Theme.From(preferences);
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Cursor = Cursors.Hand;
        Text = "Connected devices";
        AccessibleRole = AccessibleRole.PushButton;

        ContextMenuStrip = new ContextMenuStrip();
        ContextMenuStrip.Items.Add("Open", null, (_, _) => _panel.Open(Bounds));
        ContextMenuStrip.Items.Add("Exit", null, (_, _) => Application.Exit());

        _monitor.Changed += OnDevicesChanged;
        _follow.Tick += (_, _) => Follow();
        _follow.Start();

        // Clicking the taskbar brings it forward; the hook puts the strip back on top at once, with no flicker.
        _onForeground = (_, _, _, _, _, _, _) => Follow();
        _hook = PInvoke.SetWinEventHook(
            PInvoke.EVENT_SYSTEM_FOREGROUND, PInvoke.EVENT_SYSTEM_FOREGROUND, HMODULE.Null, _onForeground, 0, 0,
            PInvoke.WINEVENT_OUTOFCONTEXT);

        Show();
        OnDevicesChanged(this, EventArgs.Empty);
    }

    public void Apply(Preferences preferences)
    {
        _preferences = preferences;
        _theme = Theme.From(preferences);
        Follow();
        Render();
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
        // The monitor reads off the window thread.
        if (InvokeRequired)
        {
            BeginInvoke(() => OnDevicesChanged(sender, e));
            return;
        }

        var description = _monitor.Connected.Count == 0
            ? "No device connected"
            : string.Join("\n", _monitor.Connected.Select(d => Describe(d) is { } percent ? $"{d.Name}: {percent}" : d.Name));
        AccessibleName = description;
        _tip.SetToolTip(this, description);
        Follow();
        Render();
    }

    private void Follow()
    {
        // With no taskbar (Explorer restarting), the strip waits, visible, where it was.
        if (IsDisposed)
        {
            return;
        }

        if (_preferences.HideInFullScreen && Taskbar.IsCoveredByFullScreen())
        {
            Hide();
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
        var devices = _monitor.Connected.Sum(d => DeviceWidth(d, font));
        return devices + (Scale(DeviceGap) * (_monitor.Connected.Count - 1)) + (2 * Scale(Padding96));
    }

    private int DeviceWidth(WirelessDevice device, Font font)
    {
        var width = Scale(IconWidth);
        if (Describe(device) is not { } percent)
        {
            return width;
        }

        width += Scale(BatteryWidth + BatteryTip);
        return _preferences.ShowPercent ? width + Scale(TextGap) + Measure(percent, font) : width;
    }

    /// <summary>Per-pixel transparent window: that is what allows smooth rounded corners.</summary>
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
        var diameter = Math.Clamp(2 * Scale((int)Math.Round(_preferences.CornerRadius * CornerRatio)), 1, box.Height);

        using var path = RoundedPath(box, diameter);
        using var fill = new SolidBrush(_isHovered ? _theme.Raised : _theme.Chassis);
        using var outline = new Pen(_theme.Accent, stroke);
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
            Draw(graphics, ToGlyph(DeviceKind.Other), iconFont, _theme.Quiet, x);
            return;
        }

        foreach (var device in _monitor.Connected)
        {
            Draw(graphics, ToGlyph(device.Kind), iconFont, _theme.Accent, x);
            if (device.BatteryPercent is { } percent && Describe(device) is { } text)
            {
                var level = _theme.ForBattery(percent, _preferences.LowBatteryPercent);
                var batteryLeft = x + Scale(IconWidth);
                DrawBattery(graphics, percent, level, batteryLeft);
                if (_preferences.ShowPercent)
                {
                    var isLow = percent < _preferences.LowBatteryPercent;
                    Draw(graphics, text, textFont, isLow ? level : _theme.Ink,
                        batteryLeft + Scale(BatteryWidth + BatteryTip + TextGap));
                }
            }

            x += DeviceWidth(device, textFont) + Scale(DeviceGap);
        }
    }

    private void DrawBattery(Graphics graphics, int percent, Color level, int left)
    {
        var stroke = OutlineWidth * DeviceDpi / 96;
        var top = (Height - Scale(BatteryHeight)) / 2f;
        var body = new RectangleF(left + (stroke / 2), top, Scale(BatteryWidth) - stroke, Scale(BatteryHeight));
        using var pen = new Pen(level, stroke);
        using var brush = new SolidBrush(level);
        using var outline = RoundedPath(body, Scale(5));
        graphics.DrawPath(pen, outline);
        graphics.FillRectangle(
            brush, left + Scale(BatteryWidth), top + (body.Height * 0.3f), Scale(BatteryTip), body.Height * 0.4f);

        // Minimum visible charge: a battery at 1% must not look empty.
        var inside = RectangleF.Inflate(body, -stroke * 1.4f, -stroke * 1.4f);
        inside.Width = Math.Max(stroke, inside.Width * percent / 100f);
        graphics.FillRectangle(brush, inside);
    }

    private static GraphicsPath RoundedPath(RectangleF box, float diameter)
    {
        var path = new GraphicsPath();
        path.AddArc(box.Left, box.Top, diameter, diameter, 180, 90);
        path.AddArc(box.Right - diameter, box.Top, diameter, diameter, 270, 90);
        path.AddArc(box.Right - diameter, box.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(box.Left, box.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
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
                Serilog.Log.Warning(new Win32Exception(), "The taskbar strip was not drawn");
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

    // Glyphs from Segoe Fluent Icons, which ships with Windows 11.
    private static string ToGlyph(DeviceKind kind) => kind switch
    {
        DeviceKind.Headphones => "",
        DeviceKind.Speaker => "",
        DeviceKind.Mouse => "",
        DeviceKind.Keyboard => "",
        DeviceKind.Gamepad => "",
        DeviceKind.Phone => "",
        _ => "\uE772",
    };
}
