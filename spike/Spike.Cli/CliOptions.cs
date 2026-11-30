using System.Globalization;

namespace Spike.Cli;

/// <summary>Opções globais da linha de comando; o resto dos argumentos segue como posicional.</summary>
internal sealed record CliOptions(IReadOnlyList<string> Positional, TimeSpan StatusTimeout)
{
    public static readonly TimeSpan DefaultStatusTimeout = TimeSpan.FromSeconds(30);

    public static bool TryParse(string[] args, out CliOptions options, out string? error)
    {
        var positional = new List<string>();
        var timeout = DefaultStatusTimeout;
        error = null;

        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] != "--timeout")
            {
                positional.Add(args[i]);
                continue;
            }

            if (i + 1 >= args.Length
                || !double.TryParse(args[i + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
                || seconds <= 0)
            {
                options = new CliOptions(positional, timeout);
                error = "--timeout precisa de um número de segundos maior que zero.";
                return false;
            }

            timeout = TimeSpan.FromSeconds(seconds);
            i++;
        }

        options = new CliOptions(positional, timeout);
        return true;
    }
}
