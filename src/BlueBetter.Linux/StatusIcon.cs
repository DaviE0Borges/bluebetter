using System.Globalization;
using Tmds.DBus.Protocol;

namespace BlueBetter.Linux;

/// <param name="Argb">Pixels in the order the protocol asks for: alpha, red, green, blue.</param>
public sealed record StatusImage(int Width, int Height, byte[] Argb);

public sealed record StatusContent(StatusImage Image, string Description);

/// <summary>
/// Tray icon over D-Bus (StatusNotifierItem), with its menu (dbusmenu). It is the one protocol that
/// KDE, XFCE, Waybar and, with an extension, GNOME understand. Events may arrive on any thread.
/// </summary>
public sealed class StatusIcon : IDisposable
{
    private const string ItemInterface = "org.kde.StatusNotifierItem";
    private const string ItemPath = "/StatusNotifierItem";
    private const string MenuPath = "/MenuBar";
    private const string Watcher = "org.kde.StatusNotifierWatcher";
    private const string WatcherPath = "/StatusNotifierWatcher";

    private readonly DBusConnection _connection;
    private readonly Action<Exception?, string> _reportProblem;
    private readonly string _busName = string.Create(CultureInfo.InvariantCulture, $"{ItemInterface}-{Environment.ProcessId}-1");
    private IDisposable? _watch;
    private StatusContent _content;

    private StatusIcon(DBusConnection connection, StatusContent content, Action<Exception?, string> reportProblem)
    {
        _connection = connection;
        _content = content;
        _reportProblem = reportProblem;
    }

    public event EventHandler? Activated;

    public event EventHandler? ExitRequested;

    /// <summary>Some desktop is showing the icon right now.</summary>
    public bool IsShown { get; private set; }

    public static async Task<StatusIcon> StartAsync(StatusContent content, Action<Exception?, string> reportProblem)
    {
        var address = DBusAddress.Session ?? throw new InvalidOperationException("There is no session bus.");
        var connection = new DBusConnection(address);
        await connection.ConnectAsync();

        var icon = new StatusIcon(connection, content, reportProblem);
        connection.AddMethodHandler(new Item(icon));
        connection.AddMethodHandler(new Menu(icon));
        await connection.RequestNameAsync(icon._busName);

        // The desktop's tray may start later, or restart: it only knows the icon if told again.
        icon._watch = await connection.AddMatchAsync(
            new MatchRule { Type = MessageType.Signal, Sender = "org.freedesktop.DBus", Member = "NameOwnerChanged", Arg0 = Watcher },
            (message, _) =>
            {
                var reader = message.GetBodyReader();
                reader.ReadString();
                reader.ReadString();
                return reader.ReadString();
            },
            (Notification<string> notification) => icon.OnWatcherChanged(notification));
        await icon.RegisterAsync();

        // See Bluez.LeaveReceiveLoopAsync: whoever asked must not resume on the thread that receives messages.
        await Task.Yield();
        return icon;
    }

    public void Show(StatusContent content)
    {
        _content = content;
        Signal("NewIcon");
        Signal("NewToolTip");
        Signal("NewTitle");
    }

    public void Dispose()
    {
        _watch?.Dispose();
        _connection.Dispose();
    }

    private void OnWatcherChanged(Notification<string> notification)
    {
        if (notification.IsCompletion)
        {
            return;
        }

        if (notification.Value.Length == 0)
        {
            IsShown = false;
            return;
        }

        _ = RegisterAsync();
    }

    private async Task RegisterAsync()
    {
        try
        {
            await CallRegister();
            IsShown = true;
        }
        catch (DBusErrorReplyException)
        {
            IsShown = false;
            _reportProblem(null, "This desktop has no tray. BlueBetter opens from the applications menu.");
        }
    }

    private Task CallRegister()
    {
        using var writer = _connection.GetMessageWriter();
        writer.WriteMethodCallHeader(Watcher, WatcherPath, Watcher, "RegisterStatusNotifierItem", "s");
        writer.WriteString(_busName);
        return _connection.CallMethodAsync(writer.CreateMessage());
    }

