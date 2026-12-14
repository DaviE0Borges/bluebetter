namespace BlueBetter.Core;

/// <summary>Shows a system notification. One implementation per platform.</summary>
public interface INotifier
{
    void Show(string title, string message);
}

/// <summary>
/// Warns once when a connected device's battery falls below the limit, the same limit that turns it red.
/// It warns again only after the battery has been charged, so readings that bounce around the limit,
/// or a device that reconnects, do not repeat the warning.
/// </summary>
public sealed class LowBatteryAlerts(
    Func<Preferences> preferences, INotifier notifier, Action<Exception, string> reportProblem)
{
    /// <summary>Points above the limit that count as charged.</summary>
    public const int RechargeMargin = 5;

    private readonly HashSet<string> _warned = [];
    private readonly Lock _gate = new();

    public void Check(IReadOnlyList<WirelessDevice> connected)
    {
        var current = preferences();
        if (!current.NotifyLowBattery)
        {
            return;
        }

        List<WirelessDevice> due;
        lock (_gate)
        {
            due = Decide(connected, current.LowBatteryPercent);
        }

        foreach (var device in due)
        {
            try
            {
                notifier.Show($"{device.Name} battery is low", $"{device.BatteryPercent}% left. Charge it soon.");
            }
            catch (Exception exception)
            {
                // A notification that cannot be shown must not stop the device list from updating.
                reportProblem(exception, "The low battery notification could not be shown.");
            }
        }
    }

    private List<WirelessDevice> Decide(IReadOnlyList<WirelessDevice> connected, int lowPercent)
    {
        var due = new List<WirelessDevice>();
        foreach (var device in connected)
        {
            switch (device.BatteryPercent)
            {
                case { } percent when percent < lowPercent:
                    if (_warned.Add(device.Id))
                    {
                        due.Add(device);
                    }

                    break;
                case { } percent when percent >= lowPercent + RechargeMargin:
                    _warned.Remove(device.Id);
                    break;
            }
        }

        return due;
    }
}
