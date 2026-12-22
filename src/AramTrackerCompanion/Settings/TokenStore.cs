using System.Security.Cryptography;
using System.Text;

namespace AramTrackerCompanion.Settings;

// A secret kept in a file only this Windows account can read: the ARAM Tracker login.
internal sealed class TokenStore(string directory, string file = "token.bin", string purpose = "ARAMTrackerCompanion.Token.v1")
{
    private readonly byte[] _entropy = Encoding.UTF8.GetBytes(purpose);

    private readonly string _path = Path.Combine(directory, file);

    public string? Load()
    {
        try
        {
            if (!File.Exists(_path))
            {
                return null;
            }

            var plain = ProtectedData.Unprotect(File.ReadAllBytes(_path), _entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception exception) when (exception is CryptographicException or IOException or UnauthorizedAccessException)
        {
            Log.Error("A stored secret could not be read", exception, ("file", file));
            return null;
        }
    }

    public void Save(string token)
    {
        var cipher = ProtectedData.Protect(Encoding.UTF8.GetBytes(token), _entropy, DataProtectionScope.CurrentUser);
        AtomicFile.WriteAllBytes(_path, cipher);
    }

    public void Clear()
    {
        try
        {
            File.Delete(_path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.Error("A stored secret could not be deleted", exception, ("file", file));
        }
    }
}
