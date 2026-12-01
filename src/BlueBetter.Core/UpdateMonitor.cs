namespace BlueBetter.Core;

/// <summary>Where new versions come from. Platforms with a package manager leave updates to it.</summary>
public interface INewVersions
{
    /// <summary>Version already downloaded, waiting for a restart.</summary>
    string? ReadyVersion { get; }

    /// <summary>Downloads the newest version, if there is one. Does not install it.</summary>
    Task DownloadNewestAsync(CancellationToken ct);

    /// <summary>Closes the app, installs the downloaded version and opens it again.</summary>
    void RequestRestart();
}

/// <summary>Looks for new versions from time to time. Installing is always up to the user.</summary>
public sealed class UpdateMonitor(INewVersions source, TimeProvider clock, Action<Exception, string> reportProblem) : IDisposable
{
    public static readonly TimeSpan CheckInterval = TimeSpan.FromDays(1);

    // Right after login the network may still be down; a whole day would be too long to wait.
    public static readonly TimeSpan RetryInterval = TimeSpan.FromMinutes(30);

    private readonly CancellationTokenSource _closing = new();
    private string? _announced;

    public event EventHandler? Changed;

    public string? ReadyVersion => source.ReadyVersion;

    public void Start()
    {
        _announced = source.ReadyVersion;
        _ = Task.Run(WatchAsync);
    }

    /// <returns>False when there is nothing to install.</returns>
    public bool TryRestart()
    {
        if (source.ReadyVersion is null)
        {
            return false;
        }

        source.RequestRestart();
        return true;
    }

    public void Dispose() => _closing.Cancel();

    private async Task WatchAsync()
    {
        var ct = _closing.Token;
        try
        {
            while (true)
            {
                var wait = await CheckAsync(ct) ? CheckInterval : RetryInterval;
                await Task.Delay(wait, clock, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // The app is closing: nobody is waiting for a new version.
        }
    }

    private async Task<bool> CheckAsync(CancellationToken ct)
    {
        try
        {
            await source.DownloadNewestAsync(ct);
            if (source.ReadyVersion != _announced)
            {
                _announced = source.ReadyVersion;
                Changed?.Invoke(this, EventArgs.Empty);
            }

            return true;
        }
        catch (Exception exception) when (!ct.IsCancellationRequested)
        {
            reportProblem(exception, "Failed to look for a new version.");
            return false;
        }
    }
}
