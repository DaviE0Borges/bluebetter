using BlueBetter.Core;
using Serilog;
using Velopack;
using Velopack.Sources;

namespace BlueBetter.Tray;

/// <summary>New versions from the project's published releases. Velopack checks the hash of everything it downloads.</summary>
internal sealed class VelopackUpdates : INewVersions
{
    private const string Repository = "https://github.com/DaviE0Borges/bluebetter";

    private readonly UpdateManager _manager;
    private readonly Action _exit;
    private volatile VelopackAsset? _ready;

    private VelopackUpdates(UpdateManager manager, Action exit)
    {
        _manager = manager;
        _exit = exit;
        _ready = manager.UpdatePendingRestart;
    }

    public string? ReadyVersion => _ready?.Version.ToString();

    /// <returns>Null when the app was not installed, as during development: there is nothing to update.</returns>
    public static VelopackUpdates? Create(Action exit)
    {
        var manager = new UpdateManager(new GithubSource(Repository, accessToken: null, prerelease: false));
        return manager.IsInstalled ? new VelopackUpdates(manager, exit) : null;
    }

    public async Task DownloadNewestAsync(CancellationToken ct)
    {
        if (await _manager.CheckForUpdatesAsync() is not { } update)
        {
            return;
        }

        ct.ThrowIfCancellationRequested();
        await _manager.DownloadUpdatesAsync(update, progress: null, ct);
        _ready = update.TargetFullRelease;
        Log.Information("Version {Version} is ready to install", ReadyVersion);
    }

    public void RequestRestart()
    {
        Log.Information("Restarting into version {Version}", ReadyVersion);
        _manager.WaitExitThenApplyUpdates(_ready, silent: false, restart: true);
        _exit();
    }
}
