using System.Text.Json;
using BlueBetter.Core;
using BlueBetter.Linux;
using Serilog;

namespace BlueBetter.Gtk;

/// <summary>The panel, pinned to the corner of the screen where the compositor allows it. Use on the GTK thread.</summary>
internal sealed class PanelWindow : IDisposable
{
    private const string Scheme = "bluebetter";
    private const string Origin = $"{Scheme}://panel";
    private const string Handler = "bluebetter";
    private const int Width = 420;
    private const int Height = 700;
    private const uint EscapeKey = 0xff1b;
    private const uint CssPriority = 600;

    // Not empty: the binding crashes on empty content.
    private static readonly byte[] NotFound = "Not found"u8.ToArray();

    private readonly Bridge _bridge;
    private readonly PanelFiles _files;
    private readonly SynchronizationContext _ui;
    private readonly global::Gtk.Window _window = global::Gtk.Window.New();
    private readonly WebKit.WebView _view = WebKit.WebView.New();
    private readonly global::Gtk.CssProvider _css = global::Gtk.CssProvider.New();
    private readonly CancellationTokenSource _closing = new();
    private readonly bool _isInspectable;

    public PanelWindow(
        global::Gtk.Application application, Bridge bridge, PanelFiles files, SynchronizationContext ui,
        Preferences preferences, bool isInspectable)
    {
        _bridge = bridge;
        _files = files;
        _ui = ui;
        _isInspectable = isInspectable;

        _window.SetTitle("BlueBetter");
        _window.SetIconName(Program.ApplicationId);
        _window.SetDefaultSize(Width, Height);
        _window.SetResizable(false);
        _window.SetDecorated(false);
        _window.SetHideOnClose(true);
        _window.AddCssClass("bluebetter");
        _view.AddCssClass("panel");
        _view.SetOverflow(global::Gtk.Overflow.Hidden);
        _window.SetChild(_view);
        application.AddWindow(_window);
        IsPinned = LayerShell.TryPin(_window);
        Log.Information("Panel pinned to the corner: {IsPinned}", IsPinned);
        global::Gtk.StyleContext.AddProviderForDisplay(_window.GetDisplay(), _css, CssPriority);
        Apply(preferences);

        var keys = global::Gtk.EventControllerKey.New();
        keys.SetPropagationPhase(global::Gtk.PropagationPhase.Capture);
        keys.OnKeyPressed += (_, e) =>
        {
            if (e.Keyval == EscapeKey)
            {
                Hide();
            }

            return e.Keyval == EscapeKey;
        };
        _window.AddController(keys);
        _window.OnCloseRequest += (_, _) =>
        {
            Hide();
            return true;
        };
        _window.OnNotify += (_, e) =>
        {
            if (e.Pspec.GetName() == "is-active" && !_window.IsActive)
            {
                FocusLost?.Invoke(this, EventArgs.Empty);
            }
        };

        StartView();
    }

    /// <summary>A device was connected or disconnected from the panel.</summary>
    public event EventHandler? ConnectionChanged;

    /// <summary>The panel is hidden: nothing that only serves it should keep running.</summary>
    public event EventHandler? Hidden;

    public event EventHandler? FocusLost;

    public bool IsPinned { get; }

    public bool IsVisible => _window.GetVisible();

    public void Apply(Preferences preferences) =>
        _css.LoadFromString($$"""
            window.bluebetter { background: transparent; box-shadow: none; }
            .panel { border-radius: {{preferences.CornerRadius}}px; background: {{ThemeColors.From(preferences, false).Chassis}}; }
            """);

    public void Toggle()
    {
        if (IsVisible)
        {
            Hide();
            return;
        }

        Open();
    }

    public void Open()
    {
        _window.Present();

        // The first button is Disconnect: a stray Space must not drop the device.
        Run("document.activeElement?.blur()");
        Post(new DevicesChanged());
    }

