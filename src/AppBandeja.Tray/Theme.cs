using AppBandeja.Core;
using Microsoft.Win32;

namespace AppBandeja.Tray;

/// <summary>Mesmas cores de ui/src/panel.css: a caixa e o painel precisam parecer um objeto só.</summary>
internal sealed record Theme(Color Chassis, Color Raised, Color Ink, Color Quiet, Color Good, Color Medium, Color Low, Color Accent)
{
    private const int GoodBatteryPercent = 50;

    public static Theme From(Preferences preferences)
    {
        var isLight = preferences.Theme == ThemeMode.Light
            || (preferences.Theme == ThemeMode.System && IsSystemLight());
        var accent = ColorTranslator.FromHtml(preferences.AccentColor);
        return isLight
            ? new Theme(Hex("#f6f4f1"), Hex("#e3dfd9"), Hex("#1d1e23"), Hex("#5a5c66"), Hex("#17803d"), Hex("#a86400"), Hex("#d02828"), accent)
            : new Theme(Hex("#17181c"), Hex("#2b2e37"), Hex("#f4f1ec"), Hex("#a9abb5"), Hex("#3ddc84"), Hex("#ffc233"), Hex("#ff5a5a"), accent);
    }

    public Color ForBattery(int percent, int lowBatteryPercent) =>
        percent < lowBatteryPercent ? Low : percent < Math.Max(GoodBatteryPercent, lowBatteryPercent) ? Medium : Good;

    private static Color Hex(string value) => ColorTranslator.FromHtml(value);

    private static bool IsSystemLight()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("AppsUseLightTheme") is 1;
    }
}
