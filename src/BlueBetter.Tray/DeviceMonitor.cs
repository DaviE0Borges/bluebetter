using BlueBetter.Core;
using Serilog;

namespace BlueBetter.Tray;

/// <summary>Mantém em dia os aparelhos mostrados na caixa da barra. Use na thread da janela.</summary>
internal sealed class DeviceMonitor : IDisposable
{
    private const int RefreshIntervalMs = 15_000;

    private readonly IWirelessSystem _wireless;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = RefreshIntervalMs };
    private readonly CancellationTokenSource _closing = new();
    private bool _isReading;
    private bool _readAgain;

    public DeviceMonitor(IWirelessSystem wireless)
    {
        _wireless = wireless;
        _timer.Tick += async (_, _) => await RefreshAsync();
        _timer.Start();
    }

    public event EventHandler? Changed;

    public IReadOnlyList<WirelessDevice> Connected { get; private set; } = [];

    public async Task RefreshAsync()
    {
        if (_isReading)
        {
            _readAgain = true;
            return;
        }

        _isReading = true;
        try
        {
            do
            {
                _readAgain = false;
                var closing = _closing.Token;
                var devices = await Task.Run(() => _wireless.ReadDevicesAsync(closing), closing);
                List<WirelessDevice> connected = [.. devices.Where(d => d.IsConnected)];
                if (!connected.SequenceEqual(Connected))
                {
                    Connected = connected;
                    Changed?.Invoke(this, EventArgs.Empty);
                }
            }
            while (_readAgain);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Log.Error(exception, "Falha ao atualizar a caixa da barra");
        }
        catch (OperationCanceledException)
        {
            Log.Information("Leitura cancelada: o aplicativo está fechando");
        }
        finally
        {
            _isReading = false;
        }
    }

    public void Dispose()
    {
        _timer.Dispose();
        _closing.Cancel();
        _closing.Dispose();
    }
}
