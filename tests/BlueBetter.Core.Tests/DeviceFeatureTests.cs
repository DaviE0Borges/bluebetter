using BlueBetter.Core;
using Xunit;

namespace BlueBetter.Core.Tests;

public sealed class WarnsAboutLowBattery
{
    private readonly FakeNotifier _notifier = new();
    private readonly List<string> _problems = [];
    private Preferences _preferences = Preferences.Default;

    private LowBatteryAlerts Alerts(INotifier? notifier = null) =>
        new(() => _preferences, notifier ?? _notifier, (_, problem) => _problems.Add(problem));

    private static WirelessDevice Headset(int? percent) =>
        new("headset", "Aurora", DeviceKind.Headphones, true, true, percent);

    [Fact]
    public void WarnsOnceWhenTheBatteryFallsBelowTheLimit()
    {
        var alerts = Alerts();
        alerts.Check([Headset(40)]);
        alerts.Check([Headset(19)]);
        alerts.Check([Headset(10)]);

        Assert.Equal(["Aurora battery is low | 19% left. Charge it soon."], _notifier.Shown);
    }

    [Fact]
    public void WarnsAgainOnlyAfterACharge()
    {
        var alerts = Alerts();
        alerts.Check([Headset(15)]);
        alerts.Check([Headset(LowBatteryAlerts.RechargeMargin + 19)]);
        alerts.Check([Headset(15)]);
        Assert.Single(_notifier.Shown);

        alerts.Check([Headset(Preferences.Default.LowBatteryPercent + LowBatteryAlerts.RechargeMargin)]);
        alerts.Check([Headset(15)]);
        Assert.Equal(2, _notifier.Shown.Count);
    }

    [Fact]
    public void DoesNotRepeatWhenTheDeviceReconnects()
    {
        var alerts = Alerts();
        alerts.Check([Headset(15)]);
        alerts.Check([]);
        alerts.Check([Headset(15)]);
        Assert.Single(_notifier.Shown);
    }

    [Fact]
    public void StaysQuietWhenTurnedOffOrWithoutABatteryReading()
    {
        var alerts = Alerts();
        alerts.Check([Headset(null)]);
        _preferences = _preferences with { NotifyLowBattery = false };
        alerts.Check([Headset(5)]);
        Assert.Empty(_notifier.Shown);
    }

    [Fact]
    public void ReportsANotificationThatCannotBeShown()
    {
        Alerts(new FakeNotifier { Fails = true }).Check([Headset(5)]);
        Assert.Single(_problems);
    }
}

public sealed class Reconnects
{
    private readonly FakeWireless _wireless = new();

    private Task<ChangeResult> Reconnect(string id) =>
        new DeviceControl(new FakeAudio(), _wireless, new FakePairing(_wireless), new SkippingClock()).ReconnectAsync(id, default);

    [Fact]
    public async Task DisconnectsThenConnects()
    {
        Assert.Equal(ChangeResult.Done, await Reconnect("headset"));
        Assert.Equal([("headset", false), ("headset", true)], _wireless.Requests);
    }

    [Fact]
    public async Task OnlyConnectsADeviceThatWasNotConnected()
    {
        Assert.Equal(ChangeResult.Done, await Reconnect("speaker"));
        Assert.Equal([("speaker", true)], _wireless.Requests);
    }

    [Fact]
    public async Task StopsWhenTheDisconnectIsNotConfirmed()
    {
        var wireless = new FakeWireless { SettlesAfter = null };
        var result = await new DeviceControl(new FakeAudio(), wireless, new FakePairing(wireless), new SkippingClock())
            .ReconnectAsync("headset", default);

        Assert.Equal(ChangeResult.NotConfirmed, result);
        Assert.Equal([("headset", false)], wireless.Requests);
    }

    [Theory]
    [InlineData("mouse", ChangeResult.NotSupported)]
    [InlineData("x", ChangeResult.DeviceUnavailable)]
    public async Task SendsNothingForADeviceItCannotToggle(string id, ChangeResult expected)
    {
        Assert.Equal(expected, await Reconnect(id));
        Assert.Empty(_wireless.Requests);
    }
}

