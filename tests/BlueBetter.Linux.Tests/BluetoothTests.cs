using BlueBetter.Core;
using Xunit;
using static BlueBetter.Linux.Tests.FakeBluetooth;

namespace BlueBetter.Linux.Tests;

public sealed class BluetoothTests : IAsyncLifetime, IDisposable
{
    private FakeBluetooth _fake = null!;
    private Bluez _bluez = null!;
    private LinuxAudio _audio = null!;
    private LinuxWireless _wireless = null!;
    private LinuxPairing _pairing = null!;
    private DeviceControl _control = null!;

    public async Task InitializeAsync()
    {
        _fake = await FakeBluetooth.StartAsync();
        _bluez = await Bluez.ConnectAsync(_fake.Report);
        _audio = new LinuxAudio(_fake.Report);
        _wireless = new LinuxWireless(_bluez, _audio, _fake.Report);
        _pairing = new LinuxPairing(_bluez, _fake.Report, TimeSpan.FromSeconds(1));
        _control = new DeviceControl(_audio, _wireless, _pairing, TimeProvider.System);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    public void Dispose()
    {
        _control.Dispose();
        _pairing.Dispose();
        _audio.Dispose();
        _bluez.Dispose();
        _fake.Dispose();
    }

    private async Task<WirelessDevice> FindAsync(string address) =>
        (await _wireless.ReadDevicesAsync(default)).Single(d => d.Id == PathOf(address));

    [Fact]
    public async Task FindsTheAudioOfADeviceByItsAddress()
    {
        AudioDevice[] audio =
        [
            new("bluez_output.AA_BB_CC_00_00_01.1", "Headset", AudioFlow.Output, []),
            new("bluez_input.AA_BB_CC_00_00_01.0", "Headset", AudioFlow.Input, []),
            new("bluez_sink.AA_BB_CC_00_00_09.a2dp_sink", "Other headset", AudioFlow.Output, []),
            new("one", "Output one", AudioFlow.Output, []),
        ];

        Assert.Equal(
            ["bluez_output.AA_BB_CC_00_00_01.1", "bluez_input.AA_BB_CC_00_00_01.0"],
            _wireless.FindAudio(await FindAsync(Headset), audio).Select(a => a.Id));
        Assert.Empty(_wireless.FindAudio(await FindAsync(Headset) with { Id = "/org/bluez/hci0" }, audio));
    }

    [Fact]
    public async Task ListsPairedDevicesOnlyConnectedFirst()
    {
        await _fake.AddAsync(Nearby, "Stranger", "phone", nearby: true);
        var devices = await _wireless.ReadDevicesAsync(default);

        Assert.Equal(["Mouse", "Headset"], devices.Select(d => d.Name));
        Assert.Equal([DeviceKind.Mouse, DeviceKind.Headphones], devices.Select(d => d.Kind));
        Assert.All(devices, d => Assert.Null(d.BatteryPercent));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(100, 100)]
    [InlineData(200, null)]
    public async Task ReadsTheBattery(byte reported, int? expected)
    {
        await _fake.BatteryAsync(Mouse, reported);
        Assert.Equal(expected, (await FindAsync(Mouse)).BatteryPercent);
    }

    [Theory]
    [InlineData("normal")]
    [InlineData("late error")]
    public async Task ConnectsAndDisconnects(string mode)
    {
        await _fake.ModeAsync(Mouse, mode);
        Assert.Equal(ChangeResult.Done, await _control.SetConnectedAsync(PathOf(Mouse), false, default));
        Assert.False((await FindAsync(Mouse)).IsConnected);
        Assert.Equal(ChangeResult.Done, await _control.SetConnectedAsync(PathOf(Mouse), true, default));
        Assert.True((await FindAsync(Mouse)).IsConnected);
    }

    [Theory]
    [InlineData("ignores")]
    [InlineData("unreachable")]
    public async Task DoesNotClaimAConnectionThatDidNotHappen(string mode)
    {
        await _fake.ModeAsync(Headset, mode);
        await _wireless.RequestConnectionAsync(await FindAsync(Headset), true, default);
        Assert.False(await _wireless.IsSettledAsync(await FindAsync(Headset), true, default));
    }

    [Fact]
    public async Task AnAudioDeviceIsOnlyReadyWithAnOutput()
    {
        await _wireless.RequestConnectionAsync(await FindAsync(Headset), true, default);
        var headset = await FindAsync(Headset);
        Assert.True(headset.IsConnected);
        Assert.False(await _wireless.IsSettledAsync(headset, true, default));

        var module = Pactl.Run("load-module", "module-null-sink", "sink_name=bluez_output.AA_BB_CC_00_00_01.1");
        try
        {
            Assert.True(await _wireless.IsSettledAsync(headset, true, default));
        }
        finally
        {
            Pactl.Run("unload-module", module);
        }
    }

    [Fact]
    public async Task ReportsChangesMadeElsewhere()
    {
        var changes = 0;
        _bluez.Changed += (_, _) => Interlocked.Increment(ref changes);
        await _fake.BatteryAsync(Mouse, 10);
        Assert.True(await Wait.UntilAsync(() => changes > 0));
    }

    [Fact]
    public async Task SurvivesTheServiceGoingAwayAndComingBack()
    {
        var changes = 0;
        _bluez.Changed += (_, _) => Interlocked.Increment(ref changes);
        _fake.Crash();

        Assert.True(await Wait.UntilAsync(() => changes > 0));
        Assert.Empty(await _wireless.ReadDevicesAsync(default));
        Assert.Contains(_fake.Problems, p => p.Contains("bluetoothd", StringComparison.Ordinal));

        _fake.Restart();
        await _fake.AddAsync(Mouse, "Mouse", "input-mouse", paired: true);
        Assert.Equal("Mouse", (await FindAsync(Mouse)).Name);
    }

    [Fact]
    public async Task RemovesOnlyTheChosenDevice()
    {
        Assert.Equal(ChangeResult.Done, await _control.UnpairAsync(PathOf(Headset), default));
        Assert.Equal([$"remove {PathOf(Headset)}"], await _fake.LogAsync());
        Assert.Equal(["Mouse"], (await _wireless.ReadDevicesAsync(default)).Select(d => d.Name));
    }

    [Fact]
    public async Task DoesNotClaimARemovalThatDidNotHappen()
    {
        await _fake.ModeAsync(Headset, "ignores");
        Assert.Equal(ChangeResult.NotConfirmed, await _control.UnpairAsync(PathOf(Headset), default));
    }

    [Fact]
    public async Task RemovesNothingForAnUnknownDevice()
    {
        Assert.Equal(ChangeResult.DeviceUnavailable, await _control.UnpairAsync("/org/bluez/hci0/dev_x", default));
        Assert.Empty(await _fake.LogAsync());
    }

    [Fact]
    public async Task SearchesAndListsWhatCanBeRecognized()
    {
        await _fake.AddAsync("AA:BB:CC:00:00:08", "", "phone", nearby: true);
        await _fake.AddAsync("AA:BB:CC:00:00:09", "Remembered", "phone", nearby: false);
        _pairing.StartDiscovery();
        Assert.Empty(_pairing.Discovery.Devices);
        Assert.Equal("1", await _fake.StateAsync("/org/bluez/hci0", "Discovering"));

        await _fake.AddAsync(Nearby, "New speaker", "audio-card", nearby: true);
        Assert.True(await Wait.UntilAsync(() => _pairing.Discovery.Devices.Count == 1));
        Assert.Equal(new NearbyDevice(PathOf(Nearby), "New speaker", DeviceKind.Speaker), _pairing.Discovery.Devices[0]);

        _pairing.StopDiscovery();
        Assert.False(_pairing.Discovery.IsSearching);
    }

    [Fact]
    public async Task RefusesToSearchWithBluetoothOff()
    {
        await _fake.PowerAsync(false);
        Assert.Throws<InvalidOperationException>(_pairing.StartDiscovery);
        Assert.False(_pairing.Discovery.IsSearching);
    }

    [Fact]
    public async Task HandlesTwoAdapters()
    {
        const string device = "/org/bluez/hci1/dev_AA_BB_CC_00_00_04";
        await _fake.AddAdapterAsync();
        Assert.Contains("Second", (await _wireless.ReadDevicesAsync(default)).Select(d => d.Name));

        _pairing.StartDiscovery();
        Assert.Equal("1", await _fake.StateAsync("/org/bluez/hci0", "Discovering"));
        Assert.Equal("1", await _fake.StateAsync("/org/bluez/hci1", "Discovering"));

        Assert.Equal(ChangeResult.Done, await _control.UnpairAsync(device, default));
        Assert.Equal([$"second remove {device}"], await _fake.LogAsync());
    }

    [Fact]
    public async Task SurvivesSuspendingDuringASearch()
    {
        _pairing.StartDiscovery();
        await _fake.PowerAsync(false);
        Assert.All(await _wireless.ReadDevicesAsync(default), d => Assert.False(d.IsConnected));
        _pairing.StopDiscovery();
        Assert.True(await Wait.UntilAsync(() => _fake.Problems.Any(p => p.Contains("not stopped cleanly", StringComparison.Ordinal))));

        await _fake.PowerAsync(true);
        _pairing.StartDiscovery();
        Assert.True(_pairing.Discovery.IsSearching);
        Assert.Equal(ChangeResult.Done, await _control.SetConnectedAsync(PathOf(Mouse), true, default));
    }

    [Fact]
    public async Task SurvivesTheServiceDyingWhileItIsAsked()
    {
        await _fake.ModeAsync(Headset, "die when read");
        Assert.Empty(await _wireless.ReadDevicesAsync(default));
        Assert.Contains(_fake.Problems, p => p.Contains("not running", StringComparison.Ordinal));
    }

    private async Task<ChangeResult> PairAsync(string mode, bool? answer = null, List<PairingPrompt>? prompts = null)
    {
        await _fake.AddAsync(Nearby, "New", "input-keyboard", nearby: true);
        await _fake.ModeAsync(Nearby, mode);
        _pairing.StartDiscovery();
        _pairing.Prompted += (_, prompt) =>
        {
            prompts?.Add(prompt);
            if (answer is { } isAccepted)
            {
                _pairing.AnswerPrompt(isAccepted);
            }
        };
        return await _control.PairAsync(PathOf(Nearby), default);
    }

    [Fact]
    public async Task PairsTrustsAndConnects()
    {
        Assert.Equal(ChangeResult.Done, await PairAsync("normal"));
        var device = await FindAsync(Nearby);
        Assert.True(device.IsConnected);
        Assert.NotEqual("0", await _fake.StateAsync(PathOf(Nearby), "Trusted"));
        Assert.False(await _fake.HasAgentAsync());
    }

    [Theory]
    [InlineData(true, ChangeResult.Done)]
    [InlineData(false, ChangeResult.Refused)]
    [InlineData(null, ChangeResult.Refused)]
    public async Task AsksToCompareTheCode(bool? answer, ChangeResult expected)
    {
        var prompts = new List<PairingPrompt>();
        Assert.Equal(expected, await PairAsync("confirm", answer, prompts));
        Assert.Equal([new PairingPrompt("New", "001234", NeedsAnswer: true)], prompts);
        Assert.False(await _fake.HasAgentAsync());
    }

    [Theory]
    [InlineData("show passkey", "000042")]
    [InlineData("show pin", "0007")]
    public async Task ShowsTheCodeToType(string mode, string pin)
    {
        var prompts = new List<PairingPrompt>();
        Assert.Equal(ChangeResult.Done, await PairAsync(mode, prompts: prompts));
        Assert.Equal([new PairingPrompt("New", pin, NeedsAnswer: false)], prompts);
    }

    [Theory]
    [InlineData("ask pin", ChangeResult.Refused)]
    [InlineData("unreachable", ChangeResult.Unreachable)]
    [InlineData("already paired", ChangeResult.Done)]
    public async Task ReportsHowPairingEnded(string mode, ChangeResult expected) =>
        Assert.Equal(expected, await PairAsync(mode));

    [Fact]
    public async Task NeverConfirmsAnotherDevice()
    {
        var prompts = new List<PairingPrompt>();
        Assert.Equal(ChangeResult.Refused, await PairAsync("another device", answer: true, prompts));
        Assert.Empty(prompts);
        Assert.Contains("agent: org.bluez.Error.Rejected", await _fake.LogAsync());
    }

    [Fact]
    public async Task OnlyPairsWhatTheSearchFound()
    {
        await _fake.AddAsync(Nearby, "New", "phone", nearby: true);
        Assert.Equal(ChangeResult.DeviceUnavailable, await _control.PairAsync(PathOf(Nearby), default));
    }
}
