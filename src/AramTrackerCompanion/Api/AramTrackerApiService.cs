using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AramTrackerCompanion.Api;

internal sealed class AramTrackerApiService : IDisposable
{
    public const int MaxMatchesPerRequest = 10;

    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DictionaryKeyPolicy = null,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly HttpClient _http;
    private readonly Uri _baseUri;

    public AramTrackerApiService(string baseUrl, HttpMessageHandler? handler = null)
    {
        _baseUri = ValidateBaseUrl(baseUrl);
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromSeconds(20);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.UserAgent);
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    public Uri WebsiteSettingsUrl => new(_baseUri, "/settings?tab=companion");

    public Task<PairResponse> PairAsync(string code, string installationName, CancellationToken cancellation) =>
        SendAsync<PairResponse>(HttpMethod.Post, "pair", null, new PairRequest(code, installationName, AppInfo.Version), cancellation);

    // What anyone can see on the website (champions, builds, items, augments) is asked without a token before the
    // companion is connected.
    public Task<ConnectStarted> StartConnectAsync(string installationName, string? riotId, CancellationToken cancellation) =>
        SendAsync<ConnectStarted>(HttpMethod.Post, "connect", null, new ConnectRequest(installationName, riotId), cancellation);

    public Task<ConnectAnswer> PollConnectAsync(string secret, CancellationToken cancellation) =>
        SendAsync<ConnectAnswer>(HttpMethod.Post, "connect/poll", null, new ConnectPollRequest(secret), cancellation);

    // Stopped waiting (Cancel), so the page stops offering to connect this companion.
    public async Task CancelConnectAsync(string secret, CancellationToken cancellation)
    {
        using var response = await SendAsync(HttpMethod.Post, "connect/cancel", null, new ConnectPollRequest(secret), cancellation);
    }

    public Task<MeResponse> GetMeAsync(string token, CancellationToken cancellation) =>
        SendAsync<MeResponse>(HttpMethod.Get, "me", token, null, cancellation);

    public async Task RevokeAsync(string token, CancellationToken cancellation)
    {
        using var response = await SendAsync(HttpMethod.Delete, "installation", token, null, cancellation);
    }

    public Task<SubmitResponse> SubmitMatchesAsync(string token, IReadOnlyList<MatchSubmission> matches, CancellationToken cancellation) =>
        SendAsync<SubmitResponse>(HttpMethod.Post, "matches", token, new SubmitRequest(matches), cancellation);

    public Task<HeartbeatResponse> HeartbeatAsync(string token, HeartbeatRequest status, CancellationToken cancellation) =>
        SendAsync<HeartbeatResponse>(HttpMethod.Post, "heartbeat", token, status, cancellation);

    public async Task PresenceAsync(string token, PresenceRequest request, CancellationToken cancellation)
    {
        using var response = await SendAsync(HttpMethod.Post, "presence", token, request, cancellation);
    }

    public Task<ReleaseResponse> GetReleaseAsync(CancellationToken cancellation) =>
        SendAsync<ReleaseResponse>(HttpMethod.Get, "release", null, null, cancellation);

    public Task<ChampionTableResponse> GetChampionsAsync(string? token, int queueId, CancellationToken cancellation) =>
        SendAsync<ChampionTableResponse>(HttpMethod.Get, $"champions?queue={queueId}", token, null, cancellation);

    public Task<ChampionGuideResponse> GetChampionGuideAsync(string? token, int queueId, int championId, CancellationToken cancellation) =>
        SendAsync<ChampionGuideResponse>(HttpMethod.Get, $"champions/{championId}?queue={queueId}", token, null, cancellation);

    public Task<AugmentsResponse> GetAugmentsAsync(string? token, int queueId, CancellationToken cancellation) =>
        SendAsync<AugmentsResponse>(HttpMethod.Get, $"augments?queue={queueId}", token, null, cancellation);

    public Task<ItemCatalogResponse> GetItemsAsync(string? token, int queueId, CancellationToken cancellation) =>
        SendAsync<ItemCatalogResponse>(HttpMethod.Get, $"items?queue={queueId}", token, null, cancellation);

    public Task<MyChampionsResponse> GetMyChampionsAsync(string token, int queueId, CancellationToken cancellation) =>
        SendAsync<MyChampionsResponse>(HttpMethod.Get, $"me/champions?queue={queueId}", token, null, cancellation);