public sealed class KeepsDeviceSettings : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
    private readonly List<string> _problems = [];

    private string SettingsFile => Path.Combine(_folder, "devices.json");

    private DeviceSettingsStore Open() => new(SettingsFile, (_, problem) => _problems.Add(problem));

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
        var store = Open();
        store.Rename("headset", "Work headset");
        store.SetSwitchOnConnect("headset", true);
        store.SetSwitchOnConnect("headset", true);
        store.SetAudioHidden("b", true);
        store.SetAudioHidden("b", true);

        var reopened = Open().Current;
        Assert.Equal("Work headset", reopened.Names["headset"]);
        Assert.Equal(["headset"], reopened.SwitchOnConnect);
        Assert.Equal(["b"], reopened.HiddenAudio);
    }

    [Fact]
    public void ShowsAHiddenEndpointAgain()
    {
        var store = Open();
        store.SetAudioHidden("b", true);
        store.SetAudioHidden("b", false);
        Assert.Empty(Open().Current.HiddenAudio);
    }

    [Fact]
    public void ReadsAFileWrittenBeforeEndpointsCouldBeHidden()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(SettingsFile, """{"names":{"headset":"Work"},"switchOnConnect":[]}""");

        var loaded = Open().Current;
        Assert.Equal("Work", loaded.Names["headset"]);
        Assert.Empty(loaded.HiddenAudio);
        Assert.Empty(_problems);
    }

    [Fact]
    public void BringsBackTheSystemNameAndForgetsARemovedDevice()
    {
        var store = Open();
        store.Rename("headset", "Work headset");
        store.Rename("headset", null);
        Assert.Empty(store.Current.Names);

        store.Rename("speaker", "Desk");
        store.SetSwitchOnConnect("speaker", true);
        store.Forget("speaker");
        Assert.Empty(store.Current.Names);
        Assert.Empty(store.Current.SwitchOnConnect);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" padded ")]
    [InlineData("line\nbreak")]
    [InlineData("a name that is far too long to fit in the panel row")]
    public void RefusesAnInvalidNameWithoutWriting(string name)
    {
        var store = Open();
        Assert.Throws<ArgumentException>(() => store.Rename("headset", name));
        Assert.False(File.Exists(SettingsFile));
    }

    [Theory]
    [InlineData("garbage")]
    [InlineData("{}")]
    [InlineData("""{"names":{"headset":""},"switchOnConnect":[]}""")]
    public void StartsEmptyAndReportsABrokenFile(string content)
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(SettingsFile, content);
        Assert.Empty(Open().Current.Names);
        Assert.Single(_problems);
    }

    [Fact]
    public async Task ShowsTheGivenNamesInTheDeviceList()
    {
        var store = Open();
        store.Rename("speaker", "A desk speaker");
        var devices = await new NamedWireless(new FakeWireless(), store).ReadDevicesAsync(default);

        Assert.Equal(["Headset", "A desk speaker", "Mouse"], devices.Select(d => d.Name));
    }
}

public sealed class ChangesDeviceSettingsFromThePanel : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
    private readonly FakeWireless _wireless = new();
    private readonly DeviceSettingsStore _settings;
    private readonly Bridge _bridge;

    public ChangesDeviceSettingsFromThePanel()
    {
        var pairing = new FakePairing(_wireless);
        _settings = new DeviceSettingsStore(Path.Combine(_folder, "devices.json"), (_, _) => { });
        _bridge = new Bridge(
            new FakeAudio(), _wireless, pairing, new DeviceControl(new FakeAudio(), _wireless, pairing, new SkippingClock()),
            new PreferencesStore(Path.Combine(_folder, "preferences.json"), new FakeStartup(), (_, _) => { }),
            _settings, new PlatformInfo("Test", [], false), (exception, _) => throw exception);
    }

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public async Task RenamesAPairedDevice()
    {
        Assert.Equal(new ChangeDone("1"), await _bridge.HandleAsync(new RenameDevice("1", "headset", "Work"), default));
        var panel = Assert.IsType<PanelRead>(await _bridge.HandleAsync(new ReadPanel("2"), default)).Panel;
        Assert.Equal("Work", panel.DeviceSettings.Names["headset"]);
    }

    [Fact]
    public async Task RefusesAnInvalidNameOrAnUnknownDevice()
    {
        Assert.Equal(
            new RequestFailed("1", BridgeFailure.Invalid),
            await _bridge.HandleAsync(new RenameDevice("1", "headset", " "), default));
        Assert.Equal(
            new RequestFailed("2", BridgeFailure.DeviceUnavailable),
            await _bridge.HandleAsync(new SetSwitchOnConnect("2", "x", true), default));
        Assert.Empty(_settings.Current.Names);
        Assert.Empty(_settings.Current.SwitchOnConnect);
    }

    [Fact]
    public async Task HidesAnAudioEndpoint()
    {
        Assert.Equal(new ChangeDone("1"), await _bridge.HandleAsync(new SetAudioHidden("1", "b", true), default));
        var panel = Assert.IsType<PanelRead>(await _bridge.HandleAsync(new ReadPanel("2"), default)).Panel;
        Assert.Equal(["b"], panel.DeviceSettings.HiddenAudio);
    }

    [Fact]
    public async Task RefusesToHideAnEndpointThatIsNotThereButShowsItAgain()
    {
        Assert.Equal(
            new RequestFailed("1", BridgeFailure.DeviceUnavailable),
            await _bridge.HandleAsync(new SetAudioHidden("1", "gone", true), default));
        Assert.Empty(_settings.Current.HiddenAudio);

        _settings.SetAudioHidden("gone", true);
        Assert.Equal(new ChangeDone("2"), await _bridge.HandleAsync(new SetAudioHidden("2", "gone", false), default));
        Assert.Empty(_settings.Current.HiddenAudio);
    }

    [Fact]
    public async Task ForgetsTheSettingsOfARemovedDevice()
    {
        await _bridge.HandleAsync(new SetSwitchOnConnect("1", "speaker", true), default);
        Assert.Equal(new ChangeDone("2"), await _bridge.HandleAsync(new Unpair("2", "speaker"), default));
        Assert.Empty(_settings.Current.SwitchOnConnect);
    }
}

