using AppBandeja.Core;

namespace AppBandeja.Core.Tests;

internal sealed class FakeAudio : IAudioSystem
{
    public event EventHandler? Changed;

    public List<AudioDevice> Devices { get; } =
    [
        new("a", "Fones", AudioFlow.Output, [AudioUsage.General]),
        new("b", "Caixa", AudioFlow.Output, []),
    ];

    public int Requests { get; private set; }

    /// <summary>False imita o driver que responde "ok" sem fazer nada.</summary>
    public bool Obeys { get; init; } = true;

    public IReadOnlyList<AudioDevice> ReadDevices() => [.. Devices];

    public void RequestDefault(AudioDevice device, AudioUsage usage)
    {
        Requests++;
        if (Obeys)
        {
            Devices[Devices.FindIndex(d => d.Id == device.Id)] = device with { DefaultFor = [.. device.DefaultFor, usage] };
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }
}

internal sealed class FakeWireless : IWirelessSystem
{
    public List<WirelessDevice> Devices { get; } =
    [
        new("fone", "Fone", DeviceKind.Headphones, true, true, 60),
        new("mouse", "Mouse", DeviceKind.Mouse, false, false, null),
        new("caixa", "Caixa", DeviceKind.Speaker, false, true, null),
    ];

    public List<(string Id, bool IsConnected)> Requests { get; } = [];

    /// <summary>Quantas conferências até o aparelho ficar pronto; null = nunca.</summary>
    public int? SettlesAfter { get; init; } = 0;

    public int Concurrent { get; private set; }

    public int MaxConcurrent { get; private set; }

    private int _checks;

    public Task<IReadOnlyList<WirelessDevice>> ReadDevicesAsync(CancellationToken ct) =>
        Task.FromResult<IReadOnlyList<WirelessDevice>>([.. Devices]);

    public async Task RequestConnectionAsync(WirelessDevice device, bool isConnected, CancellationToken ct)
    {
        MaxConcurrent = Math.Max(MaxConcurrent, ++Concurrent);
        Requests.Add((device.Id, isConnected));
        await Task.Yield();
        Concurrent--;
    }

    public Task<bool> IsSettledAsync(WirelessDevice device, bool isConnected, CancellationToken ct) =>
        Task.FromResult(SettlesAfter is { } limit && _checks++ >= limit);
}

internal sealed class FakePairing(FakeWireless wireless) : IPairingSystem
{
    public event EventHandler? DiscoveryChanged;

    public event EventHandler<PairingPrompt>? Prompted;

    public Discovery Discovery { get; private set; } = new(false, [new("novo", "Novo", DeviceKind.Headphones)]);

    public PairingOutcome Outcome { get; init; } = PairingOutcome.Paired;

    /// <summary>False imita o sistema que aceita o pedido e não remove.</summary>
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

    public void AnswerPrompt(bool isAccepted) => Requests.Add($"resposta {isAccepted}");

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

/// <summary>Relógio que pula as esperas na hora, para testar prazos sem dormir.</summary>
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