    public Task<ScoutResponse> ScoutAsync(string token, ScoutRequest request, CancellationToken cancellation) =>
        SendAsync<ScoutResponse>(HttpMethod.Post, "scout", token, request, cancellation);

    public Task<ProgressResponse> GetProgressAsync(string token, int queueId, string? riotId, CancellationToken cancellation) =>
        SendAsync<ProgressResponse>(HttpMethod.Get, $"me/progress?queue={queueId}{RiotIdQuery(riotId)}", token, null, cancellation);

    public Task<GameEarnedResponse> GetGameEarnedAsync(string token, string matchId, string? riotId, CancellationToken cancellation) =>
        SendAsync<GameEarnedResponse>(HttpMethod.Get, $"me/games/{Uri.EscapeDataString(matchId)}?{RiotIdQuery(riotId).TrimStart('&')}", token, null, cancellation);

    public Task<NowResponse> GetNowAsync(string token, int queueId, string? riotId, CancellationToken cancellation) =>
        SendAsync<NowResponse>(HttpMethod.Get, $"me/now?queue={queueId}{RiotIdQuery(riotId)}", token, null, cancellation);

    public Task<SiteGamesResponse> GetMyGamesAsync(string token, int queueId, string? riotId, CancellationToken cancellation) =>
        SendAsync<SiteGamesResponse>(HttpMethod.Get, $"me/games?queue={queueId}{RiotIdQuery(riotId)}", token, null, cancellation);

    // The latest few on one champion, however long ago. A website from before it gives the latest games instead.
    public Task<SiteGamesResponse> GetMyChampionGamesAsync(string token, int queueId, string? riotId, int championId, CancellationToken cancellation) =>
        SendAsync<SiteGamesResponse>(HttpMethod.Get, $"me/games?queue={queueId}&champion={championId}{RiotIdQuery(riotId)}", token, null, cancellation);

    public Task<MyAugmentsResponse> GetMyAugmentsAsync(string token, int queueId, string? riotId, CancellationToken cancellation) =>
        SendAsync<MyAugmentsResponse>(HttpMethod.Get, $"me/augments?queue={queueId}{RiotIdQuery(riotId)}", token, null, cancellation);

    public Task<EveningsResponse> GetEveningsAsync(string token, int queueId, string? riotId, CancellationToken cancellation) =>
        SendAsync<EveningsResponse>(HttpMethod.Get, $"me/evenings?queue={queueId}{RiotIdQuery(riotId)}", token, null, cancellation);

    public Task<LiveAchievementsResponse> GetLiveAchievementsAsync(string token, int queueId, string? riotId, CancellationToken cancellation) =>
        SendAsync<LiveAchievementsResponse>(HttpMethod.Get, $"me/achievements?queue={queueId}{RiotIdQuery(riotId)}", token, null, cancellation);

    public Task<PicksResponse> GetPicksAsync(string token, int queueId, string? riotId, CancellationToken cancellation) =>
        SendAsync<PicksResponse>(HttpMethod.Get, $"me/picks?queue={queueId}{RiotIdQuery(riotId)}", token, null, cancellation);

    public Task<RaceResponse> GetRaceAsync(string token, int queueId, string scope, string? riotId, CancellationToken cancellation) =>
        SendAsync<RaceResponse>(HttpMethod.Get, $"me/race?queue={queueId}&scope={scope}{RiotIdQuery(riotId)}", token, null, cancellation);

    public Task<FriendsResponse> GetFriendsAsync(string token, int queueId, CancellationToken cancellation) =>
        SendAsync<FriendsResponse>(HttpMethod.Get, $"me/friends?queue={queueId}", token, null, cancellation);

    public Task<AccountsResponse> GetAccountsAsync(string token, int queueId, CancellationToken cancellation) =>
        SendAsync<AccountsResponse>(HttpMethod.Get, $"me/accounts?queue={queueId}", token, null, cancellation);

    private static string RiotIdQuery(string? riotId) => string.IsNullOrEmpty(riotId) ? "" : "&riot_id=" + Uri.EscapeDataString(riotId);

    // The website's address, for links the app opens: the same host the API is on.
    public Uri Website => new(_baseUri, "/");

