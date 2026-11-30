using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace BlueBetter.Core;

public enum ThemeMode
{
    System,
    Dark,
    Light,
}

public sealed partial record Preferences(
    ThemeMode Theme,
    string AccentColor,
    string CallsColor,
    int CornerRadius,
    bool ShowPercent,
    int LowBatteryPercent,
    bool HideInFullScreen,
    bool StartWithSystem)
{
    public static readonly Preferences Default =
        new(ThemeMode.Dark, "#4f7fb8", "#d9825f", 22, true, 20, false, false);

    [JsonIgnore]
    public bool IsValid =>
        Enum.IsDefined(Theme)
        && HexColor().IsMatch(AccentColor)
        && HexColor().IsMatch(CallsColor)
        && CornerRadius is >= 0 and <= 28
        && LowBatteryPercent is >= 5 and <= 50;

    [GeneratedRegex(@"\A#[0-9a-f]{6}\z")]
    private static partial Regex HexColor();
}

/// <summary>Starts with the operating system. One implementation per platform.</summary>
public interface IStartup
{
    bool IsEnabled { get; set; }
}

/// <summary>Keeps preferences in a file. An unreadable file falls back to the defaults and is logged.</summary>
public sealed class PreferencesStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false) },
    };

    private readonly string _file;
    private readonly IStartup _startup;
    private readonly Lock _writing = new();
    private Preferences _saved;

    public PreferencesStore(string file, IStartup startup, Action<Exception, string> reportProblem)
    {
        _file = file;
        _startup = startup;
        _saved = Load(file, reportProblem);
    }

    public event EventHandler? Changed;

    /// <summary>Startup always comes from the system: it can be changed outside the app.</summary>
    public Preferences Current => _saved with { StartWithSystem = _startup.IsEnabled };

    public void Save(Preferences preferences)
    {
        if (!preferences.IsValid)
        {
            throw new ArgumentException("Invalid preferences.", nameof(preferences));
        }

        lock (_writing)
        {
            if (_startup.IsEnabled != preferences.StartWithSystem)
            {
                _startup.IsEnabled = preferences.StartWithSystem;
            }

            // Atomic swap: a crash mid-write must not corrupt the file.
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            var temporary = _file + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(preferences, JsonOptions));
            File.Move(temporary, _file, overwrite: true);
            _saved = preferences;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static Preferences Load(string file, Action<Exception, string> reportProblem)
    {
        if (!File.Exists(file))
        {
            return Preferences.Default;
        }

        try
        {
            var loaded = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(file), JsonOptions);
            return loaded is { IsValid: true } ? loaded : throw new InvalidDataException("Preferences out of range.");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
        {
            reportProblem(exception, "Unreadable preferences; using the defaults.");
            return Preferences.Default;
        }
    }
}
