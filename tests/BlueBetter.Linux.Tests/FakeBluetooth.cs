using System.Diagnostics;
using Tmds.DBus.Protocol;
using Xunit;

// Every test talks to the one bus named by DBUS_SYSTEM_BUS_ADDRESS.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace BlueBetter.Linux.Tests;

/// <summary>Starts fake_bluez.py for one test and commands it. Needs a private bus: see build/linux/test.sh.</summary>
internal sealed class FakeBluetooth : IDisposable
{
    public const string Headset = "AA:BB:CC:00:00:01";
    public const string Mouse = "AA:BB:CC:00:00:02";
    public const string Nearby = "AA:BB:CC:00:00:03";

    private readonly DBusConnection _connection = new(DBusAddress.System!);
    private Process _process;

    private FakeBluetooth() => _process = StartProcess();

    public List<string> Problems { get; } = [];

    public static string PathOf(string address) => $"/org/bluez/hci0/dev_{address.Replace(':', '_')}";

    public static async Task<FakeBluetooth> StartAsync()
    {
        var fake = new FakeBluetooth();
        await fake._connection.ConnectAsync();
        await fake.AddAsync(Headset, "Headset", "audio-headset", paired: true, connected: false);
        await fake.AddAsync(Mouse, "Mouse", "input-mouse", paired: true, connected: true);
        return fake;
    }

    public void Report(Exception? exception, string problem)
    {
        lock (Problems)
        {
            Problems.Add($"{problem} {exception?.Message}");
        }
    }

    public Task AddAsync(string address, string name, string icon, bool paired = false, bool connected = false, bool nearby = false)
    {
        using var writer = Call("Add", "sssbbb");
        writer.WriteString(address);
        writer.WriteString(name);
        writer.WriteString(icon);
        writer.WriteBool(paired);
        writer.WriteBool(connected);
        writer.WriteBool(nearby);
        return _connection.CallMethodAsync(writer.CreateMessage());
    }

    public Task ModeAsync(string address, string mode)
    {
        using var writer = Call("Mode", "ss");
        writer.WriteString(address);
        writer.WriteString(mode);
        return _connection.CallMethodAsync(writer.CreateMessage());
    }

    public Task BatteryAsync(string address, byte percent)
    {
        using var writer = Call("Battery", "sy");
        writer.WriteString(address);
        writer.WriteByte(percent);
        return _connection.CallMethodAsync(writer.CreateMessage());
    }

    public Task PowerAsync(bool isOn)
    {
        using var writer = Call("Power", "b");
        writer.WriteBool(isOn);
        return _connection.CallMethodAsync(writer.CreateMessage());
    }

    public Task AddAdapterAsync()
    {
        using var writer = Call("AddAdapter", null);
        return _connection.CallMethodAsync(writer.CreateMessage());
    }

    public Task<string> StateAsync(string path, string name)
    {
        using var writer = Call("State", "ss");
        writer.WriteString(path);
        writer.WriteString(name);
        return _connection.CallMethodAsync(writer.CreateMessage(), (message, _) => message.GetBodyReader().ReadString());
    }

    public Task<string[]> LogAsync()
    {
        using var writer = Call("Log", null);
        return _connection.CallMethodAsync(writer.CreateMessage(), (message, _) => message.GetBodyReader().ReadArrayOfString());
    }

    public Task<bool> HasAgentAsync()
    {
        using var writer = Call("HasAgent", null);
        return _connection.CallMethodAsync(writer.CreateMessage(), (message, _) => message.GetBodyReader().ReadBool());
    }

    public void Crash()
    {
        _process.Kill();
        _process.WaitForExit();
    }

    public void Restart() => _process = StartProcess();

    public void Dispose()
    {
        if (!_process.HasExited)
        {
            Crash();
        }

        _process.Dispose();
        _connection.Dispose();
    }

    private static Process StartProcess()
    {
        var process = Process.Start(new ProcessStartInfo("python3", [Path.Combine(AppContext.BaseDirectory, "fake_bluez.py")])
        {
            RedirectStandardOutput = true,
        })!;
        Assert.Equal("ready", process.StandardOutput.ReadLine());
        return process;
    }

    private MessageWriter Call(string member, string? signature)
    {
        var writer = _connection.GetMessageWriter();
        writer.WriteMethodCallHeader("org.bluez", "/org/bluez", "org.bluebetter.Fake", member, signature);
        return writer;
    }
}

internal static class Wait
{
    public static async Task<bool> UntilAsync(Func<bool> condition, int limitMs = 5000)
    {
        for (var waited = 0; waited < limitMs; waited += 25)
        {
            if (condition())
            {
                return true;
            }

            await Task.Delay(25);
        }

        return condition();
    }
}
