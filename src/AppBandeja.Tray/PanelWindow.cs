using System.Text.Json;
using AppBandeja.Core;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;
using Serilog;

namespace AppBandeja.Tray;

/// <summary>Janela sem borda junto à bandeja; some quando perde o foco.</summary>
internal sealed class PanelWindow : Form
{
    // .example é reservado: nunca aponta para um site real.
    private const string Origin = "https://painel.example";
    private static readonly Size PanelSize = new(400, 580);
    private const int Margin96 = 12;
    private static readonly TimeSpan ReopenGuard = TimeSpan.FromMilliseconds(250);

    private readonly Bridge _bridge;
    private readonly string _webViewFolder;
    private readonly WebView2 _view = new() { Dock = DockStyle.Fill };
    private readonly CancellationTokenSource _closing = new();
    private long _hiddenAt;
    private bool _isReady;

    public PanelWindow(Bridge bridge, string webViewFolder)
    {
        _bridge = bridge;
        _webViewFolder = webViewFolder;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        TopMost = true;
        BackColor = Color.FromArgb(0x17, 0x36, 0x3D);
        Text = "Dispositivos";
        Controls.Add(_view);

        // Cria o handle já, para receber avisos e carregar o painel antes do primeiro clique.
        _ = Handle;
        BeginInvoke(async () => await StartViewAsync());
    }

    public void Toggle()
    {
        // Clicar no ícone tira o foco e esconde a janela antes deste evento; sem isto ela reabriria.
        var justHidden = Environment.TickCount64 - _hiddenAt < ReopenGuard.TotalMilliseconds;
        if (!Visible && !justHidden)
        {
            Open();
        }
    }

    public void Open()
    {
        var area = Screen.PrimaryScreen!.WorkingArea;
        var gap = LogicalToDeviceUnits(Margin96);
        var size = LogicalToDeviceUnits(PanelSize);
        size.Height = Math.Min(size.Height, area.Height - (2 * gap));
        Bounds = new Rectangle(area.Right - size.Width - gap, area.Bottom - size.Height - gap, size.Width, size.Height);
        Show();
        Activate();
        _view.Focus();
        NotifyChanged();
    }

    /// <summary>Pode ser chamado de qualquer thread.</summary>
    public void NotifyChanged()
    {
        if (IsHandleCreated && !IsDisposed)
        {
            BeginInvoke(() => Post(new DevicesChanged()));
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
            _view.Dispose();
        }

        base.Dispose(disposing);
    }

    private void HidePanel()
    {
        _hiddenAt = Environment.TickCount64;
        Hide();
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
            Log.Error("Painel falhou: {Kind}", e.ProcessFailedKind);
            if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited)
            {
                core.Reload();
            }
        };
        core.WebMessageReceived += async (_, e) => await AnswerAsync(e);
        core.NavigationCompleted += (_, e) =>
        {
            // Navegação externa bloqueada também cai aqui como falha, mas o painel segue no ar.
            _isReady |= e.IsSuccess;
            Log.Information("Painel carregado: {Success}", e.IsSuccess);
        };
        core.Navigate($"{Origin}/index.html");
    }

    private async Task AnswerAsync(CoreWebView2WebMessageReceivedEventArgs e)
    {
        if (!IsOwnPage(e.Source))
        {
            Log.Warning("Mensagem recusada de origem desconhecida");
            return;
        }

        try
        {
            var request = BridgeJson.ReadRequest(e.TryGetWebMessageAsString());
            var closing = _closing.Token;

            // Fora da thread da janela: ler Bluetooth e esperar a conexão não pode travar o painel.
            Post(await Task.Run(() => _bridge.HandleAsync(request, closing), closing));
            if (request is SetConnected)
            {
                NotifyChanged();
            }
        }
        catch (OperationCanceledException)
        {
            Log.Information("Pedido cancelado: o aplicativo está fechando");
        }
        catch (Exception exception) when (exception is JsonException or NotSupportedException or ArgumentException)
        {
            Log.Error(exception, "Pedido inválido do painel");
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
