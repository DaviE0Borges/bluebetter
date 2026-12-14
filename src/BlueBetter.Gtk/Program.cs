using System.Globalization;
using BlueBetter.Core;
using BlueBetter.Linux;
using Serilog;

namespace BlueBetter.Gtk;

internal static class Program
{
    public const string ApplicationId = "io.github.DaviE0Borges.BlueBetter";
    private const string BackgroundOption = "--background";
    private const string ToggleOption = "--toggle";
    private const string ToggleAction = "toggle";
    private const string InspectVariable = "BLUEBETTER_INSPECT";

    private static int Main(string[] args)
    {
        var folder = Path.Combine(
            Environment.GetFolderPath(
                Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.Create),
            "BlueBetter");
        Log.Logger = new LoggerConfiguration()
            .WriteTo.File(
                Path.Combine(folder, "logs", "app-.log"),
                formatProvider: CultureInfo.InvariantCulture,
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 7,
                shared: true)
            .CreateLogger();

        try
        {
            LayerShell.EnsurePreloaded(args);
            return Run(folder, isBackground: args.Contains(BackgroundOption), isToggle: args.Contains(ToggleOption));
        }
        catch (Exception exception)
        {
            Log.Fatal(exception, "Unhandled error");
            Console.Error.WriteLine($"BlueBetter ran into an error: {exception.Message}");
            Console.Error.WriteLine($"Details are in {Path.Combine(folder, "logs")}");
            return 1;
        }
        finally
        {
            Log.CloseAndFlush();
        }
    }

    private static int Run(string folder, bool isBackground, bool isToggle)
    {
        WebKit.Module.Initialize();

        // One failed event must not take the app down; by default an exception in a callback ends the process.
        GLib.UnhandledException.SetHandler(exception => Log.Error(exception, "A desktop event failed"));
        var application = global::Gtk.Application.New(ApplicationId, Gio.ApplicationFlags.DefaultFlags);
        application.Register(null);
        if (application.GetIsRemote() && isBackground)
        {
            return 0;
        }

        // For a keyboard shortcut: BlueBetter is already running, and the panel opens or closes.
        if (application.GetIsRemote() && isToggle)
        {
            application.ActivateAction(ToggleAction, null);
            application.GetDbusConnection()?.FlushSync(null);
            return 0;
        }

        App? app = null;
        var toggle = Gio.SimpleAction.New(ToggleAction, null);
        toggle.OnActivate += (_, _) => app?.Toggle();
        application.AddAction(toggle);
        Exception? failure = null;
        application.OnActivate += (_, _) =>
        {
            try
            {
                // Activated again: the user opened BlueBetter while it was already running.
                if (app is not null)
                {
                    app.Open();
                    return;
                }

                app = new App(application, folder);
                if (!isBackground)
                {
                    app.Open();
                }
            }
            catch (Exception exception)
            {
                // Must not cross into native code; rethrown once the main loop is over.
                failure = exception;
                application.Quit();
            }
        };

        var code = application.RunWithSynchronizationContext(null);
        app?.Dispose();
        return failure is null ? code : throw failure;
    }

    private sealed class App : IDisposable
    {
        private readonly Bluez _bluez;
        private readonly LinuxAudio _audio;
        private readonly LinuxPairing _pairing;
        private readonly DeviceControl _control;
        private readonly DeviceMonitor _monitor;
        private readonly PreferencesStore _preferences;
        private readonly DeviceSettingsStore _deviceSettings;
        private readonly SwitchOnConnect _switcher;
        private readonly LinuxNotifier _notifier;
        private readonly LowBatteryAlerts _alerts;
        private readonly PanelWindow _panel;
        private readonly StatusIcon? _icon;
        private readonly SynchronizationContext _ui;

