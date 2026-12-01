using System.Diagnostics;
using BlueBetter.Core;
using Xunit;

namespace BlueBetter.Linux.Tests;

internal static class Pactl
{
    public static string Run(params string[] arguments)
    {
        using var process = Process.Start(new ProcessStartInfo("pactl", arguments) { RedirectStandardOutput = true })!;
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        Assert.Equal(0, process.ExitCode);
        return output.Trim();
    }
}

/// <summary>Against a real PulseAudio with outputs "one" and "two" and the microphone "mic": see build/linux/test.sh.</summary>
public sealed class AudioTests : IDisposable
{
    private readonly List<string> _problems = [];
    private readonly LinuxAudio _audio;

    public AudioTests()
    {
        Pactl.Run("set-default-sink", "one");
        _audio = new LinuxAudio((exception, problem) => _problems.Add($"{problem} {exception}"));
    }

    public void Dispose() => _audio.Dispose();

    [Fact]
    public void ListsOutputsAndMicrophonesWithoutMonitors()
    {
        var devices = _audio.ReadDevices();
        Assert.Equal(["one", "two"], devices.Where(d => d.Flow == AudioFlow.Output).Select(d => d.Id).Order());
        Assert.Equal(["mic"], devices.Where(d => d.Flow == AudioFlow.Input).Select(d => d.Id));
        Assert.Equal("Output one", devices.Single(d => d.Id == "one").Name);
    }

    [Fact]
    public async Task SwitchesAndConfirmsTheDefault()
    {
        using var bluez = await Bluez.ConnectAsync((_, _) => { });
        using var pairing = new LinuxPairing(bluez, (_, _) => { });
        using var control = new DeviceControl(
            _audio, new LinuxWireless(bluez, _audio, (_, _) => { }), pairing, TimeProvider.System);

        Assert.Equal(ChangeResult.Done, await control.SwitchDefaultAsync("two", AudioUsage.General, default));
        Assert.Equal("two", Pactl.Run("get-default-sink"));
        Assert.Equal(ChangeResult.NotSupported, await control.SwitchDefaultAsync("one", AudioUsage.Communications, default));
        Assert.Equal(ChangeResult.DeviceUnavailable, await control.SwitchDefaultAsync("nope", AudioUsage.General, default));
        Assert.Equal("two", Pactl.Run("get-default-sink"));
    }

    [Fact]
    public async Task ReportsADefaultChangedElsewhere()
    {
        var changes = 0;
        _audio.Changed += (_, _) => Interlocked.Increment(ref changes);
        await Task.Delay(500);
        Pactl.Run("set-default-sink", "two");
        Assert.True(await Wait.UntilAsync(() => changes > 0));
    }

    [Theory]
    [InlineData("--help")]
    [InlineData("$(touch /tmp/bluebetter-injected)")]
    [InlineData("; touch /tmp/bluebetter-injected")]
    public void TreatsDeviceNamesAsDataOnly(string name)
    {
        try
        {
            _audio.RequestDefault(new AudioDevice(name, name, AudioFlow.Output, []), AudioUsage.General);
        }
        catch (InvalidOperationException)
        {
            // Refusing is fine; running it is not.
        }

        Assert.False(File.Exists("/tmp/bluebetter-injected"));
        Assert.Equal("one", Pactl.Run("get-default-sink"));
    }

    [Fact]
    public void SaysSoWhenPactlIsMissing()
    {
        var problems = new System.Collections.Concurrent.ConcurrentBag<string>();
        using var audio = new LinuxAudio((exception, _) => problems.Add(exception!.Message), pactl: "/nowhere/pactl");
        Assert.Empty(audio.ReadDevices());
        Assert.Contains(problems, p => p.Contains("libpulse", StringComparison.Ordinal));
        Assert.Throws<InvalidOperationException>(
            () => audio.RequestDefault(new AudioDevice("one", "one", AudioFlow.Output, []), AudioUsage.General));
    }

    [Fact]
    public void SurvivesTheAudioServerBeingAway()
    {
        var before = Environment.GetEnvironmentVariable("PULSE_SERVER");
        Environment.SetEnvironmentVariable("PULSE_SERVER", "unix:/nowhere");
        try
        {
            Assert.Empty(_audio.ReadDevices());
            Assert.Contains(_problems, p => p.Contains("Audio cannot be read", StringComparison.Ordinal));
        }
        finally
        {
            Environment.SetEnvironmentVariable("PULSE_SERVER", before);
        }

        Assert.NotEmpty(_audio.ReadDevices());
    }