    public void Hide()
    {
        _window.SetVisible(false);
        Hidden?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Can be called from any thread.</summary>
    public void Send(BridgeMessage message) => _ui.Post(_ => Post(message), null);

    public void Dispose() => _closing.Cancel();

    private void StartView()
    {
        var settings = _view.GetSettings();
        settings.EnableDeveloperExtras = _isInspectable;
        settings.EnableBackForwardNavigationGestures = false;
        settings.EnableMedia = false;
        settings.EnableWebgl = false;
        settings.EnableWebrtc = false;

        var context = _view.WebContext ?? throw new InvalidOperationException("WebKit has no context.");
        context.GetSecurityManager().RegisterUriSchemeAsSecure(Scheme);
        context.GetSecurityManager().RegisterUriSchemeAsCorsEnabled(Scheme);
        context.RegisterUriScheme(Scheme, Serve);

        _view.OnDecidePolicy += (_, e) => Decide(e.Decision, e.DecisionType);
        _view.OnContextMenu += (_, _) => !_isInspectable;
        _view.OnWebProcessTerminated += (_, e) =>
        {
            Log.Error("Panel failed: {Reason}", e.Reason);
            _view.LoadUri($"{Origin}/index.html");
        };
        _view.OnLoadChanged += (_, e) =>
        {
            if (e.LoadEvent == WebKit.LoadEvent.Finished)
            {
                Log.Information("Panel loaded: {Uri}", _view.Uri);
            }
        };

        var content = _view.GetUserContentManager();
        content.OnScriptMessageReceived += async (_, e) => await AnswerAsync(e.Value.ToString());
        content.RegisterScriptMessageHandler(Handler, null);
        _view.LoadUri($"{Origin}/index.html");
    }

    private void Serve(WebKit.URISchemeRequest request)
    {
        if (request.GetUri() is { } uri && IsOwnPage(uri) && _files.Read(request.GetPath() ?? "") is var (bytes, contentType))
        {
            using var stream = Gio.MemoryInputStream.NewFromBytes(GLib.Bytes.New(bytes));
            request.Finish(stream, bytes.Length, contentType);
            return;
        }

        Log.Warning("Refused to serve {Uri}", request.GetUri());
        using var body = Gio.MemoryInputStream.NewFromBytes(GLib.Bytes.New(NotFound));
        var response = WebKit.URISchemeResponse.New(body, NotFound.Length);
        response.SetStatus(404, "Not Found");
        request.FinishWithResponse(response);
    }

    private static bool Decide(WebKit.PolicyDecision decision, WebKit.PolicyDecisionType type)
    {
        if (type == WebKit.PolicyDecisionType.Response)
        {
            return false;
        }

        var uri = decision is WebKit.NavigationPolicyDecision navigation
            ? navigation.GetNavigationAction().GetRequest().GetUri()
            : null;
        if (type == WebKit.PolicyDecisionType.NavigationAction && uri is not null && IsOwnPage(uri))
        {
            decision.Use();
            return true;
        }

        Log.Warning("Blocked navigation to {Uri}", uri);
        decision.Ignore();
        return true;
    }

    private async Task AnswerAsync(string json)
    {
        if (_view.Uri is not { } uri || !IsOwnPage(uri))
        {
            Log.Warning("Rejected a message from an unknown origin");
            return;
        }

        try
        {
            var request = BridgeJson.ReadRequest(json);
            var closing = _closing.Token;

            // Off the GTK thread: reading Bluetooth and waiting for a connection must not freeze the panel.
            Post(await Task.Run(() => _bridge.HandleAsync(request, closing), closing));
            if (request is SetConnected or Pair or Unpair)
            {
                Post(new DevicesChanged());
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

    private void Post(BridgeMessage message) => Run($"window.receiveFromApp?.({BridgeJson.Write(message)})");

    private async void Run(string script)
    {
        try
        {
            await _view.EvaluateJavascriptAsync($"{script}; null");
        }
        catch (Exception exception)
        {
            // async void: an exception here would take the app down.
            Log.Warning(exception, "The panel did not take a message");
        }
    }

    private static bool IsOwnPage(string uri) => uri.StartsWith($"{Origin}/", StringComparison.Ordinal);
}
