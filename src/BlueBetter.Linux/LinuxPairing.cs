using System.Globalization;
using BlueBetter.Core;
using Tmds.DBus.Protocol;

namespace BlueBetter.Linux;

public sealed class LinuxPairing : IPairingSystem, IDisposable
{
    private static readonly TimeSpan SearchLimit = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan AnswerLimit = TimeSpan.FromSeconds(40);

    private readonly Bluez _bluez;
    private readonly Action<Exception?, string> _reportProblem;
    private readonly Agent _agent;
    private readonly Lock _gate = new();
    private readonly TimeSpan _answerLimit;
    private Discovery _discovery = new(false, []);
    private List<string> _searching = [];
    private Timer? _searchLimit;
    private TaskCompletionSource<bool>? _answer;

    public LinuxPairing(Bluez bluez, Action<Exception?, string> reportProblem, TimeSpan? answerLimit = null)
    {
        _bluez = bluez;
        _reportProblem = reportProblem;
        _answerLimit = answerLimit ?? AnswerLimit;
        _agent = new Agent(this);
        _bluez.Connection.AddMethodHandler(_agent);
        _bluez.Changed += OnBluezChanged;
    }

    public event EventHandler? DiscoveryChanged;

    public event EventHandler<PairingPrompt>? Prompted;

    public Discovery Discovery
    {
        get
        {
            lock (_gate)
            {
                return _discovery;
            }
        }
    }

    public void StartDiscovery()
    {
        lock (_gate)
        {
            if (_searching.Count > 0)
            {
                return;
            }
        }

        // Off the caller's context: waiting here for something that resumes there would never end.
        Task.Run(StartAsync).GetAwaiter().GetResult();
    }

