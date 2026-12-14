namespace BlueBetter.Core;

/// <summary>
/// Makes a chosen device the default output when it connects, and gives the default back when it leaves.
/// The default is given back only if the device still held it: a choice the user made meanwhile stays.
/// </summary>
public sealed class SwitchOnConnect(
    IAudioSystem audio,
    IWirelessSystem wireless,
    DeviceControl control,
    DeviceSettingsStore settings,
    TimeProvider clock,
    Action<Exception?, string> reportProblem) : IDisposable
{
    /// <summary>How long a connected device may take to show up as an audio output.</summary>
    public static readonly TimeSpan AudioTimeout = TimeSpan.FromSeconds(60);

    private readonly SemaphoreSlim _oneAtATime = new(1, 1);
    private readonly CancellationTokenSource _closing = new();
    private readonly Dictionary<string, long> _waiting = [];
    private readonly Dictionary<string, Dictionary<AudioUsage, string>> _replaced = [];
    private IReadOnlyList<WirelessDevice> _latest = [];
    private HashSet<string>? _known;

    /// <summary>The connected devices changed. The first call only records what was already connected.</summary>
    public Task UpdateAsync(IReadOnlyList<WirelessDevice> connected)
    {
        Volatile.Write(ref _latest, connected);
        return RunAsync();
    }

    /// <summary>An output appeared, left, or the default moved.</summary>
    public Task AudioChangedAsync() => RunAsync();

    public void Dispose()
    {
        _closing.Cancel();
        _oneAtATime.Dispose();
        _closing.Dispose();
    }

    private async Task RunAsync()
    {
        try
        {
            await _oneAtATime.WaitAsync(_closing.Token);
            try
            {
                await StepAsync(Volatile.Read(ref _latest), _closing.Token);
            }
            finally
            {
                _oneAtATime.Release();
            }
        }
        catch (OperationCanceledException) when (_closing.IsCancellationRequested)
        {
            // The app is closing.
        }
        catch (ObjectDisposedException) when (_closing.IsCancellationRequested)
        {
            // The app closed while this was waiting its turn.
        }
        catch (Exception exception)
        {
            reportProblem(exception, "Failed to switch the default output on connect.");
        }
    }

    private async Task StepAsync(IReadOnlyList<WirelessDevice> connected, CancellationToken ct)
    {
        var ids = connected.Select(d => d.Id).ToHashSet();
        if (_known is null)
        {
            _known = ids;
            return;
        }

        // Read once: a setting changed mid-way applies from the next change on.
        var chosen = settings.Current.SwitchOnConnect;
        foreach (var id in ids.Except(_known).Where(chosen.Contains))
        {
            _waiting[id] = clock.GetTimestamp();
        }

        var left = _known.Except(ids).ToList();
        _known = ids;

        foreach (var id in left)
        {
            _waiting.Remove(id);
            if (_replaced.Remove(id, out var previous))
            {
                await GiveBackAsync(previous, ct);
            }
        }

        var devices = audio.ReadDevices();
        ForgetMovedDefaults(connected, devices);
        foreach (var device in connected.Where(d => _waiting.ContainsKey(d.Id)).ToList())
        {
            await TrySwitchAsync(device, devices, ct);
        }
    }

    private async Task TrySwitchAsync(WirelessDevice device, IReadOnlyList<AudioDevice> devices, CancellationToken ct)
    {
        if (OutputsOf(device, devices).FirstOrDefault() is not { } output)
        {
            if (clock.GetElapsedTime(_waiting[device.Id]) >= AudioTimeout)
            {
                _waiting.Remove(device.Id);
                reportProblem(null, $"{device.Name} connected but never showed up as an audio output.");
            }

            return;
        }

        _waiting.Remove(device.Id);
        var replaced = new Dictionary<AudioUsage, string>();
        foreach (var usage in audio.Usages)
        {
            var previous = devices.FirstOrDefault(d => d.Flow == AudioFlow.Output && d.DefaultFor.Contains(usage));
            var result = await control.SwitchDefaultAsync(output.Id, usage, ct);
            if (result != ChangeResult.Done)
            {
                reportProblem(null, $"Making {device.Name} the default output ({usage}) ended in {result}.");
            }
            else if (previous is not null && previous.Id != output.Id)
            {
                replaced[usage] = previous.Id;
            }
        }

        if (replaced.Count > 0)
        {
            _replaced[device.Id] = replaced;
        }
    }

    /// <summary>
    /// A use the device no longer holds while its output is still there was moved by the user: that choice stays.
    /// When the output is gone, the device is leaving and the system moved the default; that one is given back.
    /// </summary>
    private void ForgetMovedDefaults(IReadOnlyList<WirelessDevice> connected, IReadOnlyList<AudioDevice> devices)
    {
        foreach (var device in connected.Where(d => _replaced.ContainsKey(d.Id)))
        {
            var outputs = OutputsOf(device, devices);
            if (outputs.Count == 0)
            {
                continue;
            }

            var replaced = _replaced[device.Id];
            foreach (var usage in replaced.Keys.Where(u => !outputs.Any(o => o.DefaultFor.Contains(u))).ToList())
            {
                replaced.Remove(usage);
            }

            if (replaced.Count == 0)
            {
                _replaced.Remove(device.Id);
            }
        }
    }

    private async Task GiveBackAsync(Dictionary<AudioUsage, string> previous, CancellationToken ct)
    {
        foreach (var (usage, id) in previous)
        {
            var result = await control.SwitchDefaultAsync(id, usage, ct);
            if (result is not (ChangeResult.Done or ChangeResult.DeviceUnavailable))
            {
                reportProblem(null, $"Giving the default output ({usage}) back ended in {result}.");
            }
        }
    }

    private List<AudioDevice> OutputsOf(WirelessDevice device, IReadOnlyList<AudioDevice> devices) =>
        [.. wireless.FindAudio(device, devices).Where(d => d.Flow == AudioFlow.Output)];
}
