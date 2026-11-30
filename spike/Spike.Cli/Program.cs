using Spike.Cli;
using Spike.Cli.Audio;
using Spike.Cli.Battery;
using Spike.Cli.Bluetooth;
using Spike.Cli.Cleanup;

const string Usage = """
    uso: spike <comando>

    comandos:
      bt list                         lista os dispositivos Bluetooth pareados e se estão conectados
      bt connect <nome|endereço>      conecta um dispositivo de áudio pareado (sem parear de novo)
      bt disconnect <nome|endereço>   desconecta um dispositivo de áudio SEM esquecer o pareamento
      battery                         mostra a bateria dos dispositivos pareados
      audio list                      lista saídas e microfones ativos e quais são os padrões
      audio set <nome|id>             define a saída ou o microfone padrão
      cleanup list                    lista dispositivos antigos; não remove nada

    <nome|endereço>: parte do nome (ex.: "jbl") ou o endereço (ex.: AA:BB:CC:DD:EE:FF ou AABBCCDDEEFF)

    opções:
      --timeout <segundos>   quanto esperar o novo estado em connect/disconnect (padrão: 30)
      --days <dias>          em cleanup list, dias sem uso para virar candidato
      --role <papel>         em audio set, muda só o uso geral (inclui multimídia) ou só chamadas
    """;

if (!CliOptions.TryParse(args, out var options, out var optionsError))
{
    Console.Error.WriteLine($"erro: {optionsError}");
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
    Console.Error.WriteLine("cancelado.");
    return 130;
}
catch (Exception ex)
{
    // Protótipo: falha alta e completa, com stack trace, para diagnosticar a API.
    Console.Error.WriteLine($"erro: {ex}");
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
        Console.WriteLine("nenhum dispositivo pareado encontrado.");
        return 0;
    }

    var nameWidth = Math.Max(4, devices.Max(d => d.Name.Length));
    var categoryWidth = Math.Max(4, devices.Max(d => d.Category.Length));

    Console.WriteLine($"{"ESTADO",-11} {"NOME".PadRight(nameWidth)} {"TIPO".PadRight(categoryWidth)} {"TRANSP.",-9} ENDEREÇO");
    foreach (var d in devices)
    {
        var state = d.IsConnected ? "conectado" : "pareado";
        var transport = d.Transport == BluetoothTransport.Classic ? "clássico" : "BLE";
        Console.WriteLine($"{state,-11} {d.Name.PadRight(nameWidth)} {d.Category.PadRight(categoryWidth)} {transport,-9} {d.Address}");
    }

    return 0;
}

static bool RequestConnect(PairedDevice device)
{
    if (device.ContainerId is not { } containerId)
    {
        Console.Error.WriteLine($"o Windows não informou o ContainerId de '{device.Name}'; não dá para achar o áudio dele.");
        return false;
    }

    var results = BluetoothAudioConnector.RequestConnect(containerId);
    if (results.Count == 0)
    {
        Console.Error.WriteLine("nenhum driver de áudio Bluetooth encontrado para esse dispositivo.");
        return false;
    }

    foreach (var r in results)
    {
        var outcome = r.Succeeded ? "ok" : $"FALHOU (HRESULT 0x{r.HResult:X8})";
        Console.WriteLine($"  driver: {outcome}  ← {string.Join(", ", r.EndpointNames)}");
        Console.WriteLine($"          {r.FilterId}");
    }

    return results.Any(r => r.Succeeded);
}

static async Task<int> BluetoothAudioCommandAsync(string query, BluetoothAudioAction action, TimeSpan statusTimeout, CancellationToken ct)
{
    // Áudio Bluetooth (A2DP/HFP) é sempre clássico; BLE fica de fora deste comando.
    var classicDevices = (await PairedDeviceScanner.ScanAsync(ct))
        .Where(d => d.Transport == BluetoothTransport.Classic)
        .ToList();

    var matches = DeviceQuery.Match(classicDevices, query);
    if (matches.Count != 1)
    {
        Console.Error.WriteLine(matches.Count == 0
            ? $"nenhum dispositivo clássico pareado corresponde a '{query}'. Veja 'spike bt list'."
            : $"'{query}' corresponde a {matches.Count} dispositivos, use o endereço:");
        foreach (var m in matches)
        {
            Console.Error.WriteLine($"  {m.Address}  {m.Name}  ({(m.IsConnected ? "conectado" : "pareado")})");
        }

        return 2;
    }

    var device = matches[0];
    var verb = action == BluetoothAudioAction.Connect ? "conectar" : "desconectar";
    Console.WriteLine($"{verb}: {device.Name} ({device.Address}), estado atual: {(device.IsConnected ? "conectado" : "pareado")}");

    if (device.IsConnected == (action == BluetoothAudioAction.Connect))
    {
        Console.WriteLine("já está nesse estado; nenhum comando enviado.");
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

    // O comando é assíncrono no driver: esperamos o Windows refletir o novo estado.
    var expectConnected = action == BluetoothAudioAction.Connect;
    Console.Write($"aguardando ficar {(expectConnected ? "conectado" : "desconectado")}");
    var deadline = DateTime.UtcNow + statusTimeout;
    while (DateTime.UtcNow < deadline)
    {
        var linkReady = await PairedDeviceScanner.IsClassicConnectedAsync(device.Id, ct) == expectConnected;
        var audioReady = !expectConnected || (device.ContainerId is { } id && BluetoothAudioConnector.HasActiveOutput(id));
        if (linkReady && audioReady)
        {
            Console.WriteLine($"\npronto: {device.Name} está {(expectConnected ? "conectado" : "desconectado (pareamento mantido)")}.");
            return 0;
        }

        Console.Write('.');
        await Task.Delay(TimeSpan.FromMilliseconds(500), ct);
    }

    Console.WriteLine($"\no comando foi aceito, mas o dispositivo não ficou pronto em {statusTimeout.TotalSeconds:0}s.");
    Console.WriteLine(expectConnected ? "o dispositivo está ligado e por perto?" : "algum app pode estar segurando a conexão.");
    return 1;
}

int PrintUsage()
{
    Console.Error.WriteLine(Usage);
    return 2;
}
