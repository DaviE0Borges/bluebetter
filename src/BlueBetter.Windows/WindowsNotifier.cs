using System.Security;
using BlueBetter.Core;
using Microsoft.Win32;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace BlueBetter.Windows;

/// <summary>
/// Toast notifications for an app without a package identity. Windows shows them under an
/// AppUserModelId it finds in the registry, with the name and icon written there.
/// </summary>
public sealed class WindowsNotifier : INotifier
{
    private const string AppId = "io.github.DaviE0Borges.BlueBetter";
    private const string RegistryPath = $@"Software\Classes\AppUserModelId\{AppId}";

    private readonly ToastNotifier _notifier;

    public WindowsNotifier(string displayName, string iconPath)
    {
        // Written on every start: an update can move the icon.
        using (var key = Registry.CurrentUser.CreateSubKey(RegistryPath))
        {
            key.SetValue("DisplayName", displayName);
            key.SetValue("IconUri", iconPath);
        }

        _notifier = ToastNotificationManager.CreateToastNotifier(AppId);
    }

    /// <summary>For the uninstaller: leaves nothing behind in the registry.</summary>
    public static void Forget() => Registry.CurrentUser.DeleteSubKeyTree(RegistryPath, throwOnMissingSubKey: false);

    public void Show(string title, string message)
    {
        var content = new XmlDocument();
        content.LoadXml(
            $"""
            <toast>
              <visual>
                <binding template="ToastGeneric">
                  <text>{SecurityElement.Escape(title)}</text>
                  <text>{SecurityElement.Escape(message)}</text>
                </binding>
              </visual>
            </toast>
            """);
        _notifier.Show(new ToastNotification(content));
    }
}
