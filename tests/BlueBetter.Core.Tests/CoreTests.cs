using System.Text.Json;
using System.Text.Json.Nodes;
using BlueBetter.Core;
using Xunit;

namespace BlueBetter.Core.Tests;

public sealed class SwitchesDefault
{
    private static Task<ChangeResult> Switch(FakeAudio audio, string id, AudioUsage usage) =>
        new DeviceControl(audio, new FakeWireless(), new FakePairing(new FakeWireless()), new SkippingClock()).SwitchDefaultAsync(id, usage, default);

    [Fact]
    public async Task ConfirmsWhenTheSystemChanges() =>
        Assert.Equal(ChangeResult.Done, await Switch(new FakeAudio(), "b", AudioUsage.General));

    [Fact]
    public async Task DoesNotTrustASystemThatIgnoresTheRequest() =>
        Assert.Equal(ChangeResult.NotConfirmed, await Switch(new FakeAudio { Obeys = false }, "b", AudioUsage.General));

    [Fact]
    public async Task RefusesAnUnknownDeviceWithoutTouchingTheSystem()
    {
        var audio = new FakeAudio();
        Assert.Equal(ChangeResult.DeviceUnavailable, await Switch(audio, "x", AudioUsage.General));
        Assert.Equal(0, audio.Requests);
    }

    [Fact]
    public async Task DoesNothingWhenAlreadyDefault()
    {
        var audio = new FakeAudio();
        Assert.Equal(ChangeResult.Done, await Switch(audio, "A", AudioUsage.General));
        Assert.Equal(0, audio.Requests);
    }
}

public sealed class RespectsThePlatform
{
    [Fact]
    public async Task RefusesAUsageThePlatformDoesNotHave()
    {
        var audio = new FakeAudio { Usages = [AudioUsage.General] };
        using var control = new DeviceControl(
            audio, new FakeWireless(), new FakePairing(new FakeWireless()), new SkippingClock());

        Assert.Equal(ChangeResult.NotSupported, await control.SwitchDefaultAsync("b", AudioUsage.Communications, default));
        Assert.Equal(0, audio.Requests);
    }

    [Theory]
    [InlineData(0, "#ff6b66")]
    [InlineData(19, "#ff6b66")]
    [InlineData(20, "#ffc233")]
    [InlineData(49, "#ffc233")]
    [InlineData(50, "#3ddc84")]
    public void ColorsTheBatteryByLevel(int percent, string expected) =>
        Assert.Equal(expected, ThemeColors.From(Preferences.Default, isSystemLight: false).ForBattery(percent, 20));
}

