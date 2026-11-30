using AppBandeja.Core;
using Microsoft.Win32;

namespace AppBandeja.Tray;

/// <summary>Mesmas cores de ui/src/panel.css: a caixa e o painel precisam parecer um objeto só.</summary>
internal sealed record Theme(Color Chassis, Color Raised, Color Ink, Color Quiet, Color Good, Color Medium, Color Low, Color Accent)
{
    private const int GoodBatteryPercent = 50;
    private const string AzulejoLight = "#4f7fb8";
    private const string AzulejoDark = "#8fc1d9";

    public static Theme From(Preferences preferences)
    {
        var isLight = preferences.Theme == ThemeMode.Light
            || (preferences.Theme == ThemeMode.System && IsSystemLight());

        // O azul do azulejo é um par, um tom para cada tema; ver tone() em theme.tsx.
        var accent = Hex(!isLight && preferences.AccentColor == AzulejoLight ? AzulejoDark : preferences.AccentColor);
        return isLight
            ? new Theme(Hex("#f6f1e6"), Hex("#d8cdb6"), Hex("#16294a"), Hex("#4d5a70"), Hex("#14662f"), Hex("#9a5c00"), Hex("#c92626"), accent)
            : new Theme(Hex("#13233a"), Hex("#2a4364"), Hex("#eef4f7"), Hex("#a9bccd"), Hex("#3ddc84"), Hex("#ffc233"), Hex("#ff6b66"), accent);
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
