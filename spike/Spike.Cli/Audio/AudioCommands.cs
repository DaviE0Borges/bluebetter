namespace Spike.Cli.Audio;

internal static class AudioCommands
{
    private static readonly TimeSpan ConfirmTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan ConfirmInterval = TimeSpan.FromMilliseconds(100);

    public static int List()
    {
        var devices = AudioDevices.List();
        foreach (var flow in Enum.GetValues<AudioFlow>())
        {
            var defaults = Enum.GetValues<AudioRole>().ToDictionary(r => r, r => AudioDevices.GetDefaultId(flow, r));
            Console.WriteLine(flow == AudioFlow.Output ? "SAÍDA" : "MICROFONE");

            foreach (var device in devices.Where(d => d.Flow == flow && d.IsActive))
            {
                var roles = defaults.Where(p => p.Value == device.Id).Select(p => Describe(p.Key)).ToList();
                Console.WriteLine($"  {device.Name}{(roles.Count > 0 ? $"  [{string.Join(", ", roles)}]" : "")}");
                Console.WriteLine($"      {device.Id}");
            }
        }

        return 0;
    }

    public static async Task<int> SetAsync(
        string query, AudioRole? onlyRole, PolicyConfigSettings settings, CancellationToken ct)
    {
        if (Resolve(query) is not { } device)
        {
            return 2;
        }

        Console.WriteLine($"definindo: {device.Name}");

        // Geral e multimídia andam juntos: o Windows muda multimídia ao definir geral.
        AudioRole[] roles = onlyRole switch
        {
            null => Enum.GetValues<AudioRole>(),
            AudioRole.Communications => [AudioRole.Communications],
            _ => [AudioRole.General, AudioRole.Multimedia],
        };

        var failed = false;
        foreach (var target in roles)
        {
            var result = PolicyConfig.SetDefault(device.Id, target, settings);
            var confirmed = result >= 0 && await WaitUntilDefaultAsync(device, target, ct);
            failed |= !confirmed;

            Console.WriteLine($"  {Describe(target)}: {(confirmed
                ? "pronto"
                : $"FALHOU (HRESULT 0x{result:X8}, o padrão não mudou)")}");
        }

        return failed ? 1 : 0;
    }

    /// <summary>Valida antes de mexer em qualquer coisa; explica o motivo quando não dá.</summary>
    private static AudioDevice? Resolve(string query)
    {
        var all = AudioDevices.List();
        if (string.IsNullOrWhiteSpace(query))
        {
            Console.Error.WriteLine("informe o nome ou o id do dispositivo.");
            return null;
        }

        var exact = all.Where(d => Same(d.Id, query) || Same(d.Name, query)).ToList();
        var matches = exact.Count > 0
            ? exact
            : [.. all.Where(d => d.Name.Contains(query, StringComparison.OrdinalIgnoreCase))];
        var active = matches.Where(d => d.IsActive).ToList();

        if (active.Count == 1)
        {
            return active[0];
        }

        Console.Error.WriteLine((matches.Count, active.Count) switch
        {
            (0, _) => $"nenhum dispositivo de áudio corresponde a '{query}'. Veja 'spike audio list'.",
            (_, 0) => $"'{query}' existe, mas não está ativo (desconectado ou desabilitado):",
            _ => $"'{query}' corresponde a {active.Count} dispositivos ativos, use o id:",
        });

        foreach (var d in active.Count > 0 ? active : matches)
        {
            Console.Error.WriteLine($"  {(d.Flow == AudioFlow.Output ? "saída" : "microfone")}  {d.Name}  {d.Id}");
        }

        return null;
    }

    private static async Task<bool> WaitUntilDefaultAsync(AudioDevice device, AudioRole role, CancellationToken ct)
    {
        var deadline = DateTime.UtcNow + ConfirmTimeout;
        while (!Same(AudioDevices.GetDefaultId(device.Flow, role), device.Id))
        {
            if (DateTime.UtcNow >= deadline)
            {
                return false;
            }

            await Task.Delay(ConfirmInterval, ct);
        }

        return true;
    }

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static string Describe(AudioRole role) => role switch
    {
        AudioRole.General => "geral",
        AudioRole.Multimedia => "multimídia",
        AudioRole.Communications => "chamadas",
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, null),
    };
}