public sealed class MonitorsDevices
{
    [Fact]
    public async Task ReportsOnlyRealChangesAndSurvivesFailures()
    {
        var wireless = new FakeWireless();
        var problems = 0;
        var changes = new SemaphoreSlim(0);
        var failures = new SemaphoreSlim(0);
        using var monitor = new DeviceMonitor(wireless, new FakeClock(), (_, _) =>
        {
            problems++;
            failures.Release();
        });
        monitor.Changed += (_, _) => changes.Release();

        monitor.Refresh();
        Assert.True(await changes.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(["headset"], monitor.Connected.Select(d => d.Id));

        wireless.Fails = true;
        monitor.Refresh();
        Assert.True(await failures.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(["headset"], monitor.Connected.Select(d => d.Id));

        wireless.Fails = false;
        monitor.Refresh();
        Assert.False(await changes.WaitAsync(TimeSpan.FromMilliseconds(200)));
        Assert.Equal(1, problems);
    }
}

public sealed class TogglesConnection
{
    private static Task<ChangeResult> Set(FakeWireless wireless, string id, bool isConnected) =>
        new DeviceControl(new FakeAudio(), wireless, new FakePairing(wireless), new SkippingClock()).SetConnectedAsync(id, isConnected, default);

    [Fact]
    public async Task WaitsUntilTheDeviceIsReady() =>
        Assert.Equal(ChangeResult.Done, await Set(new FakeWireless { SettlesAfter = 40 }, "speaker", true));

    [Fact]
    public async Task GivesUpWhenTheDeviceNeverAnswers() =>
        Assert.Equal(ChangeResult.NotConfirmed, await Set(new FakeWireless { SettlesAfter = null }, "speaker", true));

    [Theory]
    [InlineData("mouse", true, ChangeResult.NotSupported)]
    [InlineData("x", true, ChangeResult.DeviceUnavailable)]
    [InlineData("headset", true, ChangeResult.Done)]
    public async Task SendsNothingWhenThereIsNothingToDo(string id, bool isConnected, ChangeResult expected)
    {
        var wireless = new FakeWireless();
        Assert.Equal(expected, await Set(wireless, id, isConnected));
        Assert.Empty(wireless.Requests);
    }

    [Fact]
    public async Task RunsOneChangeAtATime()
    {
        var wireless = new FakeWireless();
        var control = new DeviceControl(new FakeAudio(), wireless, new FakePairing(wireless), new SkippingClock());
        await Task.WhenAll(
            control.SetConnectedAsync("headset", false, default), control.SetConnectedAsync("speaker", true, default));

        Assert.Equal(2, wireless.Requests.Count);
        Assert.Equal(1, wireless.MaxConcurrent);
    }
}

public sealed class PairsAndUnpairs
{
    private readonly FakeWireless _wireless = new();

    private DeviceControl Control(FakePairing pairing) => new(new FakeAudio(), _wireless, pairing, new SkippingClock());

    [Theory]
    [InlineData(PairingOutcome.Paired, ChangeResult.Done)]
    [InlineData(PairingOutcome.Refused, ChangeResult.Refused)]
    [InlineData(PairingOutcome.NotSupported, ChangeResult.NotSupported)]
    [InlineData(PairingOutcome.Unreachable, ChangeResult.Unreachable)]
    public async Task ReportsHowPairingEnded(PairingOutcome outcome, ChangeResult expected) =>
        Assert.Equal(expected, await Control(new FakePairing(_wireless) { Outcome = outcome }).PairAsync("new", default));

    [Fact]
    public async Task OnlyPairsWhatWasFoundNearby()
    {
        var pairing = new FakePairing(_wireless);
        Assert.Equal(ChangeResult.DeviceUnavailable, await Control(pairing).PairAsync("x", default));
        Assert.Empty(pairing.Requests);
    }

    [Fact]
    public async Task RemovesOnlyTheChosenDevice()
    {
        Assert.Equal(ChangeResult.Done, await Control(new FakePairing(_wireless)).UnpairAsync("mouse", default));
        Assert.Equal(["headset", "speaker"], _wireless.Devices.Select(d => d.Id));
    }

    [Fact]
    public async Task DoesNotClaimRemovalTheSystemDidNotDo() =>
        Assert.Equal(
            ChangeResult.NotConfirmed,
            await Control(new FakePairing(_wireless) { Obeys = false }).UnpairAsync("mouse", default));

    [Fact]
    public async Task RemovesNothingForAnUnknownDevice()
    {
        var pairing = new FakePairing(_wireless);
        Assert.Equal(ChangeResult.DeviceUnavailable, await Control(pairing).UnpairAsync("x", default));
        Assert.Empty(pairing.Requests);
    }
}

public sealed class KeepsPreferences : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
    private readonly FakeStartup _startup = new();
    private readonly List<string> _problems = [];

    private string PreferencesFile => Path.Combine(_folder, "preferences.json");

    private PreferencesStore Open() => new(PreferencesFile, _startup, (_, problem) => _problems.Add(problem));

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public void SurvivesReopening()
    {
        var wanted = Preferences.Default with { Theme = ThemeMode.Light, AccentColor = "#00aa88", StartWithSystem = true };
        Open().Save(wanted);
        Assert.Equal(wanted, Open().Current);
        Assert.True(_startup.IsEnabled);
    }

    [Theory]
    [InlineData("garbage")]
    [InlineData("null")]
    [InlineData("{}")]
    public void FallsBackToDefaultAndReportsABrokenFile(string content)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(PreferencesFile, content);
        Assert.Equal(Preferences.Default, Open().Current);
        Assert.Single(_problems);
    }

    [Fact]
    public void ReadsAFileFromBeforeTheLowBatteryNotification()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(
            PreferencesFile,
            """{"theme":"light","accentColor":"#4f7fb8","callsColor":"#d9825f","cornerRadius":22,"showPercent":true,"lowBatteryPercent":20,"hideInFullScreen":false,"startWithSystem":false}""");

        Assert.Equal(Preferences.Default with { Theme = ThemeMode.Light }, Open().Current);
        Assert.Empty(_problems);
    }

    public static TheoryData<Preferences> Invalid =>
    [
        Preferences.Default with { AccentColor = "red" },
        Preferences.Default with { AccentColor = "#ff7a1a;}" },
        Preferences.Default with { CallsColor = "#FFF" },
        Preferences.Default with { AccentColor = "#ff7a1a\n" },
        Preferences.Default with { CornerRadius = 29 },
        Preferences.Default with { LowBatteryPercent = 0 },
        Preferences.Default with { Theme = (ThemeMode)9 },
    ];

    [Theory]
    [MemberData(nameof(Invalid))]
    public void RefusesInvalidValuesWithoutWriting(Preferences preferences)
    {
        var store = Open();
        Assert.Throws<ArgumentException>(() => store.Save(preferences));
        Assert.False(File.Exists(PreferencesFile));
        Assert.Equal(Preferences.Default, store.Current);
    }

    [Fact]
    public void FollowsStartupChangedOutsideTheApp()
    {
        var store = Open();
        _startup.IsEnabled = true;
        Assert.True(store.Current.StartWithSystem);
    }
}

