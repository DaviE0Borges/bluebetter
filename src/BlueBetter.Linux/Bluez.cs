using BlueBetter.Core;
using Tmds.DBus.Protocol;

namespace BlueBetter.Linux;

/// <summary>One Bluetooth device as BlueZ describes it.</summary>
internal sealed record BluezDevice(string Path, string Adapter, IReadOnlyDictionary<string, VariantValue> Properties, int? Battery)
{
    public string? Name => Text("Name");

    public string Alias => Text("Alias") ?? Text("Address") ?? Path;

    public string Address => Text("Address") ?? "";

    public bool IsPaired => Flag("Paired");

    public bool IsConnected => Flag("Connected");

    /// <summary>Only devices heard during a search have a signal strength.</summary>
    public bool IsInRange => Properties.ContainsKey("RSSI");

    public bool IsAudio => Icon.StartsWith("audio-", StringComparison.Ordinal);

    /// <summary>Icon names come from the freedesktop naming BlueZ follows.</summary>
    public DeviceKind Kind => Icon switch
    {
        "audio-headset" or "audio-headphones" => DeviceKind.Headphones,
        _ when IsAudio => DeviceKind.Speaker,
        "input-mouse" or "input-tablet" => DeviceKind.Mouse,
        "input-keyboard" => DeviceKind.Keyboard,
        "input-gaming" => DeviceKind.Gamepad,
        "phone" => DeviceKind.Phone,
        _ => DeviceKind.Other,
    };

    private string Icon => Text("Icon") ?? "";

    private string? Text(string name) =>
        Properties.TryGetValue(name, out var value) && value.Type == VariantValueType.String ? value.GetString() : null;

    private bool Flag(string name) =>
        Properties.TryGetValue(name, out var value) && value.Type == VariantValueType.Bool && value.GetBool();
}

/// <summary>
/// BlueZ over the system bus. State is read on every request instead of cached,
/// so a bluetoothd restart cannot leave anything stale behind.
/// </summary>
public sealed class Bluez : IDisposable
{
    internal const string Service = "org.bluez";
    internal const string DeviceInterface = "org.bluez.Device1";
    internal const string AdapterInterface = "org.bluez.Adapter1";
    private const string BatteryInterface = "org.bluez.Battery1";
    private const string PropertiesInterface = "org.freedesktop.DBus.Properties";
    private const string ObjectManager = "org.freedesktop.DBus.ObjectManager";
    private const string RootPath = "/org/bluez";
    private const string ServiceUnknown = "org.freedesktop.DBus.Error.ServiceUnknown";
    private const string NoReply = "org.freedesktop.DBus.Error.NoReply";

    private readonly Action<Exception?, string> _reportProblem;
    private readonly List<IDisposable> _watches = [];

    private Bluez(DBusConnection connection, Action<Exception?, string> reportProblem)
    {
        Connection = connection;
        _reportProblem = reportProblem;
    }

    /// <summary>A device appeared, left, or changed. May arrive on any thread.</summary>
    public event EventHandler? Changed;

    internal DBusConnection Connection { get; }

    public static async Task<Bluez> ConnectAsync(Action<Exception?, string> reportProblem)
    {
        var address = DBusAddress.System ?? throw new InvalidOperationException("There is no system bus.");
        var connection = new DBusConnection(address);
        await connection.ConnectAsync();

        var bluez = new Bluez(connection, reportProblem);
        await bluez.WatchAsync(new MatchRule
        {
            Type = MessageType.Signal, Interface = PropertiesInterface, Member = "PropertiesChanged", PathNamespace = RootPath,
        });
        await bluez.WatchAsync(new MatchRule { Type = MessageType.Signal, Sender = Service, Interface = ObjectManager });
        await bluez.WatchAsync(new MatchRule
        {
            Type = MessageType.Signal, Sender = "org.freedesktop.DBus", Member = "NameOwnerChanged", Arg0 = Service,
        });
        await Task.Yield();
        return bluez;
    }

    public void Dispose()
    {
        foreach (var watch in _watches)
        {
            watch.Dispose();
        }

        Connection.Dispose();
    }

    internal async Task<List<BluezDevice>> ReadDevicesAsync(CancellationToken ct)
    {
        var devices = new List<BluezDevice>();
        foreach (var (path, interfaces) in await ReadObjectsAsync(ct))
        {
            if (interfaces.TryGetValue(DeviceInterface, out var properties))
            {
                int? battery = interfaces.TryGetValue(BatteryInterface, out var level)
                    && level.TryGetValue("Percentage", out var percent)
                    && percent.Type == VariantValueType.Byte && percent.GetByte() is <= 100 and var value
                    ? value
                    : null;
                devices.Add(new BluezDevice(path, path[..path.LastIndexOf('/')], properties, battery));
            }
        }

        return devices;
    }

