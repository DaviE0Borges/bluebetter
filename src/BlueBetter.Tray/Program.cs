using System.Globalization;
using BlueBetter.Core;
using BlueBetter.Windows;
using Microsoft.Win32;
using Serilog;
using Velopack;

namespace BlueBetter.Tray;

internal static class Program
{
    private const string AppName = "BlueBetter";

    [STAThread]
    private static void Main()
    {
        // Must come first: install, update and uninstall run this program and exit here.
        // Updates wait for the user's click, so a downloaded one is not applied on its own when the app opens.
        VelopackApp.Build().SetAutoApplyOnStartup(false).OnBeforeUninstallFastCallback(_ => ForgetSystemEntries()).Run();

        using var onlyInstance = new Mutex(initiallyOwned: true, $@"Local\{AppName}", out var isFirst);
        if (!isFirst)
        {
            return;
        }

        var folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName);
        Log.Logger = new LoggerConfiguration()
            .WriteTo.File(
                Path.Combine(folder, "logs", "app-.log"),
                formatProvider: CultureInfo.InvariantCulture,
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 7)
            .CreateLogger();

        try
        {
            ApplicationConfiguration.Initialize();
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += (_, e) => ReportFatal(e.Exception);
            Run(folder);
        }
        catch (Exception exception)
        {
            ReportFatal(exception);
        }
        finally
        {
            Log.CloseAndFlush();
        }
    }

    private static void Run(string folder)
    {
        var settings = WindowsSettings.Load();
        using var audio = new WindowsAudio(settings);
        Action<Exception?, string> warn = (exception, problem) => Log.Warning(exception, "{Problem}", problem);
        Action<Exception?, string> fail = (exception, problem) => Log.Error(exception, "{Problem}", problem);
        var deviceSettings = new DeviceSettingsStore(Path.Combine(folder, "devices.json"), warn);
        var wireless = new NamedWireless(new WindowsWireless(settings, warn), deviceSettings);
        using var pairing = new WindowsPairing(warn);
        var preferences = new PreferencesStore(
            Path.Combine(folder, "preferences.json"), CreateStartup(), warn);
        using var control = new DeviceControl(audio, wireless, pairing, TimeProvider.System);

        // Once the panel exists, so that it can be asked to close from any thread.
        Action exit = () => { };
        var source = VelopackUpdates.Create(() => exit());
        using var updates = source is null
            ? null
            : new UpdateMonitor(source, TimeProvider.System, fail);
        var bridge = new Bridge(
            audio, wireless, pairing, control, preferences, deviceSettings,
            new PlatformInfo("Windows", audio.Usages, HasTaskbarStrip: true),
            (exception, request) => Log.Error(exception, "{Request} failed", request.GetType().Name),
            updates);

        using var panel = new PanelWindow(bridge, Path.Combine(folder, "webview"), preferences.Current);
        using var monitor = new DeviceMonitor(wireless, TimeProvider.System, fail);
        using var strip = new TaskbarStrip(monitor, panel, preferences.Current);
        using var switcher = new SwitchOnConnect(audio, wireless, control, deviceSettings, TimeProvider.System, fail);
        var alerts = new LowBatteryAlerts(() => preferences.Current, CreateNotifier(), fail);

        void ApplyPreferences() => strip.BeginInvoke(() =>
        {
            strip.Apply(preferences.Current);
            panel.Apply(preferences.Current);
        });

        // A device can be advertised several times a second; the list is always the latest when sent.
        pairing.DiscoveryChanged += (_, _) => panel.Send(new DiscoveryChanged(pairing.Discovery));
        pairing.Prompted += (_, prompt) => panel.Send(new PairingPrompted(prompt));
        panel.Hidden += (_, _) => pairing.StopDiscovery();
        preferences.Changed += (_, _) => ApplyPreferences();
        UserPreferenceChangedEventHandler onSystemTheme = (_, _) => ApplyPreferences();
        SystemEvents.UserPreferenceChanged += onSystemTheme;

        monitor.Changed += (_, _) =>
        {
            panel.NotifyChanged();
            alerts.Check(monitor.Connected);
            _ = switcher.UpdateAsync(monitor.Connected);
        };
        deviceSettings.Changed += (_, _) =>
        {
            panel.NotifyChanged();
            monitor.Refresh();
        };
        panel.ConnectionChanged += (_, _) => monitor.Refresh();
        audio.Changed += (_, _) =>
        {
            panel.NotifyChanged();
            monitor.Refresh();
            _ = switcher.AudioChangedAsync();
        };
        monitor.Refresh();

        exit = () => strip.BeginInvoke(Application.Exit);
        if (updates is not null)
        {
            updates.Changed += (_, _) => panel.NotifyChanged();
            updates.Start();
        }

        Log.Information("Started");
        Application.Run();
        SystemEvents.UserPreferenceChanged -= onSystemTheme;
        Log.Information("Stopped");
    }

    private static WindowsStartup CreateStartup() => new(AppName, Application.ExecutablePath);

    /// <summary>Without notifications the app still works; the battery stays visible on the taskbar.</summary>
    private static INotifier CreateNotifier()
    {
        try
        {
            return new WindowsNotifier(AppName, Path.Combine(AppContext.BaseDirectory, "bluebetter.ico"));
        }
        catch (Exception exception)
        {
            Log.Error(exception, "Notifications are not available");
            return new NoNotifier();
        }
    }

    /// <summary>Only deletes the startup entry that points to this installation; another copy is left alone.</summary>
    private static void ForgetSystemEntries()
    {
        WindowsNotifier.Forget();

        var startup = CreateStartup();
        if (startup.IsEnabled)
        {
            startup.IsEnabled = false;
        }
    }

    private sealed class NoNotifier : INotifier
    {
        public void Show(string title, string message) => Log.Information("Not shown: {Title}", title);
    }

    private static void ReportFatal(Exception exception)
    {
        Log.Fatal(exception, "Unhandled error");
        MessageBox.Show(
            $"BlueBetter ran into an error: {exception.Message}\n\nDetails are in %LocalAppData%\\{AppName}\\logs.",
            AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
        Application.Exit();
    }
}
