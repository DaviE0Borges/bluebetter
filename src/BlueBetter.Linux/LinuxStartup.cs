using System.Text.RegularExpressions;
using BlueBetter.Core;

namespace BlueBetter.Linux;

/// <summary>Starts with the session through the freedesktop autostart folder.</summary>
public sealed partial class LinuxStartup(string configFolder, string executable) : IStartup
{
    private string EntryFile => Path.Combine(configFolder, "autostart", "bluebetter.desktop");

    private string Command => $"Exec={Quote(executable)} --background";

    public bool IsEnabled
    {
        get => File.Exists(EntryFile) && File.ReadLines(EntryFile).Contains(Command);

        set
        {
            if (value)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(EntryFile)!);
                File.WriteAllLines(EntryFile, ["[Desktop Entry]", "Type=Application", "Name=BlueBetter", Command]);
            }
            else if (IsEnabled)
            {
                // Only deletes the entry that points to this installation; another copy is left alone.
                File.Delete(EntryFile);
            }
        }
    }

    /// <summary>Quoting rules of the Desktop Entry specification; a backslash is escaped twice, and % starts a field code.</summary>
    private static string Quote(string path) =>
        $"\"{Reserved().Replace(path.Replace("\\", @"\\\\", StringComparison.Ordinal), @"\\$0").Replace("%", "%%", StringComparison.Ordinal)}\"";

    [GeneratedRegex("[\"`$]")]
    private static partial Regex Reserved();
}
