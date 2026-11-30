using System.Text.Json;
using System.Text.Json.Nodes;
using AppBandeja.Core;
using Xunit;

namespace AppBandeja.Core.Tests;

public sealed class SwitchesDefault
{
    private static Task<ChangeResult> Switch(FakeAudio audio, string id, AudioUsage usage) =>
        new DeviceControl(audio, new FakeWireless(), new SkippingClock()).SwitchDefaultAsync(id, usage, default);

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

public sealed class TogglesConnection
{
    private static Task<ChangeResult> Set(FakeWireless wireless, string id, bool isConnected) =>
        new DeviceControl(new FakeAudio(), wireless, new SkippingClock()).SetConnectedAsync(id, isConnected, default);

    [Fact]
    public async Task WaitsUntilTheDeviceIsReady() =>
        Assert.Equal(ChangeResult.Done, await Set(new FakeWireless { SettlesAfter = 40 }, "caixa", true));

    [Fact]
    public async Task GivesUpWhenTheDeviceNeverAnswers() =>
        Assert.Equal(ChangeResult.NotConfirmed, await Set(new FakeWireless { SettlesAfter = null }, "caixa", true));

    [Theory]
    [InlineData("mouse", true, ChangeResult.NotSupported)]
    [InlineData("x", true, ChangeResult.DeviceUnavailable)]
    [InlineData("fone", true, ChangeResult.Done)]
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
        var control = new DeviceControl(new FakeAudio(), wireless, new SkippingClock());
        await Task.WhenAll(
            control.SetConnectedAsync("fone", false, default), control.SetConnectedAsync("caixa", true, default));

        Assert.Equal(2, wireless.Requests.Count);
        Assert.Equal(1, wireless.MaxConcurrent);
    }
}

public sealed class SpeaksTheContract
{
    private static JsonArray Load(string file) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "contracts", file)))!.AsArray();

    [Fact]
    public void WritesMessagesExactlyAsThePanelExpects()
    {
        BridgeMessage[] messages =
        [
            new PanelRead("1", new Panel(
                [
                    new("a", "Fones (X)", AudioFlow.Output, [AudioUsage.General, AudioUsage.Communications]),
                    new("b", "Mic", AudioFlow.Input, []),
                ],
                [
                    new("w", "X", DeviceKind.Headphones, true, true, 60),
                    new("o", "Y", DeviceKind.Other, false, false, null),
                ])),
            new ChangeDone("2"),
            new RequestFailed("3", BridgeFailure.NotConfirmed),
            new DevicesChanged(),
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
        var bridge = new Bridge(
            new BrokenAudio(), wireless, new DeviceControl(new BrokenAudio(), wireless, TimeProvider.System),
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

        public IReadOnlyList<AudioDevice> ReadDevices() => throw new JsonException("quebrado");

        public void RequestDefault(AudioDevice device, AudioUsage usage) => throw new JsonException("quebrado");
    }
}
