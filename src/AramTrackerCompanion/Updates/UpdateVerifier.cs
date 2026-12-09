using System.Security.Cryptography;
using System.Text;
using AramTrackerCompanion.Api;

namespace AramTrackerCompanion.Updates;

// Every release is signed on the owner's PC with an ECDSA P-256 key. Only its public half is here, so nobody who
// takes over the website or the GitHub account can make the companion run a file of theirs.
internal static class UpdateVerifier
{
    public const string PublicKey = """
        -----BEGIN PUBLIC KEY-----
        MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEaGHSfUyCdKYpFh+1pizb6FmhiNnQ
        ZPWJQBzBSnyf6cVSfI0KcoixfRiXl9YDR+BAGLfUzi9Jm6RjZtrFRfDLVQ==
        -----END PUBLIC KEY-----
        """;

    public static readonly IReadOnlySet<string> AllowedHosts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "aramtracker.com",
        "github.com",
        "objects.githubusercontent.com",
        "release-assets.githubusercontent.com",
    };

    // The signed text: the version and the file's SHA-256, so neither can be swapped on its own.
    public static string Message(string version, string sha256) => $"aramtracker-companion\n{version}\n{sha256.ToLowerInvariant()}";

    public static bool IsSigned(string version, string sha256, string signature, string publicKey = PublicKey)
    {
        try
        {
            using var key = ECDsa.Create();
            key.ImportFromPem(publicKey);

            return key.VerifyData(
                Encoding.UTF8.GetBytes(Message(version, sha256)),
                Convert.FromBase64String(signature),
                HashAlgorithmName.SHA256,
                DSASignatureFormat.Rfc3279DerSequence);
        }
        catch (Exception exception) when (exception is FormatException or CryptographicException or ArgumentException)
        {
            return false;
        }
    }

    public static bool IsAllowedUrl(Uri? uri) =>
        uri is { IsAbsoluteUri: true } && uri.Scheme == Uri.UriSchemeHttps && AllowedHosts.Contains(uri.Host);

    public static bool TryParseVersion(string? text, out Version version)
    {
        version = new Version(0, 0, 0);
        var trimmed = text?.Trim().TrimStart('v', 'V');

        if (trimmed is null || trimmed.Count(c => c == '.') != 2 || !Version.TryParse(trimmed, out var parsed))
        {
            return false;
        }

        version = parsed;
        return true;
    }

    // Newer than the one running, or older when the website has rolled back on purpose.
    public static bool ShouldInstall(ReleaseInfo release, string currentVersion)
    {
        if (!TryParseVersion(release.Version, out var offered) || !TryParseVersion(currentVersion, out var current))
        {
            return false;
        }

        return offered > current || (release.Rollback && offered < current);
    }

    public static bool IsSha256(string? value) =>
        value is { Length: 64 } && value.All(Uri.IsHexDigit);
}
