using System.Globalization;
using AppBandeja.Core;
using AppBandeja.Windows;
using Microsoft.Win32;
using Serilog;
using Velopack;

namespace AppBandeja.Tray;

internal static class Program
{
    private const string AppName = "AppBandeja";

    [STAThread]
    private static void Main()
    {
        // Antes de tudo: instalar, atualizar e desinstalar executam este programa e saem daqui.
        VelopackApp.Build().OnBeforeUninstallFastCallback(_ => ForgetStartup()).Run();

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
        var wireless = new WindowsWireless(settings, warn);
        using var pairing = new WindowsPairing(warn);
        var preferences = new PreferencesStore(
            Path.Combine(folder, "preferences.json"), CreateStartup(), warn);
        using var control = new DeviceControl(audio, wireless, pairing, TimeProvider.System);
        var bridge = new Bridge(
            audio, wireless, pairing, control, preferences,
            (exception, request) => Log.Error(exception, "Falha em {Request}", request.GetType().Name));

        using var panel = new PanelWindow(bridge, Path.Combine(folder, "webview"), preferences.Current);
        using var monitor = new DeviceMonitor(wireless);
        using var strip = new TaskbarStrip(monitor, panel, preferences.Current);

        void ApplyPreferences() => strip.BeginInvoke(() =>
        {
            strip.Apply(preferences.Current);
            panel.Apply(preferences.Current);
        });

        // Um aparelho pode ser anunciado várias vezes por segundo; a lista é sempre a mais recente ao enviar.
        pairing.DiscoveryChanged += (_, _) => panel.Send(new DiscoveryChanged(pairing.Discovery));
        pairing.Prompted += (_, prompt) => panel.Send(new PairingPrompted(prompt));
        panel.Hidden += (_, _) => pairing.StopDiscovery();
        preferences.Changed += (_, _) => ApplyPreferences();
        UserPreferenceChangedEventHandler onSystemTheme = (_, _) => ApplyPreferences();
        SystemEvents.UserPreferenceChanged += onSystemTheme;

        monitor.Changed += (_, _) => panel.NotifyChanged();
        panel.ConnectionChanged += async (_, _) => await monitor.RefreshAsync();
        audio.Changed += (_, _) =>
        {
            panel.NotifyChanged();
            strip.BeginInvoke(async () => await monitor.RefreshAsync());
        };
        strip.BeginInvoke(async () => await monitor.RefreshAsync());

        Log.Information("Iniciado");
        Application.Run();
        SystemEvents.UserPreferenceChanged -= onSystemTheme;
        Log.Information("Encerrado");
    }

    private static WindowsStartup CreateStartup() => new(AppName, Application.ExecutablePath);

    /// <summary>Só apaga a entrada que aponta para esta instalação; outra cópia do programa fica como está.</summary>
    private static void ForgetStartup()
    {
        var startup = CreateStartup();
        if (startup.IsEnabled)
        {
            startup.IsEnabled = false;
        }
    }

    private static void ReportFatal(Exception exception)
    {
        Log.Fatal(exception, "Erro não tratado");
        MessageBox.Show(
            $"O aplicativo encontrou um erro: {exception.Message}\n\nOs detalhes estão em %LocalAppData%\\{AppName}\\logs.",
            AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
        Application.Exit();
    }
}