    [Fact]
    public void AsksForNumbersWithoutADecimalComma()
    {
        var script = Path.GetTempFileName();
        File.WriteAllLines(script,
        [
            "#!/bin/sh",
            """[ "$LC_ALL" = C.UTF-8 ] || { echo '{"balance":0,00}'; exit; }""",
            """if [ "$2" = info ]; then echo '{}'; else echo '[]'; fi""",
        ]);
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        using var audio = new LinuxAudio((_, _) => { }, script);
        Assert.Empty(audio.ReadDevices());
        File.Delete(script);
    }
}

public sealed class StartupTests : IDisposable
{
    private readonly string _config = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());

    private string Entry => Path.Combine(_config, "autostart", "bluebetter.desktop");

    public void Dispose()
    {
        if (Directory.Exists(_config))
        {
            Directory.Delete(_config, recursive: true);
        }
    }

    [Fact]
    public void TurnsOnAndOff()
    {
        var startup = new LinuxStartup(_config, "/usr/bin/bluebetter") { IsEnabled = true };
        Assert.True(startup.IsEnabled);
        Assert.Contains("Exec=\"/usr/bin/bluebetter\" --background", File.ReadAllLines(Entry));

        startup.IsEnabled = false;
        Assert.False(File.Exists(Entry));
    }

    [Fact]
    public void LeavesAnotherCopyAlone()
    {
        _ = new LinuxStartup(_config, "/opt/other/bluebetter") { IsEnabled = true };
        var startup = new LinuxStartup(_config, "/usr/bin/bluebetter");
        Assert.False(startup.IsEnabled);

        startup.IsEnabled = false;
        Assert.True(File.Exists(Entry));
    }

    [Theory]
    [InlineData("/a b/bluebetter", "Exec=\"/a b/bluebetter\" --background")]
    [InlineData("/a%b/x", "Exec=\"/a%%b/x\" --background")]
    [InlineData("/a\"$`b", @"Exec=""/a\\""\\$\\`b"" --background")]
    [InlineData(@"/a\b", @"Exec=""/a\\\\b"" --background")]
    public void QuotesThePath(string executable, string expected)
    {
        _ = new LinuxStartup(_config, executable) { IsEnabled = true };
        Assert.Contains(expected, File.ReadAllLines(Entry));
    }
}

public sealed class PanelFilesTests : IDisposable
{
    private readonly string _base = Directory.CreateTempSubdirectory().FullName;
    private readonly PanelFiles _files;

    public PanelFilesTests()
    {
        Directory.CreateDirectory(Path.Combine(_base, "ui", "assets"));
        Directory.CreateDirectory(Path.Combine(_base, "ui-other"));
        File.WriteAllText(Path.Combine(_base, "ui", "index.html"), "page");
        File.WriteAllText(Path.Combine(_base, "ui", "assets", "a b.js"), "script");
        File.WriteAllText(Path.Combine(_base, "ui", "notes.txt"), "no");
        File.WriteAllText(Path.Combine(_base, "ui", "empty.js"), "");
        File.WriteAllText(Path.Combine(_base, "secret.js"), "no");
        File.WriteAllText(Path.Combine(_base, "ui-other", "x.js"), "no");
        File.CreateSymbolicLink(Path.Combine(_base, "ui", "link.js"), Path.Combine(_base, "secret.js"));
        _files = new PanelFiles(Path.Combine(_base, "ui"));
    }

    public void Dispose() => Directory.Delete(_base, recursive: true);

    [Theory]
    [InlineData("/index.html", "text/html")]
    [InlineData("/assets/a%20b.js", "text/javascript")]
    [InlineData("/assets/../index.html", "text/html")]
    public void ServesThePanel(string path, string contentType) => Assert.Equal(contentType, _files.Read(path)?.ContentType);

    [Theory]
    [InlineData("/../secret.js")]
    [InlineData("/..%2fsecret.js")]
    [InlineData("/%2e%2e/secret.js")]
    [InlineData("/assets/../../secret.js")]
    [InlineData("/../ui-other/x.js")]
    [InlineData("//etc/passwd")]
    [InlineData("/link.js")]
    [InlineData("/notes.txt")]
    [InlineData("/missing.js")]
    [InlineData("/empty.js")]
    [InlineData("/")]
    [InlineData("")]
    public void ServesNothingElse(string path) => Assert.Null(_files.Read(path));
}
