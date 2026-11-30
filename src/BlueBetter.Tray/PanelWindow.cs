using System.Text.Json;
using BlueBetter.Core;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Serilog;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Dwm;

namespace BlueBetter.Tray;

/// <summary>Panel that rises above the taskbar strip; hides when it loses focus.</summary>
internal sealed class PanelWindow : Form
{
    // .example is reserved: it never points to a real site.
    private const string Origin = "https://panel.example";
    private static readonly Size PanelSize = new(420, 700);
    private const int Margin96 = 12;

    private const int RiseDistance = 28;
    private const int RiseMs = 160;
    private const int FrameMs = 10;
    private static readonly TimeSpan ReopenGuard = TimeSpan.FromMilliseconds(250);

    private readonly Bridge _bridge;
    private readonly string _webViewFolder;
    private readonly WebView2 _view = new() { Dock = DockStyle.Fill };
    private readonly CancellationTokenSource _closing = new();
    private readonly System.Windows.Forms.Timer _rise = new() { Interval = FrameMs };
    private long _hiddenAt;
    private long _riseStartedAt;
    private int _restingTop;
    private int _cornerRadius;
    private bool _isReady;

    public PanelWindow(Bridge bridge, string webViewFolder, Preferences preferences)
    {
        _bridge = bridge;
        _webViewFolder = webViewFolder;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        Text = "BlueBetter";
        Controls.Add(_view);

        // Creates the handle now, to receive notifications and load the panel before the first click.
        UseOwnCorners();
        Apply(preferences);
        _rise.Tick += (_, _) => Rise();
        BeginInvoke(async () => await StartViewAsync());
    }

    /// <summary>A device was connected or disconnected from the panel.</summary>
    public event EventHandler? ConnectionChanged;

    /// <summary>The panel is hidden: nothing that only serves it should keep running.</summary>
    public event EventHandler? Hidden;

    public void Apply(Preferences preferences)
    {
        _cornerRadius = preferences.CornerRadius;
        BackColor = Theme.From(preferences).Chassis;
        _view.DefaultBackgroundColor = BackColor;
        CutCorners();
    }

    public void Toggle(Rectangle anchor)
    {
        if (Visible)
        {
            HidePanel();
            return;
        }

        // If the click took focus from the panel, it has just been hidden; without this it would reopen.
        if (Environment.TickCount64 - _hiddenAt >= ReopenGuard.TotalMilliseconds)
        {
            Open(anchor);
        }
    }

    public void Open(Rectangle anchor)
    {
        var area = Screen.FromRectangle(anchor).WorkingArea;
        var gap = LogicalToDeviceUnits(Margin96);
        var size = LogicalToDeviceUnits(PanelSize);
        size.Height = Math.Min(size.Height, area.Height - (2 * gap));

        var left = Math.Clamp(anchor.Right - size.Width, area.Left + gap, area.Right - size.Width - gap);
        _restingTop = area.Bottom - size.Height - gap;
        var isAnimated = SystemInformation.IsMenuAnimationEnabled;
        Bounds = new Rectangle(
            left, _restingTop + (isAnimated ? LogicalToDeviceUnits(RiseDistance) : 0), size.Width, size.Height);
        Show();
        Activate();
        _view.Focus();

        // The WebView focuses the first button, Disconnect: a stray Space would drop the device.
        BeginInvoke(() => _view.CoreWebView2?.ExecuteScriptAsync("document.activeElement?.blur()"));
        NotifyChanged();

        _riseStartedAt = Environment.TickCount64;
        _rise.Enabled = isAnimated;
    }

    /// <summary>Can be called from any thread.</summary>
    public void NotifyChanged()
    {
        if (IsHandleCreated && !IsDisposed)
        {
            BeginInvoke(() => Post(new DevicesChanged()));
        }
    }

    /// <summary>Can be called from any thread.</summary>
    public void Send(BridgeMessage message)
    {
        if (IsHandleCreated && !IsDisposed)
        {
            BeginInvoke(() => Post(message));
        }
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (IsHandleCreated)
        {
            CutCorners();
        }
    }

