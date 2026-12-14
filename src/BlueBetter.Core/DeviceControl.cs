namespace BlueBetter.Core;

public enum ChangeResult
{
    Done,
    DeviceUnavailable,
    NotSupported,
    NotConfirmed,
    Refused,
    Unreachable,
    Invalid,
}

/// <summary>Validates, requests the change, and only calls it done once the system confirms it.</summary>
public sealed class DeviceControl(
    IAudioSystem audio, IWirelessSystem wireless, IPairingSystem pairing, TimeProvider clock) : IDisposable
{
    private static readonly TimeSpan SwitchTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan SwitchInterval = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan UnpairTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ConnectionTimeout = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan ConnectionInterval = TimeSpan.FromMilliseconds(500);

    private readonly SemaphoreSlim _oneChangeAtATime = new(1, 1);

    public Task<ChangeResult> SwitchDefaultAsync(string deviceId, AudioUsage usage, CancellationToken ct) =>
        ExclusivelyAsync(async () =>
        {
            if (!audio.Usages.Contains(usage))
            {
                return ChangeResult.NotSupported;
            }

            if (FindAudio(deviceId) is not { } device)
            {
                return ChangeResult.DeviceUnavailable;
            }

            if (device.DefaultFor.Contains(usage))
            {
                return ChangeResult.Done;
            }

            audio.RequestDefault(device, usage);
            return await ConfirmAsync(
                () => Task.FromResult(FindAudio(deviceId)?.DefaultFor.Contains(usage) == true),
                SwitchTimeout, SwitchInterval, ct);
        }, ct);

    public Task<ChangeResult> SetConnectedAsync(string deviceId, bool isConnected, CancellationToken ct) =>
        ExclusivelyAsync(async () =>
        {
            var devices = await wireless.ReadDevicesAsync(ct);
            if (devices.FirstOrDefault(d => d.Id == deviceId) is not { } device)
            {
                return ChangeResult.DeviceUnavailable;
            }

            if (device.IsConnected == isConnected)
            {
                return ChangeResult.Done;
            }

            return device.CanToggle ? await ChangeConnectionAsync(device, isConnected, ct) : ChangeResult.NotSupported;
        }, ct);

    /// <summary>Disconnects and connects again in one go, for a device whose sound got stuck.</summary>
    public Task<ChangeResult> ReconnectAsync(string deviceId, CancellationToken ct) =>
        ExclusivelyAsync(async () =>
        {
            var devices = await wireless.ReadDevicesAsync(ct);
            if (devices.FirstOrDefault(d => d.Id == deviceId) is not { } device)
            {
                return ChangeResult.DeviceUnavailable;
            }

            if (!device.CanToggle)
            {
                return ChangeResult.NotSupported;
            }

            if (device.IsConnected && await ChangeConnectionAsync(device, false, ct) is not ChangeResult.Done and var failed)
            {
                return failed;
            }

            return await ChangeConnectionAsync(device with { IsConnected = false }, true, ct);
        }, ct);

    public Task<ChangeResult> PairAsync(string deviceId, CancellationToken ct) =>
        ExclusivelyAsync(async () =>
        {
            if (pairing.Discovery.Devices.FirstOrDefault(d => d.Id == deviceId) is not { } device)
            {
                return ChangeResult.DeviceUnavailable;
            }

            return await pairing.PairAsync(device, ct) switch
            {
                PairingOutcome.Paired => ChangeResult.Done,
                PairingOutcome.Refused => ChangeResult.Refused,
                PairingOutcome.NotSupported => ChangeResult.NotSupported,
                _ => ChangeResult.Unreachable,
            };
        }, ct);

    public Task<ChangeResult> UnpairAsync(string deviceId, CancellationToken ct) =>
        ExclusivelyAsync(async () =>
        {
            var devices = await wireless.ReadDevicesAsync(ct);
            if (devices.FirstOrDefault(d => d.Id == deviceId) is not { } device)
            {
                return ChangeResult.DeviceUnavailable;
            }

            await pairing.RequestUnpairAsync(device, ct);
            return await ConfirmAsync(
                async () => (await wireless.ReadDevicesAsync(ct)).All(d => d.Id != deviceId),
                UnpairTimeout, ConnectionInterval, ct);
        }, ct);

    public void Dispose() => _oneChangeAtATime.Dispose();

    private async Task<ChangeResult> ChangeConnectionAsync(WirelessDevice device, bool isConnected, CancellationToken ct)
    {
        await wireless.RequestConnectionAsync(device, isConnected, ct);
        return await ConfirmAsync(
            () => wireless.IsSettledAsync(device, isConnected, ct), ConnectionTimeout, ConnectionInterval, ct);
    }

    private AudioDevice? FindAudio(string deviceId) =>
        audio.ReadDevices().FirstOrDefault(d => string.Equals(d.Id, deviceId, StringComparison.OrdinalIgnoreCase));

    private async Task<ChangeResult> ExclusivelyAsync(Func<Task<ChangeResult>> change, CancellationToken ct)
    {
        await _oneChangeAtATime.WaitAsync(ct);
        try
        {
            return await change();
        }
        finally
        {
            _oneChangeAtATime.Release();
        }
    }

    private async Task<ChangeResult> ConfirmAsync(
        Func<Task<bool>> isDone, TimeSpan timeout, TimeSpan interval, CancellationToken ct)
    {
        var startedAt = clock.GetTimestamp();
        while (!await isDone())
        {
            if (clock.GetElapsedTime(startedAt) >= timeout)
            {
                return ChangeResult.NotConfirmed;
            }

            await Task.Delay(interval, clock, ct);
        }

        return ChangeResult.Done;
    }
}