        public App(global::Gtk.Application application, string folder)
        {
            _ui = SynchronizationContext.Current ?? throw new InvalidOperationException("There is no GTK context.");
            Action<Exception?, string> warn = (exception, problem) => Log.Warning(exception, "{Problem}", problem);
            Action<Exception?, string> fail = (exception, problem) => Log.Error(exception, "{Problem}", problem);

            // Off the GTK thread: waiting here for something that resumes here would never end.
            _bluez = Task.Run(() => Bluez.ConnectAsync(warn)).GetAwaiter().GetResult();
            _audio = new LinuxAudio(warn);
            _deviceSettings = new DeviceSettingsStore(Path.Combine(folder, "devices.json"), warn);
            var wireless = new NamedWireless(new LinuxWireless(_bluez, _audio, warn), _deviceSettings);
            _pairing = new LinuxPairing(_bluez, warn);
            _preferences = new PreferencesStore(Path.Combine(folder, "preferences.json"), CreateStartup(), warn);
            _control = new DeviceControl(_audio, wireless, _pairing, TimeProvider.System);
            _monitor = new DeviceMonitor(wireless, TimeProvider.System, fail);
            _switcher = new SwitchOnConnect(_audio, wireless, _control, _deviceSettings, TimeProvider.System, fail);
            // A desktop without a notification service is a limit of the desktop, like one without a tray, not a failure.
            _notifier = new LinuxNotifier(ApplicationId, warn);
            _alerts = new LowBatteryAlerts(() => _preferences.Current, _notifier, fail);
            var bridge = new Bridge(
                _audio, wireless, _pairing, _control, _preferences, _deviceSettings,
                new PlatformInfo("Linux", _audio.Usages, HasTaskbarStrip: false),
                (exception, request) => Log.Error(exception, "{Request} failed", request.GetType().Name));

            _panel = new PanelWindow(
                application, bridge, new PanelFiles(Path.Combine(AppContext.BaseDirectory, "ui")), _ui, _preferences.Current,
                isInspectable: Environment.GetEnvironmentVariable(InspectVariable) == "1");
            _icon = StartIcon(warn);
            Connect(application);
            application.Hold();
            _monitor.Refresh();
            Log.Information("Started");
        }

        public void Open() => _panel.Open();

        public void Toggle() => _panel.Toggle();

        public void Dispose()
        {
            _icon?.Dispose();
            _panel.Dispose();
            _monitor.Dispose();
            _switcher.Dispose();
            _notifier.Dispose();
            _control.Dispose();
            _pairing.Dispose();
            _audio.Dispose();
            _bluez.Dispose();
            Log.Information("Stopped");
        }

        private static LinuxStartup CreateStartup() => new(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify),
            Environment.ProcessPath ?? "bluebetter");

        private StatusIcon? StartIcon(Action<Exception?, string> warn)
        {
            try
            {
                var content = StatusDrawing.Create(_monitor.Connected, _preferences.Current);
                return Task.Run(() => StatusIcon.StartAsync(content, warn)).GetAwaiter().GetResult();
            }
            catch (Exception exception)
            {
                // The panel works without a tray icon, so this must not stop the app.
                Log.Error(exception, "The tray icon did not start");
                return null;
            }
        }

        private void Connect(global::Gtk.Application application)
        {
            _pairing.DiscoveryChanged += (_, _) => _panel.Send(new DiscoveryChanged(_pairing.Discovery));
            _pairing.Prompted += (_, prompt) => _panel.Send(new PairingPrompted(prompt));
            _panel.Hidden += (_, _) => Task.Run(_pairing.StopDiscovery);
            _panel.ConnectionChanged += (_, _) => _monitor.Refresh();

            // Without a tray there would be nothing on screen to bring the panel back. And where panels are
            // pinned, focus often follows the mouse: moving it away would be enough to close the panel.
            _panel.FocusLost += (_, _) =>
            {
                if (!_panel.IsPinned && _icon is { IsShown: true } && _panel.IsVisible)
                {
                    _panel.Hide();
                }
            };
            _preferences.Changed += (_, _) => OnUi(() =>
            {
                _panel.Apply(_preferences.Current);
                Redraw();
            });
            _monitor.Changed += (_, _) =>
            {
                _panel.Send(new DevicesChanged());
                OnUi(Redraw);
                _alerts.Check(_monitor.Connected);
                _ = _switcher.UpdateAsync(_monitor.Connected);
            };
            _deviceSettings.Changed += (_, _) =>
            {
                _panel.Send(new DevicesChanged());
                _monitor.Refresh();
            };
            _bluez.Changed += (_, _) => _monitor.Refresh();
            _audio.Changed += (_, _) =>
            {
                _panel.Send(new DevicesChanged());
                _ = _switcher.AudioChangedAsync();
            };
            if (_icon is not null)
            {
                _icon.Activated += (_, _) => OnUi(_panel.Toggle);
                _icon.ExitRequested += (_, _) => OnUi(application.Quit);
            }
        }

        private void Redraw() => _icon?.Show(StatusDrawing.Create(_monitor.Connected, _preferences.Current));

        private void OnUi(Action action) => _ui.Post(_ => action(), null);
    }
}
