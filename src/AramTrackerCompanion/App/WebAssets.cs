using System.Reflection;

namespace AramTrackerCompanion.App;

// The page's files, built into the exe from src/AramTrackerCompanion/Web. While developing, set
// ARAMTRACKER_COMPANION_WEB to that folder to serve them from disk, and reload the window with F5.
internal static class WebAssets
{
    public const string DevelopmentFolderVariable = "ARAMTRACKER_COMPANION_WEB";

    private const string Prefix = "web/";

    private static readonly Lazy<Dictionary<string, string>> Resources = new(() =>
        typeof(WebAssets).Assembly.GetManifestResourceNames()
            .Where(name => name.StartsWith(Prefix, StringComparison.Ordinal))
            .ToDictionary(name => name[Prefix.Length..].Replace('\\', '/'), name => name, StringComparer.OrdinalIgnoreCase));

    public static string? DevelopmentFolder =>
        Environment.GetEnvironmentVariable(DevelopmentFolderVariable) is { Length: > 0 } folder && Directory.Exists(folder) ? Path.GetFullPath(folder) : null;

    public static byte[]? Read(string path)
    {
        path = path.TrimStart('/');

        if (path.Length == 0 || path.Contains("..", StringComparison.Ordinal))
        {
            return null;
        }

        if (DevelopmentFolder is { } folder)
        {
            var file = Path.GetFullPath(Path.Combine(folder, path));
            return file.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && File.Exists(file) ? File.ReadAllBytes(file) : null;
        }

        if (!Resources.Value.TryGetValue(path, out var name))
        {
            return null;
        }

        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(name);

        if (stream is null)
        {
            return null;
        }

        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    public static IReadOnlyCollection<string> Names => Resources.Value.Keys;

    public static string ContentType(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".html" => "text/html; charset=utf-8",
        ".css" => "text/css; charset=utf-8",
        ".js" => "text/javascript; charset=utf-8",
        ".svg" => "image/svg+xml",
        ".png" => "image/png",
        ".ttf" => "font/ttf",
        ".woff2" => "font/woff2",
        ".json" => "application/json",
        _ => "application/octet-stream",
    };
}