    private void Signal(string member)
    {
        using var writer = _connection.GetMessageWriter();
        writer.WriteSignalHeader(null, ItemPath, ItemInterface, member);
        _connection.TrySendMessage(writer.CreateMessage());
    }

    private sealed class Item(StatusIcon icon) : IPathMethodHandler
    {
        private static readonly string[] Names =
        [
            "Category", "Id", "Title", "Status", "WindowId", "IconName", "IconPixmap", "ToolTip", "ItemIsMenu", "Menu",
        ];

        public string Path => ItemPath;

        public bool HandlesChildPaths => false;

        public ValueTask HandleMethodAsync(MethodContext context)
        {
            if (context.IsPropertiesInterfaceRequest)
            {
                AnswerProperties(context);
                return ValueTask.CompletedTask;
            }

            switch (context.Request.MemberAsString)
            {
                case "Activate" or "SecondaryActivate":
                    Reply(context);
                    icon.Activated?.Invoke(icon, EventArgs.Empty);
                    break;
                case "ContextMenu" or "Scroll" or "ProvideXdgActivationToken":
                    Reply(context);
                    break;
                default:
                    context.ReplyUnknownMethodError();
                    break;
            }

            return ValueTask.CompletedTask;
        }

        private void AnswerProperties(MethodContext context)
        {
            var reader = context.Request.GetBodyReader();
            switch (context.Request.MemberAsString)
            {
                case "GetAll":
                    using (var writer = context.CreateReplyWriter("a{sv}"))
                    {
                        var start = writer.WriteDictionaryStart();
                        foreach (var name in Names)
                        {
                            writer.WriteDictionaryEntryStart();
                            writer.WriteString(name);
                            Write(ref System.Runtime.CompilerServices.Unsafe.AsRef(in writer), name);
                        }

                        writer.WriteDictionaryEnd(start);
                        context.Reply(writer.CreateMessage());
                    }

                    break;
                case "Get":
                    reader.ReadString();
                    var wanted = reader.ReadString();
                    if (!Names.Contains(wanted))
                    {
                        context.ReplyError("org.freedesktop.DBus.Error.UnknownProperty", wanted);
                        break;
                    }

                    using (var writer = context.CreateReplyWriter("v"))
                    {
                        Write(ref System.Runtime.CompilerServices.Unsafe.AsRef(in writer), wanted);
                        context.Reply(writer.CreateMessage());
                    }

                    break;
                default:
                    context.ReplyUnknownMethodError();
                    break;
            }
        }

        private void Write(ref MessageWriter writer, string name)
        {
            var content = icon._content;
            switch (name)
            {
                case "IconPixmap":
                    writer.WriteSignature("a(iiay)");
                    WriteImage(ref writer, content.Image);
                    break;
                case "ToolTip":
                    writer.WriteSignature("(sa(iiay)ss)");
                    writer.WriteStructureStart();
                    writer.WriteString("");
                    writer.WriteArrayEnd(writer.WriteArrayStart(DBusType.Struct));
                    writer.WriteString("BlueBetter");
                    writer.WriteString(content.Description);
                    break;
                case "ItemIsMenu":
                    writer.WriteVariantBool(false);
                    break;
                case "WindowId":
                    writer.WriteVariantInt32(0);
                    break;
                case "Menu":
                    writer.WriteVariantObjectPath(MenuPath);
                    break;
                default:
                    writer.WriteVariantString(Text(name));
                    break;
            }
        }

        private static string Text(string name) => name switch
        {
            "Category" => "Hardware",
            "Id" => "bluebetter",
            "Title" => "BlueBetter",
            "Status" => "Active",
            _ => "",
        };

        private static void WriteImage(ref MessageWriter writer, StatusImage image)
        {
            var start = writer.WriteArrayStart(DBusType.Struct);
            writer.WriteStructureStart();
            writer.WriteInt32(image.Width);
            writer.WriteInt32(image.Height);
            writer.WriteArray(image.Argb);
            writer.WriteArrayEnd(start);
        }
    }

    private sealed class Menu(StatusIcon icon) : IPathMethodHandler
    {
        private const int OpenId = 1;
        private const int ExitId = 2;
        private static readonly Dictionary<int, string> Labels = new() { [OpenId] = "Open BlueBetter", [ExitId] = "Exit" };

