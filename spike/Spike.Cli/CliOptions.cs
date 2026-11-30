using System.Globalization;
using Spike.Cli.Audio;

namespace Spike.Cli;

/// <summary>Global command-line options; the remaining arguments stay positional.</summary>
internal sealed record CliOptions(IReadOnlyList<string> Positional, TimeSpan StatusTimeout, AudioRole? Role, int? Days)
{
    private const int MaxDays = 36500;

    public static readonly TimeSpan DefaultStatusTimeout = TimeSpan.FromSeconds(30);

    public static bool TryParse(string[] args, out CliOptions options, out string? error)
    {
        var positional = new List<string>();
        var timeout = DefaultStatusTimeout;
        AudioRole? role = null;
        int? days = null;
        error = null;

        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--days")
            {
                if (i + 1 >= args.Length
                    || !int.TryParse(args[i + 1], NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
                    || parsed is < 1 or > MaxDays)
                {
                    options = new CliOptions(positional, timeout, role, null);
                    error = $"--days needs a whole number from 1 to {MaxDays}.";
                    return false;
                }

                days = parsed;
                i++;
                continue;
            }

            if (args[i] == "--role")
            {
                role = i + 1 < args.Length ? ParseRole(args[i + 1]) : null;
                if (role is null)
                {
                    options = new CliOptions(positional, timeout, null, days);
                    error = "--role must be general or calls.";
                    return false;
                }

                i++;
                continue;
            }

            if (args[i] != "--timeout")
            {
                positional.Add(args[i]);
                continue;
            }

            if (i + 1 >= args.Length
                || !double.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
                || seconds <= 0)
            {
                options = new CliOptions(positional, timeout, role, days);
                error = "--timeout needs a number of seconds greater than zero.";
                return false;
            }

            timeout = TimeSpan.FromSeconds(seconds);
            i++;
        }

        options = new CliOptions(positional, timeout, role, days);
        return true;
    }

    private static AudioRole? ParseRole(string value) => value switch
    {
        "general" => AudioRole.General,
        "calls" => AudioRole.Communications,
        _ => null,
    };
}