    public Task<EventResponse> GetEventAsync(string token, int queueId, string? riotId, CancellationToken cancellation) =>
        SendAsync<EventResponse>(HttpMethod.Get, $"me/event?queue={queueId}" + (riotId is null ? "" : $"&riot_id={Uri.EscapeDataString(riotId)}"), token, null, cancellation);

    public Task<LobbyResponse> GetLobbyAsync(string token, LobbyRequest lobby, CancellationToken cancellation) =>
        SendAsync<LobbyResponse>(HttpMethod.Post, "lobby", token, lobby, cancellation);

    public Task<ProblemResponse> ReportProblemAsync(string token, ProblemRequest problem, CancellationToken cancellation) =>
        SendAsync<ProblemResponse>(HttpMethod.Post, "problems", token, problem, cancellation);

    public void Dispose() => _http.Dispose();

    internal static Uri ValidateBaseUrl(string baseUrl)
    {
        if (!Uri.TryCreate(baseUrl.TrimEnd('/') + "/", UriKind.Absolute, out var uri))
        {
            throw new ArgumentException($"The API address '{baseUrl}' is not a valid URL.");
        }

        if (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback))
        {
            throw new ArgumentException("The API address must use HTTPS.");
        }

        return uri;
    }

    private async Task<T> SendAsync<T>(HttpMethod method, string path, string? token, object? body, CancellationToken cancellation)
    {
        using var response = await SendAsync(method, path, token, body, cancellation);

        try
        {
            return await response.Content.ReadFromJsonAsync<T>(Json, cancellation)
                ?? throw new ApiException(ApiFailure.Server, "ARAM Tracker sent an empty answer.");
        }
        catch (JsonException exception)
        {
            throw new ApiException(ApiFailure.Server, "ARAM Tracker sent an answer that could not be read.", inner: exception);
        }
    }

    private async Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string? token, object? body, CancellationToken cancellation)
    {
        using var request = new HttpRequestMessage(method, new Uri(_baseUri, path));

        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body, body.GetType(), options: Json);
        }

        HttpResponseMessage response;

        try
        {
            response = await _http.SendAsync(request, cancellation);
        }
        catch (HttpRequestException exception)
        {
            throw new ApiException(ApiFailure.Network, "ARAM Tracker could not be reached.", inner: exception);
        }
        catch (OperationCanceledException exception) when (!cancellation.IsCancellationRequested)
        {
            throw new ApiException(ApiFailure.Network, "ARAM Tracker took too long to answer.", inner: exception);
        }

        if (response.IsSuccessStatusCode)
        {
            return response;
        }

        using (response)
        {
            throw await ToExceptionAsync(response, cancellation);
        }
    }

    private static async Task<ApiException> ToExceptionAsync(HttpResponseMessage response, CancellationToken cancellation)
    {
        var (code, message) = await ReadErrorAsync(response, cancellation);
        var status = (int)response.StatusCode;

        if (status >= 500)
        {
            return new ApiException(ApiFailure.Server, $"ARAM Tracker had a problem ({status}).", statusCode: status);
        }

        return response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => new ApiException(ApiFailure.Unauthorized, message ?? "This companion is no longer connected.", statusCode: status),
            HttpStatusCode.TooManyRequests => new ApiException(
                ApiFailure.RateLimited,
                "Too many requests. Trying again shortly.",
                response.Headers.RetryAfter?.Delta ?? TimeSpan.FromSeconds(60),
                statusCode: status),
            _ => new ApiException(
                code switch
                {
                    "invalid_code" => ApiFailure.InvalidCode,
                    "too_many_installations" => ApiFailure.TooManyInstallations,
                    _ => ApiFailure.Refused,
                },
                message ?? $"ARAM Tracker refused the request ({status}).",
                statusCode: status),
        };
    }

    private static async Task<(string? Code, string? Message)> ReadErrorAsync(HttpResponseMessage response, CancellationToken cancellation)
    {
        try
        {
            using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellation));
            var root = document.RootElement;

            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.Object)
            {
                return (ReadString(error, "code"), ReadString(error, "message"));
            }

            return (null, root.ValueKind == JsonValueKind.Object ? ReadString(root, "message") : null);
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }

    private static string? ReadString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
}
