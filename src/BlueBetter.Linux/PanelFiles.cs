namespace BlueBetter.Linux;

/// <summary>The panel's own files, and nothing else on the disk.</summary>
public sealed class PanelFiles(string folder)
{
    private static readonly Dictionary<string, string> ContentTypes = new(StringComparer.Ordinal)
    {
        [".html"] = "text/html",
        [".js"] = "text/javascript",
        [".css"] = "text/css",
        [".woff2"] = "font/woff2",
        [".svg"] = "image/svg+xml",
    };

    private readonly string _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;

    /// <returns>Null for anything outside the folder, missing, empty, or of a type the panel does not use.</returns>
    public (byte[] Content, string ContentType)? Read(string requestPath)
    {
        // Full resolution first: "..", encoded separators and absolute paths all end up outside the root.
        var file = Path.GetFullPath(Path.Combine(_root, Uri.UnescapeDataString(requestPath).TrimStart('/')));
        if (!file.StartsWith(_root, StringComparison.Ordinal)
            || !ContentTypes.TryGetValue(Path.GetExtension(file), out var contentType)
            || new FileInfo(file) is not { Exists: true, LinkTarget: null })
        {
            return null;
        }

        var content = File.ReadAllBytes(file);
        return content.Length > 0 ? (content, contentType) : null;
    }
}
