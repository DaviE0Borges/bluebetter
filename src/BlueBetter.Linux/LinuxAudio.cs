using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using BlueBetter.Core;

namespace BlueBetter.Linux;

/// <summary>Audio through pactl, which speaks to both PipeWire and PulseAudio.</summary>
public sealed class LinuxAudio : IAudioSystem, IDisposable
{
    private static readonly TimeSpan CommandLimit = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };

    private readonly string _pactl;
    private readonly Action<Exception?, string> _reportProblem;
    private readonly CancellationTokenSource _closing = new();

    public LinuxAudio(Action<Exception?, string> reportProblem, string pactl = "pactl")
    {
        _pactl = pactl;
        _reportProblem = reportProblem;
        _ = Task.Run(WatchAsync);
    }

    public event EventHandler? Changed;

    /// <summary>Linux has a single default per direction, with none set apart for calls.</summary>
    public IReadOnlyList<AudioUsage> Usages { get; } = [AudioUsage.General];

    public IReadOnlyList<AudioDevice> ReadDevices()
    {
        try
        {
            return Read();
        }
        catch (Exception exception) when (exception is InvalidOperationException or TimeoutException)
        {
            // Audio may start after the app does; that must not take the Bluetooth half of the panel with it.
            _reportProblem(exception, "Audio cannot be read.");
            return [];
        }
    }

    private List<AudioDevice> Read()
    {
        var server = Query<Server>("info");
        return
        [
            .. Query<List<Endpoint>>("list", "sinks")
                .Select(e => ToDevice(e, AudioFlow.Output, server.DefaultSinkName)),
            .. Query<List<Endpoint>>("list", "sources")
                .Where(e => !e.IsMonitor)
                .Select(e => ToDevice(e, AudioFlow.Input, server.DefaultSourceName)),
        ];
    }

    public void RequestDefault(AudioDevice device, AudioUsage usage) =>
        Run(device.Flow == AudioFlow.Output ? "set-default-sink" : "set-default-source", device.Id);

    public void Dispose() => _closing.Cancel();

    /// <summary>Both servers put the device's address in the name of its output, with underscores.</summary>
    internal bool HasOutputOf(string address)
    {
        var key = address.Replace(':', '_');
        return key.Length > 0
            && ReadDevices().Any(d => d.Flow == AudioFlow.Output && d.Id.Contains(key, StringComparison.OrdinalIgnoreCase));
    }

    private static AudioDevice ToDevice(Endpoint endpoint, AudioFlow flow, string? defaultName) => new(
        endpoint.Name,
        string.IsNullOrWhiteSpace(endpoint.Description) ? endpoint.Name : endpoint.Description,
        flow,
        endpoint.Name == defaultName ? [AudioUsage.General] : []);

    private T Query<T>(params string[] arguments) =>
        JsonSerializer.Deserialize<T>(Run(["--format=json", .. arguments]), JsonOptions)
        ?? throw new InvalidDataException("pactl answered with nothing.");

    private string Run(params string[] arguments)
    {
        using var process = Start(arguments);
        var output = process.StandardOutput.ReadToEndAsync();
        var errors = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(CommandLimit))
        {
            process.Kill();
            throw new TimeoutException("pactl did not answer.");
        }

        return process.ExitCode == 0
            ? output.GetAwaiter().GetResult()
            : throw new InvalidOperationException($"pactl failed: {errors.GetAwaiter().GetResult().Trim()}");
    }

    private Process Start(params string[] arguments)
    {
        // Arguments go one by one, never through a shell: device names come from outside.
        var start = new ProcessStartInfo(_pactl, arguments) { RedirectStandardOutput = true, RedirectStandardError = true };

        // pactl writes invalid JSON numbers in locales that use a decimal comma.
        start.Environment["LC_ALL"] = "C.UTF-8";
        try
        {
            return Process.Start(start) ?? throw new InvalidOperationException("pactl did not start.");
        }
        catch (Win32Exception exception)
        {
            throw new InvalidOperationException("pactl was not found. Install libpulse.", exception);
        }
    }

    /// <summary>pactl ends when the audio server restarts, so it is started again.</summary>
    private async Task WatchAsync()
    {
        while (!_closing.IsCancellationRequested)
        {
            try
            {
                await WatchOnceAsync(_closing.Token);
                await Task.Delay(RetryDelay, _closing.Token);
            }
            catch (OperationCanceledException) when (_closing.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                _reportProblem(exception, "Audio changes cannot be watched; they show up when the panel opens.");
                return;
            }
        }
    }

    private async Task WatchOnceAsync(CancellationToken ct)
    {
        using var process = Start("subscribe");
        try
        {
            // What happened before watching began, such as the server starting, would otherwise go unseen.
            Changed?.Invoke(this, EventArgs.Empty);
            while (await process.StandardOutput.ReadLineAsync(ct) is { } line)
            {
                // Streams starting and stopping (sink-input, client) do not change the devices.
                if (line.Contains(" on server", StringComparison.Ordinal)
                    || line.Contains(" on sink #", StringComparison.Ordinal)
                    || line.Contains(" on source #", StringComparison.Ordinal)
                    || line.Contains(" on card #", StringComparison.Ordinal))
                {
                    Changed?.Invoke(this, EventArgs.Empty);
                }
            }
        }
        finally
        {
            if (!process.HasExited)
            {
                process.Kill();
            }
        }
    }

    private sealed record Server(string? DefaultSinkName, string? DefaultSourceName);

    private sealed record Endpoint(string Name, string? Description, Dictionary<string, string>? Properties)
    {
        /// <summary>A monitor is a copy of an output, not a microphone.</summary>
        public bool IsMonitor =>
            Properties?.GetValueOrDefault("device.class") == "monitor" || Name.EndsWith(".monitor", StringComparison.Ordinal);
    }
}
