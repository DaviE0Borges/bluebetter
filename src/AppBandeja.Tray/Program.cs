using System.Globalization;
using AppBandeja.Core;
using AppBandeja.Windows;
using Serilog;

namespace AppBandeja.Tray;

internal static class Program
{
    private const string AppName = "AppBandeja";

    [STAThread]
    private static void Main()
    {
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
        var wireless = new WindowsWireless(
            settings, (exception, problem) => Log.Warning(exception, "{Problem}", problem));
        using var control = new DeviceControl(audio, wireless, TimeProvider.System);
        var bridge = new Bridge(
            audio, wireless, control,
            (exception, request) => Log.Error(exception, "Falha em {Request}", request.GetType().Name));

        using var panel = new PanelWindow(bridge, Path.Combine(folder, "webview"));
        using var monitor = new DeviceMonitor(wireless);
        using var strip = new TaskbarStrip(monitor, panel);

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
        Log.Information("Encerrado");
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
