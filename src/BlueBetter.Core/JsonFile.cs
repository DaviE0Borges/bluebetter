using System.Text.Json;

namespace BlueBetter.Core;

internal static class JsonFile
{
    /// <summary>Atomic swap: a crash mid-write must not corrupt the file.</summary>
    public static void Write<T>(string file, T value, JsonSerializerOptions options)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var temporary = file + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(value, options));
        File.Move(temporary, file, overwrite: true);
    }
}