    internal async Task<List<string>> ReadPoweredAdaptersAsync(CancellationToken ct) =>
    [
        .. (await ReadObjectsAsync(ct))
            .Where(o => o.Value.TryGetValue(AdapterInterface, out var adapter)
                && adapter.TryGetValue("Powered", out var powered)
                && powered.Type == VariantValueType.Bool && powered.GetBool())
            .Select(o => o.Key),
    ];

    internal Task CallAsync(string path, string @interface, string member, CancellationToken ct)
    {
        using var writer = Connection.GetMessageWriter();
        writer.WriteMethodCallHeader(Service, path, @interface, member);
        return LeaveReceiveLoopAsync(Connection.CallMethodAsync(writer.CreateMessage()).WaitAsync(ct));
    }

    internal Task RemoveDeviceAsync(BluezDevice device, CancellationToken ct)
    {
        using var writer = Connection.GetMessageWriter();
        writer.WriteMethodCallHeader(Service, device.Adapter, AdapterInterface, "RemoveDevice", "o");
        writer.WriteObjectPath(device.Path);
        return LeaveReceiveLoopAsync(Connection.CallMethodAsync(writer.CreateMessage()).WaitAsync(ct));
    }

    internal Task TrustAsync(string devicePath, CancellationToken ct)
    {
        using var writer = Connection.GetMessageWriter();
        writer.WriteMethodCallHeader(Service, devicePath, PropertiesInterface, "Set", "ssv");
        writer.WriteString(DeviceInterface);
        writer.WriteString("Trusted");
        writer.WriteVariantBool(true);
        return LeaveReceiveLoopAsync(Connection.CallMethodAsync(writer.CreateMessage()).WaitAsync(ct));
    }

    private async Task<Dictionary<string, Dictionary<string, Dictionary<string, VariantValue>>>> ReadObjectsAsync(CancellationToken ct)
    {
        try
        {
            try
            {
                return await LeaveReceiveLoopAsync(CallGetManagedObjects().WaitAsync(ct));
            }
            catch (DBusErrorReplyException exception) when (exception.ErrorName == NoReply)
            {
                // It died while answering: asking again tells whether it is gone or was restarted.
                return await LeaveReceiveLoopAsync(CallGetManagedObjects().WaitAsync(ct));
            }
        }
        catch (DBusErrorReplyException exception) when (exception.ErrorName == ServiceUnknown)
        {
            _reportProblem(null, "The Bluetooth service (bluetoothd) is not running.");
            return [];
        }
    }

    private Task<Dictionary<string, Dictionary<string, Dictionary<string, VariantValue>>>> CallGetManagedObjects()
    {
        using var writer = Connection.GetMessageWriter();
        writer.WriteMethodCallHeader(Service, "/", ObjectManager, "GetManagedObjects");
        return Connection.CallMethodAsync(writer.CreateMessage(), ReadObjects);
    }

    private static Dictionary<string, Dictionary<string, Dictionary<string, VariantValue>>> ReadObjects(Message message, object? state)
    {
        var reader = message.GetBodyReader();
        var objects = new Dictionary<string, Dictionary<string, Dictionary<string, VariantValue>>>();
        var objectsEnd = reader.ReadDictionaryStart();
        while (reader.HasNext(objectsEnd))
        {
            var path = reader.ReadObjectPathAsString();
            var interfaces = new Dictionary<string, Dictionary<string, VariantValue>>();
            var interfacesEnd = reader.ReadDictionaryStart();
            while (reader.HasNext(interfacesEnd))
            {
                var name = reader.ReadString();
                interfaces[name] = reader.ReadDictionaryOfStringToVariantValue();
            }

            objects[path] = interfaces;
        }

        return objects;
    }

    /// <summary>
    /// Replies resume on the thread that receives D-Bus messages. Anything that waits there, such as
    /// asking for the audio devices, would stop every other message, the pairing questions included.
    /// </summary>
    internal static async Task<T> LeaveReceiveLoopAsync<T>(Task<T> call)
    {
        try
        {
            return await call;
        }
        finally
        {
            await Task.Yield();
        }
    }

    private static async Task LeaveReceiveLoopAsync(Task call)
    {
        try
        {
            await call;
        }
        finally
        {
            await Task.Yield();
        }
    }

    private async Task WatchAsync(MatchRule rule) =>
        _watches.Add(await Connection.AddMatchAsync(
            rule, (Notification _) => ThreadPool.QueueUserWorkItem(_ => Changed?.Invoke(this, EventArgs.Empty))));
}
