using System.Collections.Concurrent;
using System.Threading.Channels;
using BlueBetter.Core;
using Xunit;

namespace BlueBetter.Core.Tests;

public sealed class UpdatesItself : IDisposable
{
    private readonly FakeSource _source = new();
    private readonly WaitingClock _clock = new();
    private readonly ConcurrentQueue<Exception> _problems = new();
    private readonly UpdateMonitor _monitor;
    private int _changes;

    public UpdatesItself()
    {
        _monitor = new UpdateMonitor(_source, _clock, (exception, _) => _problems.Enqueue(exception));
        _monitor.Changed += (_, _) => Interlocked.Increment(ref _changes);
    }

    public void Dispose() => _monitor.Dispose();

    [Fact]
    public async Task AnnouncesANewVersionOnceAndDoesNotInstallIt()
    {
        _source.Newest = "2.0.0";
        _monitor.Start();
        var first = await _clock.NextWaitAsync();
        first.Fire();
        await _clock.NextWaitAsync();

        Assert.Equal("2.0.0", _monitor.ReadyVersion);
        Assert.Equal(1, _changes);
        Assert.Equal(2, _source.Checks);
        Assert.Equal(0, _source.Restarts);
        Assert.Equal(UpdateMonitor.CheckInterval, first.Delay);
    }

    [Fact]
    public async Task ReplacesAnOfferWithANewerOne()
    {
        _source.Newest = "2.0.0";
        _monitor.Start();
        var wait = await _clock.NextWaitAsync();
        _source.Newest = "3.0.0";
        wait.Fire();
        await _clock.NextWaitAsync();

        Assert.Equal("3.0.0", _monitor.ReadyVersion);
        Assert.Equal(2, _changes);
    }

    [Fact]
    public async Task ReportsAFailureAndTriesAgainSooner()
    {
        _source.Fails = true;
        _monitor.Start();
        var wait = await _clock.NextWaitAsync();

        Assert.Equal(UpdateMonitor.RetryInterval, wait.Delay);
        Assert.Single(_problems);
        Assert.Null(_monitor.ReadyVersion);

        _source.Fails = false;
        _source.Newest = "2.0.0";
        wait.Fire();
        Assert.Equal(UpdateMonitor.CheckInterval, (await _clock.NextWaitAsync()).Delay);
        Assert.Equal("2.0.0", _monitor.ReadyVersion);
    }

    [Fact]
    public async Task SaysNothingWhenThereIsNothingNew()
    {
        _monitor.Start();
        await _clock.NextWaitAsync();
        Assert.Equal(0, _changes);
        Assert.Empty(_problems);
    }

    [Fact]
    public void RestartsOnlyWithSomethingToInstall()
    {
        Assert.False(_monitor.TryRestart());
        Assert.Equal(0, _source.Restarts);

        _source.ReadyVersion = "2.0.0";
        Assert.True(_monitor.TryRestart());
        Assert.Equal(1, _source.Restarts);
    }

    [Fact]
    public async Task StopsWhenTheAppCloses()
    {
        _monitor.Start();
        var wait = await _clock.NextWaitAsync();
        _monitor.Dispose();
        wait.Fire();
        await Task.Delay(100);
        Assert.Equal(1, _source.Checks);
        Assert.Empty(_problems);
    }

    [Fact]
    public async Task ThePanelSeesTheOfferAndInstallsIt()
    {
        var wireless = new FakeWireless();
        var pairing = new FakePairing(wireless);
        Bridge Build(UpdateMonitor? updates) => new(
            new FakeAudio(), wireless, pairing,
            new DeviceControl(new FakeAudio(), wireless, pairing, TimeProvider.System),
            new PreferencesStore(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()), new FakeStartup(), (_, _) => { }),
            new DeviceSettingsStore(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()), (_, _) => { }),
            new PlatformInfo("Test", [], false), (_, _) => { }, updates);
        async Task<string?> Offer(Bridge bridge) =>
            Assert.IsType<PanelRead>(await bridge.HandleAsync(new ReadPanel("1"), default)).Panel.ReadyVersion;

        var bridge = Build(_monitor);
        Assert.Null(await Offer(bridge));
        Assert.IsType<RequestFailed>(await bridge.HandleAsync(new InstallUpdate("2"), default));

        _source.ReadyVersion = "2.0.0";
        Assert.Equal("2.0.0", await Offer(bridge));
        Assert.Equal(new ChangeDone("3"), await bridge.HandleAsync(new InstallUpdate("3"), default));
        Assert.Equal(1, _source.Restarts);

        var managedElsewhere = Build(null);
        Assert.Null(await Offer(managedElsewhere));
        Assert.Equal(
            new RequestFailed("4", BridgeFailure.NotSupported), await managedElsewhere.HandleAsync(new InstallUpdate("4"), default));
    }

    private sealed class FakeSource : INewVersions
    {
        public string? ReadyVersion { get; set; }

        public string? Newest { get; set; }

        public bool Fails { get; set; }

        public int Checks { get; private set; }

        public int Restarts { get; private set; }

        public Task DownloadNewestAsync(CancellationToken ct)
        {
            Checks++;
            if (Fails)
            {
                throw new HttpRequestException("no network");
            }

            ReadyVersion = Newest ?? ReadyVersion;
            return Task.CompletedTask;
        }

        public void RequestRestart() => Restarts++;
    }

    /// <summary>Clock whose waits end only when the test says so.</summary>
    private sealed class WaitingClock : TimeProvider
    {
        private readonly Channel<Wait> _waits = Channel.CreateUnbounded<Wait>();

        public Task<Wait> NextWaitAsync() => _waits.Reader.ReadAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(10));

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var wait = new Wait(dueTime, () => callback(state));
            _waits.Writer.TryWrite(wait);
            return wait;
        }
    }

    private sealed record Wait(TimeSpan Delay, Action Callback) : ITimer
    {
        private bool _isOver;

        public void Fire()
        {
            if (!_isOver)
            {
                Callback();
            }
        }

        public bool Change(TimeSpan dueTime, TimeSpan period) => true;

        public void Dispose() => _isOver = true;

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
