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
            Console.WriteLine(flow == AudioFlow.Output ? "OUTPUT" : "MICROPHONE");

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

        Console.WriteLine($"setting: {device.Name}");

        // General and multimedia go together: Windows changes multimedia when general is set.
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
                ? "done"
                : $"FAILED (HRESULT 0x{result:X8}, the default did not change)")}");
        }

        return failed ? 1 : 0;
    }

    /// <summary>Validates before touching anything; explains why when it cannot.</summary>
    private static AudioDevice? Resolve(string query)
    {
        var all = AudioDevices.List();
        if (string.IsNullOrWhiteSpace(query))
        {
            Console.Error.WriteLine("give the device name or id.");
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
            (0, _) => $"no audio device matches '{query}'. See 'spike audio list'.",
            (_, 0) => $"'{query}' exists but is not active (disconnected or disabled):",
            _ => $"'{query}' matches {active.Count} active devices, use the id:",
        });

        foreach (var d in active.Count > 0 ? active : matches)
        {
            Console.Error.WriteLine($"  {(d.Flow == AudioFlow.Output ? "output" : "microphone")}  {d.Name}  {d.Id}");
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
        AudioRole.General => "general",
        AudioRole.Multimedia => "multimedia",
        AudioRole.Communications => "calls",
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, null),
    };
}
