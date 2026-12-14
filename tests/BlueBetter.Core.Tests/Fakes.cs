using BlueBetter.Core;

namespace BlueBetter.Core.Tests;

internal sealed class FakeAudio : IAudioSystem
{
    public event EventHandler? Changed;

    public IReadOnlyList<AudioUsage> Usages { get; init; } = [AudioUsage.General, AudioUsage.Communications];

    public List<AudioDevice> Devices { get; } =
    [
        new("a", "Headphones", AudioFlow.Output, [AudioUsage.General]),
        new("b", "Speaker", AudioFlow.Output, []),
    ];

    public int Requests { get; private set; }

    /// <summary>False mimics the driver that answers "ok" and does nothing.</summary>
    public bool Obeys { get; init; } = true;

    public IReadOnlyList<AudioDevice> ReadDevices() => [.. Devices];

    public void RequestDefault(AudioDevice device, AudioUsage usage)
    {
        Requests++;
        if (Obeys)
        {
            // A use has one default per direction: the device that had it loses it.
            for (var i = 0; i < Devices.Count; i++)
            {
                var current = Devices[i];
                if (current.Flow == device.Flow)
                {
                    List<AudioUsage> others = [.. current.DefaultFor.Where(u => u != usage)];
                    Devices[i] = current with { DefaultFor = current.Id == device.Id ? [.. others, usage] : others };
                }
            }

            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    public string DefaultOutput(AudioUsage usage) =>
        Devices.Single(d => d.Flow == AudioFlow.Output && d.DefaultFor.Contains(usage)).Id;
}

internal sealed class FakeWireless : IWirelessSystem
{
    public List<WirelessDevice> Devices { get; } =
    [
        new("headset", "Headset", DeviceKind.Headphones, true, true, 60),
        new("mouse", "Mouse", DeviceKind.Mouse, false, false, null),
        new("speaker", "Speaker", DeviceKind.Speaker, false, true, null),
    ];

    public List<(string Id, bool IsConnected)> Requests { get; } = [];

    /// <summary>How many checks until the device is ready; null means never.</summary>
    public int? SettlesAfter { get; init; } = 0;

    public int Concurrent { get; private set; }

    public int MaxConcurrent { get; private set; }

    private int _checks;

    public bool Fails { get; set; }

    public Task<IReadOnlyList<WirelessDevice>> ReadDevicesAsync(CancellationToken ct) =>
        Fails ? throw new InvalidOperationException("broken") : Task.FromResult<IReadOnlyList<WirelessDevice>>([.. Devices]);

    public async Task RequestConnectionAsync(WirelessDevice device, bool isConnected, CancellationToken ct)
    {
        MaxConcurrent = Math.Max(MaxConcurrent, ++Concurrent);
        Requests.Add((device.Id, isConnected));
        await Task.Yield();
        Concurrent--;
    }

    public Task<bool> IsSettledAsync(WirelessDevice device, bool isConnected, CancellationToken ct) =>
        Task.FromResult(SettlesAfter is { } limit && _checks++ >= limit);

    /// <summary>Audio endpoint id to the id of the device it belongs to.</summary>
    public Dictionary<string, string> AudioOwners { get; } = [];

    public IReadOnlyList<AudioDevice> FindAudio(WirelessDevice device, IReadOnlyList<AudioDevice> audio) =>
        [.. audio.Where(a => AudioOwners.GetValueOrDefault(a.Id) == device.Id)];
}

internal sealed class FakeNotifier : INotifier
{
    public List<string> Shown { get; } = [];

    public bool Fails { get; init; }

    public void Show(string title, string message)
    {
        if (Fails)
        {
            throw new InvalidOperationException("no notifications here");
        }

        Shown.Add($"{title} | {message}");
    }
}

/// <summary>Clock moved by hand.</summary>
internal sealed class ManualClock : TimeProvider
{
    private long _ticks;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => Interlocked.Read(ref _ticks);

    public void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);
}

internal sealed class FakePairing(FakeWireless wireless) : IPairingSystem
{
    public event EventHandler? DiscoveryChanged;

    public event EventHandler<PairingPrompt>? Prompted;

    public Discovery Discovery { get; private set; } = new(false, [new("new", "New", DeviceKind.Headphones)]);

    public PairingOutcome Outcome { get; init; } = PairingOutcome.Paired;

    /// <summary>False mimics the system that accepts the request and removes nothing.</summary>
    public bool Obeys { get; init; } = true;

    public List<string> Requests { get; } = [];

    public void StartDiscovery() => Search(true);

    public void StopDiscovery() => Search(false);

    public Task<PairingOutcome> PairAsync(NearbyDevice device, CancellationToken ct)
    {
        Requests.Add(device.Id);
        Prompted?.Invoke(this, new PairingPrompt(device.Name, "1", true));
        return Task.FromResult(Outcome);
    }

    public void AnswerPrompt(bool isAccepted) => Requests.Add($"answer {isAccepted}");

    public Task RequestUnpairAsync(WirelessDevice device, CancellationToken ct)
    {
        Requests.Add(device.Id);
        if (Obeys)
        {
            wireless.Devices.RemoveAll(d => d.Id == device.Id);
        }

        return Task.CompletedTask;
    }

    private void Search(bool isSearching)
    {
        Discovery = Discovery with { IsSearching = isSearching };
        DiscoveryChanged?.Invoke(this, EventArgs.Empty);
    }
}

internal sealed class FakeStartup : IStartup
{
    public bool IsEnabled { get; set; }
}

/// <summary>Clock whose timers never fire on their own.</summary>
internal sealed class FakeClock : TimeProvider
{
    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) =>
        new Timer(callback, state, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
}

/// <summary>Clock that skips waits instantly, to test deadlines without sleeping.</summary>
internal sealed class SkippingClock : TimeProvider
{
    private long _ticks;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => Interlocked.Read(ref _ticks);

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        Interlocked.Add(ref _ticks, Math.Max(0, dueTime.Ticks));
        ThreadPool.QueueUserWorkItem(_ => callback(state));
        return new NoTimer();
    }

    private sealed class NoTimer : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period) => true;

        public void Dispose()
        {
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