        public string Path => MenuPath;

        public bool HandlesChildPaths => false;

        public ValueTask HandleMethodAsync(MethodContext context)
        {
            if (context.IsPropertiesInterfaceRequest)
            {
                AnswerProperties(context);
                return ValueTask.CompletedTask;
            }

            switch (context.Request.MemberAsString)
            {
                case "GetLayout":
                    AnswerLayout(context);
                    break;
                case "GetGroupProperties":
                    AnswerGroup(context);
                    break;
                case "AboutToShow":
                    using (var writer = context.CreateReplyWriter("b"))
                    {
                        writer.WriteBool(false);
                        context.Reply(writer.CreateMessage());
                    }

                    break;
                case "Event":
                    Reply(context, out var id, out var kind);
                    if (kind == "clicked")
                    {
                        (id == OpenId ? icon.Activated : id == ExitId ? icon.ExitRequested : null)?.Invoke(icon, EventArgs.Empty);
                    }

                    break;
                default:
                    context.ReplyUnknownMethodError();
                    break;
            }

            return ValueTask.CompletedTask;
        }

        private static void Reply(MethodContext context, out int id, out string kind)
        {
            var reader = context.Request.GetBodyReader();
            id = reader.ReadInt32();
            kind = reader.ReadString();
            StatusIcon.Reply(context);
        }

        private static void AnswerLayout(MethodContext context)
        {
            using var writer = context.CreateReplyWriter("u(ia{sv}av)");
            writer.WriteUInt32(1);
            writer.WriteStructureStart();
            writer.WriteInt32(0);
            writer.WriteDictionary(new Dictionary<string, VariantValue> { ["children-display"] = "submenu" });
            var children = writer.WriteArrayStart(DBusType.Variant);
            foreach (var (id, label) in Labels)
            {
                writer.WriteSignature("(ia{sv}av)");
                writer.WriteStructureStart();
                writer.WriteInt32(id);
                writer.WriteDictionary(new Dictionary<string, VariantValue> { ["label"] = label });
                writer.WriteArrayEnd(writer.WriteArrayStart(DBusType.Variant));
            }

            writer.WriteArrayEnd(children);
            context.Reply(writer.CreateMessage());
        }

        private static void AnswerGroup(MethodContext context)
        {
            using var writer = context.CreateReplyWriter("a(ia{sv})");
            var start = writer.WriteArrayStart(DBusType.Struct);
            foreach (var (id, label) in Labels)
            {
                writer.WriteStructureStart();
                writer.WriteInt32(id);
                writer.WriteDictionary(new Dictionary<string, VariantValue> { ["label"] = label });
            }

            writer.WriteArrayEnd(start);
            context.Reply(writer.CreateMessage());
        }

        private static void AnswerProperties(MethodContext context)
        {
            Dictionary<string, VariantValue> properties = new()
            {
                ["Version"] = VariantValue.UInt32(3),
                ["TextDirection"] = "ltr",
                ["Status"] = "normal",
                ["IconThemePath"] = VariantValue.Array(Array.Empty<string>()),
            };
            var reader = context.Request.GetBodyReader();
            switch (context.Request.MemberAsString)
            {
                case "GetAll":
                    using (var writer = context.CreateReplyWriter("a{sv}"))
                    {
                        writer.WriteDictionary(properties);
                        context.Reply(writer.CreateMessage());
                    }

                    break;
                case "Get":
                    reader.ReadString();
                    if (properties.TryGetValue(reader.ReadString(), out var value))
                    {
                        using var writer = context.CreateReplyWriter("v");
                        writer.WriteVariant(value);
                        context.Reply(writer.CreateMessage());
                        break;
                    }

                    context.ReplyError("org.freedesktop.DBus.Error.UnknownProperty", "");
                    break;
                default:
                    context.ReplyUnknownMethodError();
                    break;
            }
        }
    }

    private static void Reply(MethodContext context)
    {
        using var writer = context.CreateReplyWriter(null!);
        context.Reply(writer.CreateMessage());
    }
}
