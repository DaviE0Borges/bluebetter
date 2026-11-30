using System.Globalization;
using Spike.Cli.Audio;

namespace Spike.Cli;

/// <summary>Opções globais da linha de comando; o resto dos argumentos segue como posicional.</summary>
internal sealed record CliOptions(IReadOnlyList<string> Positional, TimeSpan StatusTimeout, AudioRole? Role)
{
    public static readonly TimeSpan DefaultStatusTimeout = TimeSpan.FromSeconds(30);

    public static bool TryParse(string[] args, out CliOptions options, out string? error)
    {
        var positional = new List<string>();
        var timeout = DefaultStatusTimeout;
        AudioRole? role = null;
        error = null;

        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--role")
            {
                role = i + 1 < args.Length ? ParseRole(args[i + 1]) : null;
                if (role is null)
                {
                    options = new CliOptions(positional, timeout, null);
                    error = "--role precisa ser geral ou chamadas.";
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
                options = new CliOptions(positional, timeout, role);
                error = "--timeout precisa de um número de segundos maior que zero.";
                return false;
            }

            timeout = TimeSpan.FromSeconds(seconds);
            i++;
        }

        options = new CliOptions(positional, timeout, role);
        return true;
    }

    private static AudioRole? ParseRole(string value) => value switch
    {
        "geral" => AudioRole.General,
        "chamadas" => AudioRole.Communications,
        _ => null,
    };
}
