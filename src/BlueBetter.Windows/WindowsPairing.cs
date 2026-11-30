using BlueBetter.Core;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;

namespace BlueBetter.Windows;

public sealed class WindowsPairing(Action<Exception?, string> reportProblem) : IPairingSystem, IDisposable
{
    private const string AddressProperty = "System.Devices.Aep.DeviceAddress";
    private const string MajorClassProperty = "System.Devices.Aep.Bluetooth.Cod.Major";
    private static readonly TimeSpan SearchLimit = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan AnswerLimit = TimeSpan.FromSeconds(40);

    private const DevicePairingKinds SupportedKinds =
        DevicePairingKinds.ConfirmOnly | DevicePairingKinds.DisplayPin | DevicePairingKinds.ConfirmPinMatch;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, DeviceInformation> _found = [];
    private readonly List<DeviceWatcher> _watchers = [];
    private Timer? _searchLimit;
    private TaskCompletionSource<bool>? _answer;

    public event EventHandler? DiscoveryChanged;

    public event EventHandler<PairingPrompt>? Prompted;

    public Discovery Discovery
    {
        get
        {
            lock (_gate)
            {
                // A dual-mode device is advertised as both classic and BLE; keep classic, which carries audio.
                var devices = _found.Values
                    .Where(i => !string.IsNullOrWhiteSpace(i.Name))
                    .GroupBy(i => i.Properties.TryGetValue(AddressProperty, out var address) ? address : i.Id)
                    .Select(g => g.OrderByDescending(IsClassic).First())
                    .OrderBy(i => i.Name, StringComparer.CurrentCulture)
                    .Select(i => new NearbyDevice(i.Id, i.Name, ToKind(i)));
                return new Discovery(_watchers.Count > 0, [.. devices]);
            }
        }
    }

    public void StartDiscovery()
    {
        lock (_gate)
        {
            if (_watchers.Count > 0)
            {
                return;
            }

            _found.Clear();
            Watch(BluetoothDevice.GetDeviceSelectorFromPairingState(false));
            Watch(BluetoothLEDevice.GetDeviceSelectorFromPairingState(false));
            _searchLimit?.Dispose();
            _searchLimit = new Timer(_ => StopDiscovery(), null, SearchLimit, Timeout.InfiniteTimeSpan);
        }

        DiscoveryChanged?.Invoke(this, EventArgs.Empty);
    }

    public void StopDiscovery()
    {
        lock (_gate)
        {
            if (_watchers.Count == 0)
            {
                return;
            }

            foreach (var watcher in _watchers)
            {
                watcher.Added -= OnAdded;
                watcher.Updated -= OnUpdated;
                watcher.Removed -= OnRemoved;
                if (watcher.Status is DeviceWatcherStatus.Started or DeviceWatcherStatus.EnumerationCompleted)
                {
                    watcher.Stop();
                }
            }

            _watchers.Clear();
            _searchLimit?.Dispose();
            _searchLimit = null;
        }

        DiscoveryChanged?.Invoke(this, EventArgs.Empty);
    }

    public async Task<PairingOutcome> PairAsync(NearbyDevice device, CancellationToken ct)
    {
        DeviceInformation? info;
        lock (_gate)
        {
            _found.TryGetValue(device.Id, out info);
        }

        if (info is null)
        {
            return PairingOutcome.Unreachable;
        }

        var custom = info.Pairing.Custom;
        custom.PairingRequested += OnPairingRequested;
        try
        {
            var result = await custom.PairAsync(SupportedKinds).AsTask(ct);
            var outcome = ToOutcome(result.Status);
            if (outcome != PairingOutcome.Paired)
            {
                reportProblem(null, $"Pairing not completed: {result.Status}");
            }

            return outcome;
        }
        finally
        {
            custom.PairingRequested -= OnPairingRequested;
            AnswerPrompt(false);
        }
    }

    public void AnswerPrompt(bool isAccepted) => Interlocked.Exchange(ref _answer, null)?.TrySetResult(isAccepted);

    public async Task RequestUnpairAsync(WirelessDevice device, CancellationToken ct)
    {
        string[] selectors =
        [
            BluetoothDevice.GetDeviceSelectorFromPairingState(true),
            BluetoothLEDevice.GetDeviceSelectorFromPairingState(true),
        ];
        foreach (var selector in selectors)
        {
            foreach (var info in await WindowsWireless.FindPairedAsync(selector, ct))
            {
                if (WindowsWireless.ReadKey(info) != device.Id)
                {
                    continue;
                }

                var result = await info.Pairing.UnpairAsync().AsTask(ct);
                if (result.Status is not (DeviceUnpairingResultStatus.Unpaired or DeviceUnpairingResultStatus.AlreadyUnpaired))
                {
                    reportProblem(null, $"Removal not completed: {result.Status}");
                }
            }
        }
    }

