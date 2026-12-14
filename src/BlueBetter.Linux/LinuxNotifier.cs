using BlueBetter.Core;
using Tmds.DBus.Protocol;

namespace BlueBetter.Linux;

/// <summary>Desktop notifications (org.freedesktop.Notifications) over the session bus.</summary>
/// <param name="applicationId">Names both the icon and the desktop entry the notification belongs to.</param>
public sealed class LinuxNotifier(string applicationId, Action<Exception?, string> reportProblem) : INotifier, IDisposable
{
    private const string Service = "org.freedesktop.Notifications";
    private const string ServicePath = "/org/freedesktop/Notifications";

    private readonly SemaphoreSlim _oneAtATime = new(1, 1);
    private DBusConnection? _connection;

    /// <summary>Returns at once; a failure is reported, not thrown, because nobody waits for it.</summary>
    public void Show(string title, string message) => _ = ShowAsync(title, message);

    public void Dispose()
    {
        _connection?.Dispose();
        _oneAtATime.Dispose();
    }

    internal async Task ShowAsync(string title, string message)
    {
        try
        {
            await _oneAtATime.WaitAsync();
            try
            {
                await NotifyAsync(await ConnectAsync(), title, message);
            }
            catch
            {
                // The bus may have gone away with the session's notification daemon; the next one connects again.
                _connection?.Dispose();
                _connection = null;
                throw;
            }
            finally
            {
                _oneAtATime.Release();
            }
        }
        catch (Exception exception) when (exception is not ObjectDisposedException)
        {
            reportProblem(exception, "The desktop did not show the notification.");
        }
    }

    private async Task<DBusConnection> ConnectAsync()
    {
        if (_connection is not null)
        {
            return _connection;
        }

        var address = DBusAddress.Session ?? throw new InvalidOperationException("There is no session bus.");
        var connection = new DBusConnection(address);
        await connection.ConnectAsync();
        return _connection = connection;
    }

    private async Task NotifyAsync(DBusConnection connection, string title, string message)
    {
        await CallNotify(connection, title, message);

        // See Bluez.LeaveReceiveLoopAsync.
        await Task.Yield();
    }

    private Task CallNotify(DBusConnection connection, string title, string message)
    {
        using var writer = connection.GetMessageWriter();
        writer.WriteMethodCallHeader(Service, ServicePath, Service, "Notify", "susssasa{sv}i");
        writer.WriteString("BlueBetter");
        writer.WriteUInt32(0);
        writer.WriteString(applicationId);
        writer.WriteString(title);
        writer.WriteString(message);
        writer.WriteArrayEnd(writer.WriteArrayStart(DBusType.String));
        writer.WriteDictionary(new Dictionary<string, VariantValue> { ["desktop-entry"] = applicationId });
        writer.WriteInt32(-1);
        return connection.CallMethodAsync(writer.CreateMessage());
    }
}
