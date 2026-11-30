using Spike.Cli;
using Spike.Cli.Audio;
using Spike.Cli.Battery;
using Spike.Cli.Bluetooth;
using Spike.Cli.Cleanup;

const string Usage = """
    usage: spike <command>

    commands:
      bt list                         lists paired Bluetooth devices and whether they are connected
      bt connect <name|address>      connects a paired audio device (without pairing again)
      bt disconnect <name|address>   disconnects an audio device WITHOUT forgetting the pairing
      battery                         shows the battery of paired devices
      audio list                      lists active outputs and microphones and which are the defaults
      audio set <name|id>             sets the default output or microphone
      cleanup list                    lists old devices; removes nothing

    <name|address>: part of the name (e.g. "speaker") or the address (e.g. AA:BB:CC:DD:EE:FF or AABBCCDDEEFF)

    options:
      --timeout <seconds>    how long to wait for the new state in connect/disconnect (default: 30)
      --days <days>          in cleanup list, days unused to become a candidate
      --role <role>          in audio set, changes only general (includes multimedia) or only calls
    """;

if (!CliOptions.TryParse(args, out var options, out var optionsError))
{
    Console.Error.WriteLine($"error: {optionsError}");
    return PrintUsage();
}

var statusTimeout = options.StatusTimeout;
args = [.. options.Positional];

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

try
{
    return args switch
    {
        ["bt", "list"] => await BluetoothListAsync(cts.Token),
        ["bt", "connect", var query] => await BluetoothAudioCommandAsync(query, BluetoothAudioAction.Connect, statusTimeout, cts.Token),
        ["bt", "disconnect", var query] => await BluetoothAudioCommandAsync(query, BluetoothAudioAction.Disconnect, statusTimeout, cts.Token),
        ["battery"] => await BatteryAsync(cts.Token),
        ["audio", "list"] => AudioCommands.List(),
        ["audio", "set", var query] => await AudioCommands.SetAsync(
            query, options.Role, (await SpikeSettings.LoadAsync(cts.Token)).PolicyConfig, cts.Token),
        ["cleanup", "list"] => await CleanupCommand.ListAsync(
            (await SpikeSettings.LoadAsync(cts.Token)).Cleanup, options.Days, cts.Token),
        _ => PrintUsage(),
    };
}
catch (OperationCanceledException)
{
    Console.Error.WriteLine("canceled.");
    return 130;
}
catch (Exception ex)
{
    // Prototype: fails loudly, with a full stack trace, to diagnose the API.
    Console.Error.WriteLine($"error: {ex}");
    return 1;
}

static async Task<int> BatteryAsync(CancellationToken ct)
{
    var settings = await SpikeSettings.LoadAsync(ct);
    return await BatteryCommand.RunAsync([new PnpBatteryProvider(settings.Battery), new GattBatteryProvider()], ct);
}

static async Task<int> BluetoothListAsync(CancellationToken ct)
{
    var devices = await PairedDeviceScanner.ScanAsync(ct);
    if (devices.Count == 0)
    {
        Console.WriteLine("no paired device found.");
        return 0;
    }

    var nameWidth = Math.Max(4, devices.Max(d => d.Name.Length));
    var categoryWidth = Math.Max(4, devices.Max(d => d.Category.Length));

    Console.WriteLine($"{"STATE",-11} {"NAME".PadRight(nameWidth)} {"KIND".PadRight(categoryWidth)} {"LINK",-9} ADDRESS");
    foreach (var d in devices)
    {
        var state = d.IsConnected ? "connected" : "paired";
        var transport = d.Transport == BluetoothTransport.Classic ? "classic" : "BLE";
        Console.WriteLine($"{state,-11} {d.Name.PadRight(nameWidth)} {d.Category.PadRight(categoryWidth)} {transport,-9} {d.Address}");
    }

    return 0;
}

static bool RequestConnect(PairedDevice device)
{
    if (device.ContainerId is not { } containerId)
    {
        Console.Error.WriteLine($"Windows did not report the ContainerId of '{device.Name}'; its audio cannot be found.");
        return false;
    }

    var results = BluetoothAudioConnector.RequestConnect(containerId);
    if (results.Count == 0)
    {
        Console.Error.WriteLine("no Bluetooth audio driver found for that device.");
        return false;
    }

    foreach (var r in results)
    {
        var outcome = r.Succeeded ? "ok" : $"FAILED (HRESULT 0x{r.HResult:X8})";
        Console.WriteLine($"  driver: {outcome}  ← {string.Join(", ", r.EndpointNames)}");
        Console.WriteLine($"          {r.FilterId}");
    }

    return results.Any(r => r.Succeeded);
}

static async Task<int> BluetoothAudioCommandAsync(string query, BluetoothAudioAction action, TimeSpan statusTimeout, CancellationToken ct)
{
    // Bluetooth audio (A2DP/HFP) is always classic; BLE is left out of this command.
    var classicDevices = (await PairedDeviceScanner.ScanAsync(ct))
        .Where(d => d.Transport == BluetoothTransport.Classic)
        .ToList();

    var matches = DeviceQuery.Match(classicDevices, query);
    if (matches.Count != 1)
    {
        Console.Error.WriteLine(matches.Count == 0
            ? $"no paired classic device matches '{query}'. See 'spike bt list'."
            : $"'{query}' matches {matches.Count} devices, use the address:");
        foreach (var m in matches)
        {
            Console.Error.WriteLine($"  {m.Address}  {m.Name}  ({(m.IsConnected ? "connected" : "paired")})");
        }

        return 2;
    }

    var device = matches[0];
    var verb = action == BluetoothAudioAction.Connect ? "connect" : "disconnect";
    Console.WriteLine($"{verb}: {device.Name} ({device.Address}), current state: {(device.IsConnected ? "connected" : "paired")}");

    if (device.IsConnected == (action == BluetoothAudioAction.Connect))
    {
        Console.WriteLine("already in that state; no command sent.");
        return 0;
    }

    if (action == BluetoothAudioAction.Disconnect)
    {
        var settings = await SpikeSettings.LoadAsync(ct);
        BluetoothLink.Disconnect(device, settings.Bluetooth);
    }
    else if (!RequestConnect(device))
    {
        return 1;
    }

    // The command is asynchronous in the driver: wait for Windows to reflect the new state.
    var expectConnected = action == BluetoothAudioAction.Connect;
    Console.Write($"waiting until {(expectConnected ? "connected" : "disconnected")}");
    var deadline = DateTime.UtcNow + statusTimeout;
    while (DateTime.UtcNow < deadline)
    {
        var linkReady = await PairedDeviceScanner.IsClassicConnectedAsync(device.Id, ct) == expectConnected;
        var audioReady = !expectConnected || (device.ContainerId is { } id && BluetoothAudioConnector.HasActiveOutput(id));
        if (linkReady && audioReady)
        {
            Console.WriteLine($"\ndone: {device.Name} is {(expectConnected ? "connected" : "disconnected (pairing kept)")}.");
            return 0;
        }

        Console.Write('.');
        await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
    }

    Console.WriteLine($"\nthe command was accepted, but the device was not ready within {statusTimeout.TotalSeconds:0}s.");
    Console.WriteLine(expectConnected ? "is the device on and nearby?" : "some app may be holding the connection.");
    return 1;
}

int PrintUsage()
{
    Console.Error.WriteLine(Usage);
    return 2;
}
