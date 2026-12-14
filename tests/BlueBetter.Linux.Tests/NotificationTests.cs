using Tmds.DBus.Protocol;
using Xunit;

namespace BlueBetter.Linux.Tests;

/// <summary>Against a stand-in notification daemon on the private session bus: see build/linux/test.sh.</summary>
public sealed class NotificationTests : IAsyncLifetime, IDisposable
{
    private const string Service = "org.freedesktop.Notifications";

    private readonly DBusConnection _daemon = new(DBusAddress.Session!);
    private readonly FakeDaemon _handler = new();
    private readonly List<string> _problems = [];

    public async Task InitializeAsync()
    {
        await _daemon.ConnectAsync();
        _daemon.AddMethodHandler(_handler);
        await _daemon.RequestNameAsync(Service);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    public void Dispose() => _daemon.Dispose();

    [Fact]
    public async Task SendsTitleMessageAndIcon()
    {
        using var notifier = new LinuxNotifier("io.example.App", (exception, problem) => _problems.Add($"{problem} {exception}"));
        await notifier.ShowAsync("Headset battery is low", "15% left.");
        await notifier.ShowAsync("Mouse battery is low", "9% left.");

        Assert.Empty(_problems);
        Assert.Equal(
            ["BlueBetter|io.example.App|Headset battery is low|15% left.", "BlueBetter|io.example.App|Mouse battery is low|9% left."],
            _handler.Received);
    }

    [Fact]
    public async Task ReportsADesktopWithoutNotifications()
    {
        await _daemon.ReleaseNameAsync(Service);
        using var notifier = new LinuxNotifier("io.example.App", (exception, problem) => _problems.Add(problem));
        await notifier.ShowAsync("Title", "Message");

        Assert.Single(_problems);
    }

    private sealed class FakeDaemon : IPathMethodHandler
    {
        public List<string> Received { get; } = [];

        public string Path => "/org/freedesktop/Notifications";

        public bool HandlesChildPaths => false;

        public ValueTask HandleMethodAsync(MethodContext context)
        {
            if (context.Request.MemberAsString != "Notify")
            {
                context.ReplyUnknownMethodError();
                return ValueTask.CompletedTask;
            }

            var reader = context.Request.GetBodyReader();
            var app = reader.ReadString();
            reader.ReadUInt32();
            var icon = reader.ReadString();
            var title = reader.ReadString();
            var body = reader.ReadString();
            Received.Add($"{app}|{icon}|{title}|{body}");

            using var writer = context.CreateReplyWriter("u");
            writer.WriteUInt32((uint)Received.Count);
            context.Reply(writer.CreateMessage());
            return ValueTask.CompletedTask;
        }
    }
}
