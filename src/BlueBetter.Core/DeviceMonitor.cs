namespace BlueBetter.Core;

/// <summary>Keeps the connected devices up to date. Events may arrive on any thread.</summary>
public sealed class DeviceMonitor : IDisposable
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(15);

    private readonly IWirelessSystem _wireless;
    private readonly Action<Exception, string> _reportProblem;
    private readonly ITimer _timer;
    private readonly CancellationTokenSource _closing = new();
    private readonly Lock _gate = new();
    private bool _isReading;
    private bool _readAgain;
    private bool _hasRead;

    public DeviceMonitor(IWirelessSystem wireless, TimeProvider clock, Action<Exception, string> reportProblem)
    {
        _wireless = wireless;
        _reportProblem = reportProblem;
        _timer = clock.CreateTimer(_ => Refresh(), null, RefreshInterval, RefreshInterval);
    }

    public event EventHandler? Changed;

    public IReadOnlyList<WirelessDevice> Connected { get; private set; } = [];

    /// <summary>Asks for a fresh reading; requests that arrive during one are merged into the next.</summary>
    public void Refresh()
    {
        lock (_gate)
        {
            if (_isReading || _closing.IsCancellationRequested)
            {
                _readAgain = true;
                return;
            }

            _isReading = true;
        }

        _ = Task.Run(ReadAsync);
    }

    public void Dispose()
    {
        _timer.Dispose();
        _closing.Cancel();
    }

    private async Task ReadAsync()
    {
        bool again;
        do
        {
            lock (_gate)
            {
                _readAgain = false;
            }

            try
            {
                var devices = await _wireless.ReadDevicesAsync(_closing.Token);
                List<WirelessDevice> connected = [.. devices.Where(d => d.IsConnected)];
                // The first reading is announced even when nothing is connected: it is where "before" starts.
                if (!_hasRead || !connected.SequenceEqual(Connected))
                {
                    _hasRead = true;
                    Connected = connected;
                    Changed?.Invoke(this, EventArgs.Empty);
                }
            }
            catch (Exception exception) when (!_closing.IsCancellationRequested)
            {
                _reportProblem(exception, "Failed to refresh the connected devices.");
            }
            catch (OperationCanceledException)
            {
                // The app is closing: nobody is waiting for this reading.
            }

            lock (_gate)
            {
                again = _readAgain && !_closing.IsCancellationRequested;
                _isReading = again;
            }
        }
        while (again);
    }
}
