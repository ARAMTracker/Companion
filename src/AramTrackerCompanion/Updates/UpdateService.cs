using System.Security.Cryptography;
using AramTrackerCompanion.Account;
using AramTrackerCompanion.Api;
using AramTrackerCompanion.Settings;

namespace AramTrackerCompanion.Updates;

// Checks in with the website every half hour, and fetches and checks the release it offers. Installing is the tray's
// job, because it has to wait for a quiet moment and hand over to the new process.
internal sealed class UpdateService : IDisposable
{
    public static readonly TimeSpan CheckInterval = TimeSpan.FromMinutes(30);
    public const long MaxDownloadBytes = 200L * 1024 * 1024;

    private readonly AramTrackerApiService _api;
    private readonly AuthenticationService _authentication;
    private readonly SettingsService _settings;
    private readonly Func<HeartbeatRequest> _status;
    private readonly string _directory;
    private readonly string _currentVersion;
    private readonly string _publicKey;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _wake = new(0, 1);
    private readonly HashSet<string> _rejected = [];

    public UpdateService(
        AramTrackerApiService api,
        AuthenticationService authentication,
        SettingsService settings,
        Func<HeartbeatRequest> status,
        string dataDirectory,
        string? currentVersion = null,
        HttpMessageHandler? handler = null,
        string publicKey = UpdateVerifier.PublicKey)
    {
        _api = api;
        _authentication = authentication;
        _settings = settings;
        _status = status;
        _directory = Path.Combine(dataDirectory, "updates");
        _currentVersion = currentVersion ?? AppInfo.Version;
        _publicKey = publicKey;
        // The exe isn't compressed (Properties/PublishProfiles/win-x64.pubxml), so the website can send it gzipped, about
        // 40 % of its size: asked for here, and unpacked before it's hashed and counted against MaxDownloadBytes.
        _http = new HttpClient(handler ?? new SocketsHttpHandler { AutomaticDecompression = System.Net.DecompressionMethods.All });
        _http.Timeout = TimeSpan.FromMinutes(10);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.UserAgent);
    }

    public event Action? Changed;

    // A release that is downloaded and checked, and the file to install.
    public ReleaseInfo? Ready { get; internal set; }

    public string? ReadyFile { get; internal set; }

    // An update problem as a short code for the check-in.
    public string? LastErrorCode { get; set; }

    public void Wake()
    {
        try
        {
            _wake.Release();
        }
        catch (SemaphoreFullException)
        {
        }
    }

    public async Task RunAsync(CancellationToken cancellation)
    {
        try
        {
            while (true)
            {
                try
                {
                    await CheckAsync(cancellation);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    Log.Error("Checking for an update failed", exception);
                }

                await _wake.WaitAsync(CheckInterval, cancellation);
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
    }

    internal async Task CheckAsync(CancellationToken cancellation)
    {
        var release = await AskWebsiteAsync(cancellation);

        if (release is null)
        {
            return;
        }

        if (!UpdateVerifier.ShouldInstall(release, _currentVersion)
            || release.Version == _settings.Read(s => s.FailedUpdateVersion)
            || _rejected.Contains(release.Version)
            || Ready?.Version == release.Version)
        {
            return;
        }

        var file = await DownloadAsync(release, cancellation);

        if (file is null)
        {
            _rejected.Add(release.Version);
            LastErrorCode = "update_rejected";
            return;
        }

        Ready = release;
        ReadyFile = file;
        Log.Info("An update is ready", ("version", release.Version));
        Changed?.Invoke();
    }

    // The heartbeat when paired, the release endpoint when not. Releases are only on the website: when it doesn't
    // answer, the next check asks again.
    private async Task<ReleaseInfo?> AskWebsiteAsync(CancellationToken cancellation)
    {
        try
        {
            ReleaseInfo? release;

            if (_authentication.Token is { } token)
            {
                var answer = await _api.HeartbeatAsync(token, _status(), cancellation);
                release = answer.Release;
                var beta = answer.Channel == "beta";

                var accepts = answer.Accepts is { Count: > 0 } queues ? queues : [2400];

                if (_settings.Read(s => s.BetaTester != beta || !s.AcceptedQueues.SequenceEqual(accepts)))
                {
                    _settings.Update(s =>
                    {
                        s.BetaTester = beta;
                        s.AcceptedQueues = accepts;
                    });
                }

                _authentication.ReportServerStatus(ServerStatus.Online);
            }
            else
            {
                release = (await _api.GetReleaseAsync(cancellation)).Release;
            }

            _settings.Update(s => s.LastSiteContactAt = DateTimeOffset.UtcNow);
            return release;
        }
        catch (ApiException exception) when (exception.Failure == ApiFailure.Unauthorized)
        {
            _authentication.ReportUnauthorized();
            return null;
        }
        catch (ApiException exception)
        {
            Log.Warn("The website could not be asked for updates", ("reason", exception.Message));
            return null;
        }
    }

    // The file, once its SHA-256 and signature check out; null, and nothing kept, otherwise.
    internal async Task<string?> DownloadAsync(ReleaseInfo release, CancellationToken cancellation)
    {
        if (!UpdateVerifier.IsSha256(release.Sha256) || !UpdateVerifier.IsSigned(release.Version, release.Sha256, release.Signature, _publicKey))
        {
            Log.Warn("An offered update is not signed with the release key, ignoring it", ("version", release.Version));
            return null;
        }

        if (!Uri.TryCreate(release.Url, UriKind.Absolute, out var url) || !UpdateVerifier.IsAllowedUrl(url))
        {
            Log.Warn("An offered update is somewhere the companion doesn't download from", ("version", release.Version));
            return null;
        }

        Directory.CreateDirectory(_directory);
        var target = Path.Combine(_directory, $"ARAMTrackerCompanion-{release.Version}.exe");

        if (File.Exists(target) && string.Equals(UpdateInstaller.Sha256Of(target), release.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            return target;
        }

        RemoveDownloads();
        var partial = target + ".part";

        try
        {
            using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellation);

            // Redirects are followed, so where it ended up must be allowed too.
            if (!response.IsSuccessStatusCode || !UpdateVerifier.IsAllowedUrl(response.RequestMessage?.RequestUri)
                || response.Content.Headers.ContentLength > MaxDownloadBytes)
            {
                Log.Warn("The update could not be downloaded", ("version", release.Version), ("status", (int)response.StatusCode));
                return null;
            }

            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var source = await response.Content.ReadAsStreamAsync(cancellation))
            await using (var file = File.Create(partial))
            {
                var buffer = new byte[81920];
                long total = 0;
                int read;

                while ((read = await source.ReadAsync(buffer, cancellation)) > 0)
                {
                    total += read;

                    if (total > MaxDownloadBytes)
                    {
                        throw new InvalidDataException("The update is larger than allowed.");
                    }

                    hash.AppendData(buffer, 0, read);
                    await file.WriteAsync(buffer.AsMemory(0, read), cancellation);
                }
            }

            if (!string.Equals(Convert.ToHexStringLower(hash.GetHashAndReset()), release.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                Log.Warn("The downloaded update is not the file that was signed, deleting it", ("version", release.Version));
                File.Delete(partial);
                return null;
            }

            File.Move(partial, target, overwrite: true);
            return target;
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException
            || (exception is OperationCanceledException && !cancellation.IsCancellationRequested))
        {
            Log.Warn("The update could not be downloaded", ("version", release.Version), ("reason", exception.Message));
            TryDelete(partial);
            return null;
        }
    }

    public void Forget()
    {
        Ready = null;
        ReadyFile = null;
        Changed?.Invoke();
    }

    public void Dispose()
    {
        _http.Dispose();
        _wake.Dispose();
    }

    private void RemoveDownloads()
    {
        foreach (var file in Directory.EnumerateFiles(_directory))
        {
            TryDelete(file);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }
}
