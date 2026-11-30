using AppBandeja.Core;
using Microsoft.Win32;

namespace AppBandeja.Windows;

/// <summary>Inicia com o Windows pela lista do usuário; não precisa de administrador.</summary>
public sealed class WindowsStartup(string name, string executable) : IStartup
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private string Command => $"\"{executable}\"";

    public bool IsEnabled
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return string.Equals(key?.GetValue(name) as string, Command, StringComparison.OrdinalIgnoreCase);
        }

        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value)
            {
                key.SetValue(name, Command);
            }
            else
            {
                key.DeleteValue(name, throwOnMissingValue: false);
            }
        }
    }
}
