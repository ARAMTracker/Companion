using System.Security.Cryptography;

namespace AramTrackerCompanion.Updates;

// Windows lets a running exe be renamed but not overwritten. So the running one steps aside as .old.exe, the new one
// takes its place, and anything that goes wrong puts the old one back.
internal static class UpdateInstaller
{
    public const string UpdatedFromArgument = "--updated-from=";
    public const string ChannelArgument = "--update-channel=";
    public const string StartedMessage = "started";

    public static string OldPath(string exePath) =>
        Path.Combine(Path.GetDirectoryName(exePath) ?? "", Path.GetFileNameWithoutExtension(exePath) + ".old.exe");

    public static bool CanWriteTo(string directory)
    {
        var probe = Path.Combine(directory, $".update-check-{Guid.NewGuid():N}");

        try
        {
            File.WriteAllBytes(probe, []);
            File.Delete(probe);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static void Swap(string exePath, string newFile, string sha256)
    {
        var old = OldPath(exePath);

        if (File.Exists(old))
        {
            File.Delete(old);
        }

        File.Move(exePath, old);

        try
        {
            File.Copy(newFile, exePath);

            // Checked again where it will run, in case it changed on the way.
            if (!string.Equals(Sha256Of(exePath), sha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException("The installed file is not the one that was checked.");
            }
        }
        catch
        {
            Restore(exePath);
            throw;
        }
    }

    public static void Restore(string exePath)
    {
        var old = OldPath(exePath);

        if (!File.Exists(old))
        {
            return;
        }

        if (File.Exists(exePath))
        {
            File.Delete(exePath);
        }

        File.Move(old, exePath);
    }

    // The old process may take a moment to let go of its file.
    public static async Task RemoveOldAsync(string exePath)
    {
        var old = OldPath(exePath);

        for (var attempt = 0; attempt < 10 && File.Exists(old); attempt++)
        {
            try
            {
                File.Delete(old);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                await Task.Delay(TimeSpan.FromSeconds(1));
            }
        }
    }

    public static string Sha256Of(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    public static string? Argument(IEnumerable<string> arguments, string prefix) =>
        arguments.FirstOrDefault(a => a.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))?[prefix.Length..];
}