    public void Dispose()
    {
        StopDiscovery();
        AnswerPrompt(false);
    }

    private void Watch(string selector)
    {
        var watcher = DeviceInformation.CreateWatcher(
            selector, [AddressProperty, MajorClassProperty], DeviceInformationKind.AssociationEndpoint);
        watcher.Added += OnAdded;
        watcher.Updated += OnUpdated;
        watcher.Removed += OnRemoved;
        watcher.Start();
        _watchers.Add(watcher);
    }

    private void OnAdded(DeviceWatcher sender, DeviceInformation info) => Change(() => _found[info.Id] = info);

    private void OnUpdated(DeviceWatcher sender, DeviceInformationUpdate update)
    {
        // Updates arrive constantly (signal strength, for example); only a new name changes the list.
        bool hasNewName;
        lock (_gate)
        {
            if (!_found.TryGetValue(update.Id, out var info))
            {
                return;
            }

            var before = info.Name;
            info.Update(update);
            hasNewName = info.Name != before;
        }

        if (hasNewName)
        {
            DiscoveryChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void OnRemoved(DeviceWatcher sender, DeviceInformationUpdate update) => Change(() => _found.Remove(update.Id));

    private void Change(Action change)
    {
        lock (_gate)
        {
            change();
        }

        DiscoveryChanged?.Invoke(this, EventArgs.Empty);
    }

    private async void OnPairingRequested(DeviceInformationCustomPairing sender, DevicePairingRequestedEventArgs e)
    {
        var deferral = e.GetDeferral();
        try
        {
            switch (e.PairingKind)
            {
                case DevicePairingKinds.ConfirmOnly:
                    e.Accept();
                    break;
                case DevicePairingKinds.DisplayPin:
                    Prompted?.Invoke(this, new PairingPrompt(e.DeviceInformation.Name, e.Pin, NeedsAnswer: false));
                    e.Accept();
                    break;
                case DevicePairingKinds.ConfirmPinMatch:
                    // No answer in time means refusal: accepting on its own would defeat the code check.
                    var answer = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    Interlocked.Exchange(ref _answer, answer)?.TrySetResult(false);
                    Prompted?.Invoke(this, new PairingPrompt(e.DeviceInformation.Name, e.Pin, NeedsAnswer: true));
                    if (await answer.Task.WaitAsync(AnswerLimit))
                    {
                        e.Accept();
                    }

                    break;
            }
        }
        catch (Exception exception)
        {
            // async void handler: an exception here would take the app down.
            reportProblem(exception, "Failed to answer the pairing request.");
        }
        finally
        {
            deferral.Complete();
        }
    }

    private static PairingOutcome ToOutcome(DevicePairingResultStatus status) => status switch
    {
        DevicePairingResultStatus.Paired or DevicePairingResultStatus.AlreadyPaired => PairingOutcome.Paired,
        DevicePairingResultStatus.RejectedByHandler
            or DevicePairingResultStatus.PairingCanceled
            or DevicePairingResultStatus.AuthenticationFailure
            or DevicePairingResultStatus.AuthenticationNotAllowed
            or DevicePairingResultStatus.ConnectionRejected
            or DevicePairingResultStatus.AccessDenied => PairingOutcome.Refused,
        DevicePairingResultStatus.RequiredHandlerNotRegistered
            or DevicePairingResultStatus.NoSupportedProfiles
            or DevicePairingResultStatus.ProtectionLevelCouldNotBeMet => PairingOutcome.NotSupported,
        _ => PairingOutcome.Unreachable,
    };

    private static bool IsClassic(DeviceInformation info) => info.Properties.TryGetValue(MajorClassProperty, out var major) && major is not null;

    private static DeviceKind ToKind(DeviceInformation info)
    {
        if (!info.Properties.TryGetValue(MajorClassProperty, out var value) || value is not IConvertible major)
        {
            return DeviceKind.Other;
        }

        return (BluetoothMajorClass)Convert.ToInt32(major, System.Globalization.CultureInfo.InvariantCulture) switch
        {
            BluetoothMajorClass.AudioVideo => DeviceKind.Headphones,
            BluetoothMajorClass.Phone => DeviceKind.Phone,
            _ => DeviceKind.Other,
        };
    }
}