    private void CutCorners()
    {
        var diameter = LogicalToDeviceUnits(2 * _cornerRadius);
        var outline = PInvoke.CreateRoundRectRgn(0, 0, Width + 1, Height + 1, diameter, diameter);
        try
        {
            var previous = Region;
            Region = Region.FromHrgn(outline);
            previous?.Dispose();
        }
        finally
        {
            PInvoke.DeleteObject(outline);
        }
    }

    protected override void OnDeactivate(EventArgs e)
    {
        base.OnDeactivate(e);
        HidePanel();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            HidePanel();
        }

        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _closing.Cancel();
            _closing.Dispose();
            _rise.Dispose();
            _view.Dispose();
        }

        base.Dispose(disposing);
    }

    /// <summary>Windows 11 rounding stops at 8 px; turned off so this window's own clipping applies.</summary>
    private unsafe void UseOwnCorners()
    {
        var corner = DWM_WINDOW_CORNER_PREFERENCE.DWMWCP_DONOTROUND;
        _ = PInvoke.DwmSetWindowAttribute(
            (HWND)Handle, DWMWINDOWATTRIBUTE.DWMWA_WINDOW_CORNER_PREFERENCE, &corner, sizeof(DWM_WINDOW_CORNER_PREFERENCE));
    }

    private void Rise()
    {
        var progress = Math.Min(1.0, (Environment.TickCount64 - _riseStartedAt) / (double)RiseMs);
        var remaining = Math.Pow(1 - progress, 3);
        Top = _restingTop + (int)(LogicalToDeviceUnits(RiseDistance) * remaining);
        _rise.Enabled = progress < 1;
    }

    private void HidePanel()
    {
        _rise.Stop();
        _hiddenAt = Environment.TickCount64;
        Hide();
        Hidden?.Invoke(this, EventArgs.Empty);
    }

    private async Task StartViewAsync()
    {
        var environment = await CoreWebView2Environment.CreateAsync(null, _webViewFolder);
        await _view.EnsureCoreWebView2Async(environment);
        var core = _view.CoreWebView2;

        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
#if !DEBUG
        core.Settings.AreDevToolsEnabled = false;
#endif
        core.SetVirtualHostNameToFolderMapping(
            new Uri(Origin).Host, Path.Combine(AppContext.BaseDirectory, "ui"), CoreWebView2HostResourceAccessKind.Deny);
        core.NavigationStarting += (_, e) => e.Cancel = !IsOwnPage(e.Uri);
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.ProcessFailed += (_, e) =>
        {
            Log.Error("Panel failed: {Kind}", e.ProcessFailedKind);
            if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited)
            {
                core.Reload();
            }
        };
        core.WebMessageReceived += async (_, e) => await AnswerAsync(e);
        core.NavigationCompleted += (_, e) =>
        {
            // A blocked external navigation also lands here as a failure, but the panel is still up.
            _isReady |= e.IsSuccess;
            Log.Information("Panel loaded: {Success}", e.IsSuccess);
        };
        core.Navigate($"{Origin}/index.html");
    }

    private async Task AnswerAsync(CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!IsOwnPage(e.Source))
        {
            Log.Warning("Rejected a message from an unknown origin");
            return;
        }

        try
        {
            var request = BridgeJson.ReadRequest(e.TryGetWebMessageAsString());
            var closing = _closing.Token;

            // Off the window thread: reading Bluetooth and waiting for a connection must not freeze the panel.
            Post(await Task.Run(() => _bridge.HandleAsync(request, closing), closing));
            if (request is SetConnected or Pair or Unpair)
            {
                NotifyChanged();
                ConnectionChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (OperationCanceledException)
        {
            Log.Information("Request canceled: the app is closing");
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException or ArgumentException)
        {
            Log.Error(exception, "Invalid request from the panel");
        }
    }

    private void Post(BridgeMessage message)
    {
        if (!IsDisposed && (_isReady || message is not DevicesChanged))
        {
            _view.CoreWebView2?.PostWebMessageAsJson(BridgeJson.Write(message));
        }
    }

    private static bool IsOwnPage(string uri) =>
        Uri.TryCreate(uri, UriKind.Absolute, out var parsed)
        && parsed.GetLeftPart(UriPartial.Authority) == Origin;
}
