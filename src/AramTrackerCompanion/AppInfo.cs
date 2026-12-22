using System.Reflection;

namespace AramTrackerCompanion;

internal static class AppInfo
{
    public const string Name = "ARAM Tracker Companion";
    public const string DefaultApiBaseUrl = "https://aramtracker.com/api/v1/companion";
    public const string DataDirectoryVariable = "ARAMTRACKER_COMPANION_DATA";

    // ARAM Tracker's application in Discord, the bot's own: the status says "Playing" and its name. Public, not a secret.
    public const string DiscordApplicationId = "1362492454477107260";

    public static string Version { get; } =
        typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? "0.0.0";

    public static string UserAgent => $"ARAMTrackerCompanion/{Version}";

    public static string DataDirectory { get; } = ResolveDataDirectory();

    // The exe itself, wherever it was started from. winget starts a portable app through a link in its own folder: this
    // is the file the link points at, which is the one to update, start with Windows and open links with.
    public static string? ExePath { get; } = ResolveExe(Environment.ProcessPath);

    internal static string? ResolveExe(string? path)
    {
        if (path is null)
        {
            return null;
        }

        try
        {
            return new FileInfo(path).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? path;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return path;
        }
    }

    // A companion started with its own data folder (for development) is an instance of its own: its own lock and
    // pipe, and it leaves the aramtracker link and the start-up entry of the installed one alone.
    public static bool IsIsolated { get; } = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(DataDirectoryVariable));

    public static string InstanceSuffix { get; } = IsIsolated
        ? "." + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(DataDirectory.ToLowerInvariant())))[..12]
        : "";

    private static string ResolveDataDirectory()
    {
        var overridden = Environment.GetEnvironmentVariable(DataDirectoryVariable);
        var directory = string.IsNullOrWhiteSpace(overridden)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ARAMTrackerCompanion")
            : Path.GetFullPath(overridden);

        Directory.CreateDirectory(directory);
        return directory;
    }
}
