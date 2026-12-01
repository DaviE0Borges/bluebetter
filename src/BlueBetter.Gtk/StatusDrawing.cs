using System.Globalization;
using BlueBetter.Core;
using BlueBetter.Linux;

namespace BlueBetter.Gtk;

/// <summary>Draws the tray icon: the lowest battery among the connected devices, or the logo when none reports one.</summary>
internal static class StatusDrawing
{
    private const int Size = 64;

    public static StatusContent Create(IReadOnlyList<WirelessDevice> connected, Preferences preferences)
    {
        // Follows the tray, not the panel: trays are dark in most desktops, whatever theme the panel uses.
        var colors = ThemeColors.From(preferences with { Theme = ThemeMode.Dark }, isSystemLight: false);
        var lowest = connected.Where(d => d.BatteryPercent is not null).MinBy(d => d.BatteryPercent)?.BatteryPercent;
        var description = connected.Count == 0
            ? "No device connected"
            : string.Join("\n", connected.Select(d => d.BatteryPercent is { } percent ? $"{d.Name}: {Text(percent)}%" : d.Name));
        return new StatusContent(Draw(lowest, colors, preferences), description);
    }

    private static StatusImage Draw(int? percent, ThemeColors colors, Preferences preferences)
    {
        using var surface = new Cairo.ImageSurface(Cairo.Format.Argb32, Size, Size);
        using var context = new Cairo.Context(surface);
        context.LineCap = Cairo.LineCap.Round;
        context.LineJoin = Cairo.LineJoin.Round;
        if (percent is { } level)
        {
            var color = colors.ForBattery(level, preferences.LowBatteryPercent);
            context.Save();
            if (preferences.ShowPercent)
            {
                // Few trays show text beside an icon, so the number is part of it.
                DrawNumber(context, Text(level), color);
                context.Translate(8, -8);
                context.Scale(0.75, 0.75);
            }

            DrawBattery(context, level, color);
            context.Restore();
        }
        else
        {
            DrawLogo(context, colors);
        }

        surface.Flush();
        return new StatusImage(Size, Size, ToArgb(surface.GetData()));
    }

    private static void DrawBattery(Cairo.Context context, int percent, string color)
    {
        SetColor(context, color);
        context.LineWidth = 5;
        context.Rectangle(5, 17, 48, 30);
        context.Stroke();
        context.Rectangle(57, 26, 4, 12);
        context.Fill();

        // Minimum visible charge: a battery at 1% must not look empty.
        context.Rectangle(11, 23, Math.Max(3, 36 * percent / 100.0), 18);
        context.Fill();
    }

    private static void DrawNumber(Cairo.Context context, string number, string color)
    {
        SetColor(context, color);
        context.SelectFontFace("sans-serif", Cairo.FontSlant.Normal, Cairo.FontWeight.Bold);
        context.SetFontSize(number.Length > 2 ? 28 : 32);
        context.TextExtents(number, out var extents);
        context.MoveTo(((Size - extents.Width) / 2) - extents.XBearing, 61);
        context.ShowText(number);
    }

    private static void DrawLogo(Cairo.Context context, ThemeColors colors)
    {
        SetColor(context, colors.Accent);
        context.LineWidth = 7;
        Trace(context, (38, 12), (51, 22), (42, 32), (51, 42), (38, 52));
        SetColor(context, colors.Ink);
        context.LineWidth = 8;
        Trace(context, (16, 12), (16, 52));
        Trace(context, (16, 12), (35, 22), (16, 32), (35, 42), (16, 52));
    }

    private static void Trace(Cairo.Context context, params (double X, double Y)[] points)
    {
        context.MoveTo(points[0].X, points[0].Y);
        foreach (var (x, y) in points.AsSpan(1))
        {
            context.LineTo(x, y);
        }

        context.Stroke();
    }

    private static void SetColor(Cairo.Context context, string hex) =>
        context.SetSourceRgb(Channel(hex, 1), Channel(hex, 3), Channel(hex, 5));

    private static double Channel(string hex, int start) =>
        int.Parse(hex.AsSpan(start, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;

    /// <summary>Cairo stores premultiplied BGRA; the protocol wants plain ARGB.</summary>
    private static byte[] ToArgb(ReadOnlySpan<byte> bgra)
    {
        var argb = new byte[bgra.Length];
        for (var i = 0; i < bgra.Length; i += 4)
        {
            var alpha = bgra[i + 3];
            argb[i] = alpha;
            for (var channel = 0; channel < 3; channel++)
            {
                argb[i + 1 + channel] = alpha == 0 ? (byte)0 : (byte)Math.Min(255, bgra[i + 2 - channel] * 255 / alpha);
            }
        }

        return argb;
    }

    private static string Text(int value) => value.ToString(CultureInfo.InvariantCulture);
}
