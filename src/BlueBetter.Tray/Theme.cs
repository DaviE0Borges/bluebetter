using BlueBetter.Core;
using Microsoft.Win32;

namespace BlueBetter.Tray;

/// <summary>The shared theme colors in the form WinForms draws with.</summary>
internal sealed class Theme(ThemeColors colors)
{
    public Color Chassis { get; } = Hex(colors.Chassis);

    public Color Raised { get; } = Hex(colors.Raised);

    public Color Ink { get; } = Hex(colors.Ink);

    public Color Quiet { get; } = Hex(colors.Quiet);

    public Color Accent { get; } = Hex(colors.Accent);

    public static Theme From(Preferences preferences) => new(ThemeColors.From(preferences, IsSystemLight()));

    public Color ForBattery(int percent, int lowBatteryPercent) => Hex(colors.ForBattery(percent, lowBatteryPercent));

    private static Color Hex(string value) => ColorTranslator.FromHtml(value);

    private static bool IsSystemLight()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is 1;
    }
}
