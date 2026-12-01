namespace BlueBetter.Core;

/// <summary>Same colors as ui/src/panel.css: what is drawn outside the panel must look like one object with it.</summary>
public sealed record ThemeColors(
    string Chassis, string Raised, string Ink, string Quiet, string Good, string Medium, string Low, string Accent)
{
    private const int GoodBatteryPercent = 50;
    private const string AzulejoLight = "#4f7fb8";
    private const string AzulejoDark = "#8fc1d9";

    public static ThemeColors From(Preferences preferences, bool isSystemLight)
    {
        var isLight = preferences.Theme == ThemeMode.Light || (preferences.Theme == ThemeMode.System && isSystemLight);

        // The azulejo blue is a pair, one tone per theme; see tone() in theme.tsx.
        var accent = !isLight && preferences.AccentColor == AzulejoLight ? AzulejoDark : preferences.AccentColor;
        return isLight
            ? new ThemeColors("#f6f1e6", "#d8cdb6", "#16294a", "#4d5a70", "#14662f", "#9a5c00", "#c92626", accent)
            : new ThemeColors("#13233a", "#2a4364", "#eef4f7", "#a9bccd", "#3ddc84", "#ffc233", "#ff6b66", accent);
    }

    public string ForBattery(int percent, int lowBatteryPercent) =>
        percent < lowBatteryPercent ? Low : percent < Math.Max(GoodBatteryPercent, lowBatteryPercent) ? Medium : Good;
}
