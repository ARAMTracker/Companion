using AramTrackerCompanion.Api;
using AramTrackerCompanion.Settings;

namespace AramTrackerCompanion.Account;

internal enum ServerStatus
{
    Unknown,
    Online,
    Unreachable,
}

// How connecting without a code ended.
internal enum ConnectEnd
{
    Connected,
    Denied,
    Expired,
}

internal sealed class AuthenticationService
{
    private readonly AramTrackerApiService _api;
    private readonly SettingsService _settings;
    private readonly TokenStore _tokens;
    private string? _token;

    public AuthenticationService(AramTrackerApiService api, SettingsService settings, TokenStore tokens)
    {
        _api = api;
        _settings = settings;
        _tokens = tokens;
        _token = tokens.Load();
    }

    public event Action? Changed;

    public event Action? AccountsAdded;

    public string? Token => Volatile.Read(ref _token);

    public bool IsLinked => Token is not null;

    public ServerStatus ServerStatus { get; private set; }

    // How often a companion waiting to be confirmed asks: the website says, unless a test does.
    internal TimeSpan? PollEvery { get; init; }

    // Connecting without a code, the way a TV is signed in: the website gives a page, which is opened for the player to
    // confirm on while signed in with Riot, and it's asked every few seconds until they have. The pairing code it then
    // gives is used as if it had been typed. RiotId is who League is signed in as, so the page can say whether it's the
    // player's. Stops at the page's answer, when the time runs out, or when cancelled, which the page is told. Signing in
    // on the page failing for good (sign-ups closed, say) ends it with the website's reason, as a Refused ApiException.
    public async Task<ConnectEnd> ConnectAsync(string? riotId, Action<Uri> open, CancellationToken cancellation)
    {
        ConnectStarted started;

        try
        {
            started = await ReportAsync(() => _api.StartConnectAsync(InstallationName(), riotId, cancellation));
        }
        catch (ApiException exception) when (exception.StatusCode is 404 or 405)
        {
            // A website from before connecting this way: a code still works.
            throw new ApiException(ApiFailure.Refused, "ARAM Tracker can't be connected from the app yet. Use a code: press Connect under Settings, Companion, on the website, and type it below.", statusCode: exception.StatusCode);
        }

        // Only the website's own page is opened, whatever an answer says.
        if (!Uri.TryCreate(started.Url, UriKind.Absolute, out var page)
            || !page.Host.Equals(_api.Website.Host, StringComparison.OrdinalIgnoreCase)
            || (page.Scheme != Uri.UriSchemeHttps && !(page.Scheme == Uri.UriSchemeHttp && page.IsLoopback)))
        {
            throw new ApiException(ApiFailure.Server, "The website answered with a page that isn't its own.");
        }

        open(page);
        Log.Info("Waiting for the connection to be confirmed on the website");

        try
        {
            return await WaitForAnswerAsync(started, cancellation);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            await TellCancelledAsync(started.Secret);
            throw;
        }
    }

    private async Task<ConnectEnd> WaitForAnswerAsync(ConnectStarted started, CancellationToken cancellation)
    {
        var every = PollEvery ?? TimeSpan.FromSeconds(Math.Clamp(started.PollSeconds, 2, 15));
        var until = started.ExpiresAt.AddSeconds(30);

        while (DateTimeOffset.UtcNow < until)
        {
            await Task.Delay(every, cancellation);
            ConnectAnswer answer;

            try
            {
                answer = await _api.PollConnectAsync(started.Secret, cancellation);
            }
            catch (ApiException exception) when (exception.Failure is ApiFailure.Network or ApiFailure.Server or ApiFailure.RateLimited)
            {
                // A moment without the website isn't an answer.
                continue;
            }

            switch (answer.Status)
            {
                case "approved" when answer.PairingCode is { Length: > 0 } code:
                    await PairAsync(code, cancellation);
                    return ConnectEnd.Connected;

                case "denied":
                    Log.Info("The connection was turned down on the website");
                    return ConnectEnd.Denied;

                case "failed":
                    Log.Info("Signing in on the website couldn't go on", ("reason", answer.Reason ?? "unknown"));
                    throw new ApiException(ApiFailure.Refused, answer.Message is { Length: > 0 } message ? message : "Signing in on ARAM Tracker didn't work. Press Connect to try again.");

                case "expired":
                    return ConnectEnd.Expired;
            }
        }

        return ConnectEnd.Expired;
    }