public sealed class SwitchesOutputOnConnect : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
    private readonly FakeAudio _audio = new();
    private readonly FakeWireless _wireless = new();
    private readonly ManualClock _clock = new();
    private readonly DeviceSettingsStore _settings;
    private readonly SwitchOnConnect _switcher;
    private readonly List<string> _problems = [];

    // Output "a" is the computer's own and holds both uses; "s" belongs to the speaker once it connects.
    private static readonly AudioDevice SpeakerOutput = new("s", "Speaker (Pebble)", AudioFlow.Output, []);

    public SwitchesOutputOnConnect()
    {
        _audio.Devices[0] = _audio.Devices[0] with { DefaultFor = [AudioUsage.General, AudioUsage.Communications] };
        _wireless.AudioOwners["s"] = "speaker";
        _settings = new DeviceSettingsStore(Path.Combine(_folder, "devices.json"), (_, _) => { });
        _settings.SetSwitchOnConnect("speaker", true);
        _switcher = new SwitchOnConnect(
            _audio, _wireless, new DeviceControl(_audio, _wireless, new FakePairing(_wireless), new SkippingClock()),
            _settings, _clock, (_, problem) => _problems.Add(problem));
    }

    public void Dispose()
    {
        _switcher.Dispose();
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private WirelessDevice Speaker => _wireless.Devices.Single(d => d.Id == "speaker") with { IsConnected = true };

    private WirelessDevice Headset => _wireless.Devices.Single(d => d.Id == "headset");

    private async Task ConnectSpeakerAsync()
    {
        await _switcher.UpdateAsync([Headset]);
        await _switcher.UpdateAsync([Headset, Speaker]);
        _audio.Devices.Add(SpeakerOutput);
        await _switcher.AudioChangedAsync();
    }

    private async Task DisconnectSpeakerAsync()
    {
        // As on the real systems: the output leaves first and the system picks another default.
        _audio.Devices.RemoveAll(d => d.Id == "s");
        _audio.RequestDefault(_audio.Devices.Single(d => d.Id == "b"), AudioUsage.General);
        _audio.RequestDefault(_audio.Devices.Single(d => d.Id == "b"), AudioUsage.Communications);
        await _switcher.AudioChangedAsync();
        await _switcher.UpdateAsync([Headset]);
    }

    [Fact]
    public async Task MakesItTheDefaultOnceItsOutputShowsUp()
    {
        await ConnectSpeakerAsync();
        Assert.Equal("s", _audio.DefaultOutput(AudioUsage.General));
        Assert.Equal("s", _audio.DefaultOutput(AudioUsage.Communications));
    }

    [Fact]
    public async Task GivesTheDefaultBackWhenItLeaves()
    {
        await ConnectSpeakerAsync();
        await DisconnectSpeakerAsync();
        Assert.Equal("a", _audio.DefaultOutput(AudioUsage.General));
        Assert.Equal("a", _audio.DefaultOutput(AudioUsage.Communications));
    }

    [Fact]
    public async Task KeepsAChoiceTheUserMadeMeanwhile()
    {
        await ConnectSpeakerAsync();
        _audio.RequestDefault(_audio.Devices.Single(d => d.Id == "b"), AudioUsage.General);
        await _switcher.AudioChangedAsync();
        await DisconnectSpeakerAsync();

        Assert.Equal("b", _audio.DefaultOutput(AudioUsage.General));
        Assert.Equal("a", _audio.DefaultOutput(AudioUsage.Communications));
    }

    [Fact]
    public async Task LeavesAloneWhatWasConnectedBeforeTheAppStarted()
    {
        _audio.Devices.Add(SpeakerOutput);
        await _switcher.UpdateAsync([Headset, Speaker]);
        await _switcher.AudioChangedAsync();
        Assert.Equal("a", _audio.DefaultOutput(AudioUsage.General));
    }

    [Fact]
    public async Task LeavesAloneADeviceNotChosen()
    {
        _settings.SetSwitchOnConnect("speaker", false);
        await ConnectSpeakerAsync();
        Assert.Equal("a", _audio.DefaultOutput(AudioUsage.General));
    }

    [Fact]
    public async Task GivesUpOnAnOutputThatShowsUpTooLate()
    {
        await _switcher.UpdateAsync([Headset]);
        await _switcher.UpdateAsync([Headset, Speaker]);
        _clock.Advance(SwitchOnConnect.AudioTimeout);
        await _switcher.AudioChangedAsync();
        _audio.Devices.Add(SpeakerOutput);
        await _switcher.AudioChangedAsync();

        Assert.Equal("a", _audio.DefaultOutput(AudioUsage.General));
        Assert.Single(_problems);
    }
}
