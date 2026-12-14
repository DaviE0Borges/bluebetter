using System.Text.Json;

namespace BlueBetter.Core;

/// <summary>What the user chose for each paired device, by device id.</summary>
/// <param name="Names">Names given in BlueBetter; the system keeps its own.</param>
/// <param name="SwitchOnConnect">Devices that become the default output when they connect.</param>
public sealed record DeviceSettings(IReadOnlyDictionary<string, string> Names, IReadOnlyList<string> SwitchOnConnect)
{
    public const int MaxNameLength = 40;

    /// <summary>
    /// Audio endpoints left out of the panel, by endpoint id. Only the panel hides them: the system and
    /// switch on connect still use them. Kept when the endpoint leaves, so it comes back hidden.
    /// Not in the constructor, so a file written before it existed still loads.
    /// </summary>
    public IReadOnlyList<string> HiddenAudio { get; init; } = [];

    public static readonly DeviceSettings Empty = new(new Dictionary<string, string>(), []);

    /// <summary>The panel trims the name before sending it, so spaces around it are refused, not fixed.</summary>
    public static bool IsValidName(string name) =>
        name.Length is >= 1 and <= MaxNameLength && name == name.Trim() && !name.Any(char.IsControl);

    internal bool IsValid => Names.Values.All(IsValidName);
}

/// <summary>Keeps the device settings in a file of their own, apart from the look, which the panel saves whole.</summary>
public sealed class DeviceSettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    private readonly string _file;
    private readonly Lock _writing = new();

    public DeviceSettingsStore(string file, Action<Exception, string> reportProblem)
    {
        _file = file;
        Current = Load(file, reportProblem);
    }

    public event EventHandler? Changed;

    public DeviceSettings Current { get; private set; }

    /// <param name="name">Null brings back the name the system gives it.</param>
    public void Rename(string deviceId, string? name)
    {
        if (name is not null && !DeviceSettings.IsValidName(name))
        {
            throw new ArgumentException("Invalid device name.", nameof(name));
        }

        Save(settings =>
        {
            var names = new Dictionary<string, string>(settings.Names);
            if (name is null)
            {
                names.Remove(deviceId);
            }
            else
            {
                names[deviceId] = name;
            }

            return settings with { Names = names };
        });
    }

    public void SetSwitchOnConnect(string deviceId, bool isOn) =>
        Save(settings => settings with
        {
            SwitchOnConnect = isOn
                ? [.. settings.SwitchOnConnect.Append(deviceId).Distinct()]
                : [.. settings.SwitchOnConnect.Where(id => id != deviceId)],
        });

    public void SetAudioHidden(string audioId, bool isHidden) =>
        Save(settings => settings with
        {
            HiddenAudio = isHidden
                ? [.. settings.HiddenAudio.Append(audioId).Distinct()]
                : [.. settings.HiddenAudio.Where(id => id != audioId)],
        });

    /// <summary>A removed device may come back with the same id; it starts over.</summary>
    public void Forget(string deviceId)
    {
        if (Current.Names.ContainsKey(deviceId) || Current.SwitchOnConnect.Contains(deviceId))
        {
            Save(settings => settings with
            {
                Names = settings.Names.Where(n => n.Key != deviceId).ToDictionary(),
                SwitchOnConnect = [.. settings.SwitchOnConnect.Where(id => id != deviceId)],
            });
        }
    }

    private void Save(Func<DeviceSettings, DeviceSettings> change)
    {
        lock (_writing)
        {
            var changed = change(Current);
            JsonFile.Write(_file, changed, JsonOptions);
            Current = changed;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static DeviceSettings Load(string file, Action<Exception, string> reportProblem)
    {
        if (!File.Exists(file))
        {
            return DeviceSettings.Empty;
        }

        try
        {
            var loaded = JsonSerializer.Deserialize<DeviceSettings>(File.ReadAllText(file), JsonOptions);
            return loaded is { IsValid: true } ? loaded : throw new InvalidDataException("Device settings out of range.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            reportProblem(exception, "Unreadable device settings; starting without them.");
            return DeviceSettings.Empty;
        }
    }
}

/// <summary>Shows the names the user gave everywhere devices appear: panel, taskbar, tray and notifications.</summary>
public sealed class NamedWireless(IWirelessSystem system, DeviceSettingsStore settings) : IWirelessSystem
{
    public async Task<IReadOnlyList<WirelessDevice>> ReadDevicesAsync(CancellationToken ct)
    {
        var names = settings.Current.Names;
        return
        [
            .. (await system.ReadDevicesAsync(ct))
                .Select(d => names.TryGetValue(d.Id, out var name) ? d with { Name = name } : d)
                .OrderByDescending(d => d.IsConnected)
                .ThenBy(d => d.Name, StringComparer.CurrentCulture),
        ];
    }

    public Task RequestConnectionAsync(WirelessDevice device, bool isConnected, CancellationToken ct) =>
        system.RequestConnectionAsync(device, isConnected, ct);

    public Task<bool> IsSettledAsync(WirelessDevice device, bool isConnected, CancellationToken ct) =>
        system.IsSettledAsync(device, isConnected, ct);

    public IReadOnlyList<AudioDevice> FindAudio(WirelessDevice device, IReadOnlyList<AudioDevice> audio) =>
        system.FindAudio(device, audio);
}