    public void StopDiscovery()
    {
        List<string> adapters;
        lock (_gate)
        {
            adapters = _searching;
            _searching = [];
            _searchLimit?.Dispose();
            _searchLimit = null;
            _discovery = _discovery with { IsSearching = false };
        }

        if (adapters.Count > 0)
        {
            _ = StopAsync(adapters);
            DiscoveryChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public async Task<PairingOutcome> PairAsync(NearbyDevice device, CancellationToken ct)
    {
        _agent.Expected = device.Id;
        try
        {
            await _agent.RegisterAsync(ct);
            await _bluez.CallAsync(device.Id, Bluez.DeviceInterface, "Pair", ct);
        }
        catch (DBusErrorReplyException exception)
        {
            var outcome = ToOutcome(exception.ErrorName);
            if (outcome != PairingOutcome.Paired)
            {
                _reportProblem(exception, "Pairing not completed.");
                return outcome;
            }
        }
        finally
        {
            _agent.Expected = null;
            AnswerPrompt(false);
            await _agent.UnregisterAsync();
        }

        await ConnectAfterPairingAsync(device, ct);
        return PairingOutcome.Paired;
    }

    public void AnswerPrompt(bool isAccepted) => Interlocked.Exchange(ref _answer, null)?.TrySetResult(isAccepted);

    public async Task RequestUnpairAsync(WirelessDevice device, CancellationToken ct)
    {
        if ((await _bluez.ReadDevicesAsync(ct)).FirstOrDefault(d => d.Path == device.Id) is { } current)
        {
            await _bluez.RemoveDeviceAsync(current, ct);
        }
    }

    public void Dispose()
    {
        _bluez.Changed -= OnBluezChanged;
        StopDiscovery();
        AnswerPrompt(false);
    }

    private async Task StartAsync()
    {
        var adapters = await _bluez.ReadPoweredAdaptersAsync(CancellationToken.None);
        if (adapters.Count == 0)
        {
            throw new InvalidOperationException("There is no Bluetooth adapter turned on.");
        }

        foreach (var adapter in adapters)
        {
            await _bluez.CallAsync(adapter, Bluez.AdapterInterface, "StartDiscovery", CancellationToken.None);
        }

        lock (_gate)
        {
            _searching = adapters;
            _discovery = new Discovery(true, []);
            _searchLimit?.Dispose();
            _searchLimit = new Timer(_ => StopDiscovery(), null, SearchLimit, Timeout.InfiniteTimeSpan);
        }

        await RefreshAsync();
        DiscoveryChanged?.Invoke(this, EventArgs.Empty);
    }

    private async Task StopAsync(List<string> adapters)
    {
        foreach (var adapter in adapters)
        {
            try
            {
                await _bluez.CallAsync(adapter, Bluez.AdapterInterface, "StopDiscovery", CancellationToken.None);
            }
            catch (Exception exception)
            {
                // Runs unattended: BlueZ also ends the search on its own when this app disconnects.
                _reportProblem(exception, "The search was not stopped cleanly.");
            }
        }
    }

    private async void OnBluezChanged(object? sender, EventArgs e)
    {
        try
        {
            if (Discovery.IsSearching && await RefreshAsync())
            {
                DiscoveryChanged?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (Exception exception)
        {
            // async void handler: an exception here would take the app down.
            _reportProblem(exception, "Failed to refresh the nearby devices.");
        }
    }

    private async Task<bool> RefreshAsync()
    {
        // Devices that only announce an address are noise: there is nothing to recognize them by.
        List<NearbyDevice> nearby =
        [
            .. (await _bluez.ReadDevicesAsync(CancellationToken.None))
                .Where(d => !d.IsPaired && d.IsInRange && !string.IsNullOrWhiteSpace(d.Name))
                .Select(d => new NearbyDevice(d.Path, d.Alias, d.Kind))
                .OrderBy(d => d.Name, StringComparer.CurrentCulture),
        ];

        lock (_gate)
        {
            if (nearby.SequenceEqual(_discovery.Devices))
            {
                return false;
            }

            _discovery = _discovery with { Devices = nearby };
            return true;
        }
    }

    private async Task ConnectAfterPairingAsync(NearbyDevice device, CancellationToken ct)
    {
        try
        {
            // BlueZ does not connect on its own after pairing; trusted devices may reconnect by themselves later.
            await _bluez.TrustAsync(device.Id, ct);
            await _bluez.CallAsync(device.Id, Bluez.DeviceInterface, "Connect", ct);
        }
        catch (DBusErrorReplyException exception)
        {
            _reportProblem(exception, "The device was paired but did not connect.");
        }
    }

    private async Task<bool> AskAsync(string devicePath, uint passkey)
    {
        // No answer in time means refusal: accepting on its own would defeat the code check.
        var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Interlocked.Exchange(ref _answer, answer)?.TrySetResult(false);
        await ShowAsync(devicePath, Format(passkey), needsAnswer: true);
        try
        {
            return await answer.Task.WaitAsync(_answerLimit);
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    private async Task ShowAsync(string devicePath, string pin, bool needsAnswer)
    {
        var device = (await _bluez.ReadDevicesAsync(CancellationToken.None)).FirstOrDefault(d => d.Path == devicePath);
        Prompted?.Invoke(this, new PairingPrompt(device?.Alias ?? "", pin, needsAnswer));
    }

    private static string Format(uint passkey) => passkey.ToString("D6", CultureInfo.InvariantCulture);

    private static PairingOutcome ToOutcome(string? errorName) => errorName switch
    {
        "org.bluez.Error.AlreadyExists" => PairingOutcome.Paired,
        "org.bluez.Error.AuthenticationCanceled"
            or "org.bluez.Error.AuthenticationFailed"
            or "org.bluez.Error.AuthenticationRejected" => PairingOutcome.Refused,
        "org.bluez.Error.NotSupported" => PairingOutcome.NotSupported,
        _ => PairingOutcome.Unreachable,
    };

    /// <summary>Answers BlueZ's questions, and only about the device being paired from the panel.</summary>
    private sealed class Agent(LinuxPairing owner) : IPathMethodHandler
    {
        private const string AgentManager = "org.bluez.AgentManager1";
        private const string Rejected = "org.bluez.Error.Rejected";

        public string Path => "/io/github/bluebetter/agent";

        public bool HandlesChildPaths => false;

        public string? Expected { get; set; }

        public Task RegisterAsync(CancellationToken ct)
        {
            using var writer = owner._bluez.Connection.GetMessageWriter();
            writer.WriteMethodCallHeader(Bluez.Service, "/org/bluez", AgentManager, "RegisterAgent", "os");
            writer.WriteObjectPath(Path);
            writer.WriteString("DisplayYesNo");
            return owner._bluez.Connection.CallMethodAsync(writer.CreateMessage()).WaitAsync(ct);
        }

        public async Task UnregisterAsync()
        {
            try
            {
                await CallUnregister();
            }
            catch (DBusErrorReplyException exception)
            {
                owner._reportProblem(exception, "The pairing agent was not unregistered.");
            }
        }

        private Task CallUnregister()
        {
            using var writer = owner._bluez.Connection.GetMessageWriter();
            writer.WriteMethodCallHeader(Bluez.Service, "/org/bluez", AgentManager, "UnregisterAgent", "o");
            writer.WriteObjectPath(Path);
            return owner._bluez.Connection.CallMethodAsync(writer.CreateMessage());
        }

        public async ValueTask HandleMethodAsync(MethodContext context)
        {
            var (member, device, passkey, text) = Read(context.Request);
            var isExpected = device is not null && device == Expected;
            switch (member)
            {
                case "RequestConfirmation":
                    Answer(context, isExpected && await owner.AskAsync(device!, passkey));
                    break;
                case "DisplayPasskey" or "DisplayPinCode":
                    if (isExpected)
                    {
                        await owner.ShowAsync(device!, text ?? Format(passkey), needsAnswer: false);
                    }

                    Answer(context, isExpected);
                    break;
                case "RequestAuthorization" or "AuthorizeService":
                    Answer(context, isExpected);
                    break;
                case "Cancel" or "Release":
                    owner.AnswerPrompt(false);
                    Answer(context, true);
                    break;
                case "RequestPinCode" or "RequestPasskey":
                    Answer(context, false);
                    break;
                default:
                    context.ReplyUnknownMethodError();
                    break;
            }
        }

        private static (string? Member, string? Device, uint Passkey, string? Text) Read(Message request)
        {
            var reader = request.GetBodyReader();
            return (request.MemberAsString, request.SignatureAsString) switch
            {
                (var member, "ou" or "ouq") => (member, reader.ReadObjectPathAsString(), reader.ReadUInt32(), null),
                (var member, "os") => (member, reader.ReadObjectPathAsString(), 0, reader.ReadString()),
                (var member, "o") => (member, reader.ReadObjectPathAsString(), 0, null),
                (var member, _) => (member, null, 0, null),
            };
        }

        private static void Answer(MethodContext context, bool isAccepted)
        {
            if (!isAccepted)
            {
                context.ReplyError(Rejected, "Refused");
                return;
            }

            using var writer = context.CreateReplyWriter(null!);
            context.Reply(writer.CreateMessage());
        }
    }
}