public sealed class SpeaksTheContract
{
    private static readonly Preferences Sample = Preferences.Default with { Theme = ThemeMode.Light, StartWithSystem = true };

    private static JsonArray Load(string file) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "contracts", file)))!.AsArray();

    [Fact]
    public void WritesMessagesExactlyAsThePanelExpects()
    {
        BridgeMessage[] messages =
        [
            new PanelRead("1", new Panel(
                [
                    new("a", "Headphones (X)", AudioFlow.Output, [AudioUsage.General, AudioUsage.Communications]),
                    new("b", "Mic", AudioFlow.Input, []),
                ],
                [
                    new("w", "X", DeviceKind.Headphones, true, true, 60,
                        new DateTimeOffset(2026, 11, 15, 15, 13, 21, TimeSpan.FromHours(-3))),
                    new("o", "Y", DeviceKind.Other, false, false, null),
                ],
                Sample,
                new DeviceSettings(new Dictionary<string, string> { ["w"] = "My X" }, ["w"]) { HiddenAudio = ["b"] },
                new PlatformInfo("Linux", [AudioUsage.General], false),
                "0.4.0")),
            new ChangeDone("2"),
            new RequestFailed("3", BridgeFailure.NotConfirmed),
            new RequestFailed("4", BridgeFailure.Invalid),
            new DevicesChanged(),
            new DiscoveryChanged(new Discovery(true, [new("n", "New", DeviceKind.Headphones)])),
            new PairingPrompted(new PairingPrompt("New", "012345", true)),
            new PairingPrompted(null),
        ];

        var expected = Load("messages.json");
        Assert.Equal(expected.Count, messages.Length);
        Assert.All(messages.Zip(expected), pair =>
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse(BridgeJson.Write(pair.First)), pair.Second), pair.Second!.ToJsonString()));
    }

    [Fact]
    public void ReadsEveryRequestThePanelSends() =>
        Assert.Equal(
            [
                new ReadPanel("1"),
                new SwitchDefault("2", "a", AudioUsage.Communications),
                new SetConnected("3", "w", false),
                new SavePreferences("4", Sample),
                new SetDiscovery("5", true),
                new Pair("6", "n"),
                new AnswerPairing("7", true),
                new Unpair("8", "w"),
                new InstallUpdate("9"),
                new Reconnect("10", "w"),
                new RenameDevice("11", "w", "My X"),
                new RenameDevice("12", "w", null),
                new SetSwitchOnConnect("13", "w", true),
                new SetAudioHidden("14", "b", true),
            ],
            Load("requests.json").Select(r => BridgeJson.ReadRequest(r!.ToJsonString())));

    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("""{"type":"apagarTudo","requestId":"1"}""")]
    [InlineData("""{"type":"readPanel"}""")]
    [InlineData("""{"type":"switchDefault","requestId":"1","deviceId":null,"usage":"general"}""")]
    [InlineData("""{"type":"switchDefault","requestId":"1","deviceId":"a","usage":1}""")]
    public void RefusesInvalidRequests(string json) =>
        Assert.ThrowsAny<Exception>(() => BridgeJson.ReadRequest(json));

    [Fact]
    public async Task ReportsUnexpectedFailuresInsteadOfHidingThem()
    {
        var reported = new List<Exception>();
        var wireless = new FakeWireless();
        var pairing = new FakePairing(wireless);
        var preferences = new PreferencesStore(
            Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()), new FakeStartup(), (_, _) => { });
        var bridge = new Bridge(
            new BrokenAudio(), wireless, pairing,
            new DeviceControl(new BrokenAudio(), wireless, pairing, TimeProvider.System), preferences,
            new DeviceSettingsStore(Path.Combine(Path.GetTempPath(), Path.GetRandomFileName()), (_, _) => { }),
            new PlatformInfo("Test", [], false),
            (exception, _) => reported.Add(exception));

        Assert.Equal(new RequestFailed("1", BridgeFailure.Unexpected), await bridge.HandleAsync(new ReadPanel("1"), default));
        Assert.Single(reported);
    }

    private sealed class BrokenAudio : IAudioSystem
    {
        public event EventHandler? Changed
        {
            add { }
            remove { }
        }

        public IReadOnlyList<AudioUsage> Usages => [];

        public IReadOnlyList<AudioDevice> ReadDevices() => throw new JsonException("broken");

        public void RequestDefault(AudioDevice device, AudioUsage usage) => throw new JsonException("broken");
    }
}