    // Best effort, and quick: the page would otherwise keep offering to connect a companion that stopped waiting, until
    // it runs out by itself.
    private async Task TellCancelledAsync(string secret)
    {
        try
        {
            using var quick = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await _api.CancelConnectAsync(secret, quick.Token);
        }
        catch (Exception exception) when (exception is ApiException or OperationCanceledException or HttpRequestException)
        {
            Log.Info("Couldn't tell the website the connection was cancelled", ("error", exception.Message));
        }
    }

    public async Task PairAsync(string code, CancellationToken cancellation)
    {
        var normalized = string.Concat(code.Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();
        if (normalized.Length == 0)
        {
            throw new ApiException(ApiFailure.InvalidCode, "Enter the pairing code from the website.");
        }

        var response = await ReportAsync(() => _api.PairAsync(normalized, InstallationName(), cancellation));

        _tokens.Save(response.Token);
        Volatile.Write(ref _token, response.Token);
        RememberAccount(response.Installation, response.Players);
        Log.Info("Companion paired", ("installationId", response.Installation.Id));
        Changed?.Invoke();
    }

    public async Task VerifyAsync(CancellationToken cancellation)
    {
        if (Token is not { } token)
        {
            return;
        }

        try
        {
            var me = await ReportAsync(() => _api.GetMeAsync(token, cancellation));
            RememberAccount(me.Installation, me.Players);
        }
        catch (ApiException exception) when (exception.Failure == ApiFailure.Unauthorized)
        {
            Forget("The website no longer recognises this companion");
        }
        catch (ApiException exception)
        {
            Log.Warn("Account check failed", ("reason", exception.Message));
        }

        Changed?.Invoke();
    }

    public async Task<bool> DisconnectAsync(CancellationToken cancellation)
    {
        var revoked = true;

        if (Token is { } token)
        {
            try
            {
                await ReportAsync(() => RevokeAsync(token, cancellation));
            }
            catch (ApiException exception) when (exception.Failure != ApiFailure.Unauthorized)
            {
                revoked = false;
                Log.Warn("Token could not be revoked on the website", ("reason", exception.Message));
            }
            catch (ApiException)
            {
            }
        }

        Forget("Disconnected by the user");
        return revoked;
    }

    public void ReportUnauthorized() => Forget("The website refused the token");

    public void ReportServerStatus(ServerStatus status)
    {
        if (ServerStatus != status)
        {
            ServerStatus = status;
            Changed?.Invoke();
        }
    }

    private async Task<bool> RevokeAsync(string token, CancellationToken cancellation)
    {
        await _api.RevokeAsync(token, cancellation);
        return true;
    }

    private async Task<T> ReportAsync<T>(Func<Task<T>> call)
    {
        try
        {
            var result = await call();
            ServerStatus = ServerStatus.Online;
            return result;
        }
        catch (ApiException exception)
        {
            ServerStatus = exception.Failure is ApiFailure.Network or ApiFailure.Server ? ServerStatus.Unreachable : ServerStatus.Online;
            throw;
        }
    }

    private void RememberAccount(InstallationInfo installation, List<LinkedPlayer>? players)
    {
        var accounts = (players ?? []).Select(p => p.RiotId).Where(id => id.Length > 0).ToList();
        var known = _settings.Read(s => s.LinkedAccounts.ToHashSet(StringComparer.OrdinalIgnoreCase));

        _settings.Update(settings =>
        {
            settings.InstallationId = installation.Id;
            settings.InstallationName = installation.Name;
            settings.LinkedAccounts = accounts;
        });

        if (accounts.Any(account => !known.Contains(account)))
        {
            AccountsAdded?.Invoke();
        }
    }

    private void Forget(string reason)
    {
        if (Interlocked.Exchange(ref _token, null) is null)
        {
            return;
        }

        _tokens.Clear();
        _settings.Update(settings =>
        {
            settings.InstallationId = null;
            settings.InstallationName = null;
            settings.LinkedAccounts = [];
        });

        Log.Info("Token forgotten", ("reason", reason));
        Changed?.Invoke();
    }

    private static string InstallationName()
    {
        var name = Environment.MachineName.Trim();
        return name.Length switch
        {
            0 => "Windows PC",
            > 60 => name[..60],
            _ => name,
        };
    }
}
