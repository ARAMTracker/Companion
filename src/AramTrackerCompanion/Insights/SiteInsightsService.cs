using System.Collections.Concurrent;
using AramTrackerCompanion.Account;
using AramTrackerCompanion.Api;

namespace AramTrackerCompanion.Insights;

// The website's numbers for the app, fetched when first asked for and kept for a while. Every getter answers at once
// with what's kept (or null) and fetches in the background when that's missing or old; Changed says when it arrived.
// So the window never waits for the website, and a website that's down only means fewer numbers.
internal sealed class SiteInsightsService : ISiteNumbers
{
    private static readonly TimeSpan ChampionTableAge = TimeSpan.FromHours(1);
    private static readonly TimeSpan GuideAge = TimeSpan.FromHours(6);
    private static readonly TimeSpan MineAge = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan ScoutAge = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan ProgressAge = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan NowAge = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan RaceAge = TimeSpan.FromMinutes(3);
    private static readonly TimeSpan PicksAge = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan EveningsAge = TimeSpan.FromHours(3);

    // What changes with every game the owner plays.
    private static readonly string[] PerGame = ["mine", "progress", "achievements", "now", "games", "championgames", "myaugments", "picks", "race", "accounts", "event", "lobby"];
    private static readonly TimeSpan EarnedAge = TimeSpan.FromHours(1);
    private static readonly TimeSpan NotCountedAge = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan RetryAfterFailure = TimeSpan.FromMinutes(2);

    // A website without these endpoints yet (older than the app) answers 404. Asked again after this.
    private static readonly TimeSpan RetryAfterMissing = TimeSpan.FromHours(1);

    private readonly AramTrackerApiService _api;
    private readonly AuthenticationService _authentication;
    private readonly ConcurrentDictionary<string, Entry> _entries = new();
    // Endpoints the website answered 404 for, by kind (the key's first part), until they're asked again.
    private readonly ConcurrentDictionary<string, DateTimeOffset> _missing = new();
    private string? _token;

    public SiteInsightsService(AramTrackerApiService api, AuthenticationService authentication)
    {
        _api = api;
        _authentication = authentication;
    }

    public event Action? Changed;

    // False when the website doesn't offer champion numbers, so the app can say so instead of waiting.
    public bool Offered => IsOffered("champions");

    public bool MonthOffered => IsOffered("now");

    public ChampionTableResponse? Champions(int queueId) =>
        GetPublic($"champions:{queueId}", ChampionTableAge, (token, c) => _api.GetChampionsAsync(token, queueId, c));

    public ChampionGuideResponse? Guide(int queueId, int championId) =>
        championId <= 0 ? null : GetPublic($"guide:{queueId}:{championId}", GuideAge, (token, c) => _api.GetChampionGuideAsync(token, queueId, championId, c));

    public AugmentsResponse? Augments(int queueId) =>
        queueId != Game.Queues.Mayhem ? null : GetPublic($"augments:{queueId}", GuideAge, (token, c) => _api.GetAugmentsAsync(token, queueId, c));

    public ItemCatalogResponse? Items(int queueId) =>
        GetPublic($"items:{queueId}", GuideAge, (token, c) => _api.GetItemsAsync(token, queueId, c));

    public MyChampionsResponse? Mine(int queueId) =>
        Get($"mine:{queueId}", MineAge, (token, c) => _api.GetMyChampionsAsync(token, queueId, c));

    public IReadOnlyList<ScoutPlayer>? Scout(int queueId, IReadOnlyList<ScoutAsk> players)
    {
        if (players.Count == 0)
        {
            return null;
        }

        var key = $"scout:{queueId}:" + string.Join("|", players.Select(p => $"{p.GameName}#{p.TagLine}:{p.ChampionId}".ToLowerInvariant()));
        var answer = Get(key, ScoutAge, async (token, c) => await _api.ScoutAsync(token, new ScoutRequest(queueId, [.. players.Take(10)]), c));
        return answer?.Players;
    }

    // Quests, missions and level for the account the client is signed in to.
    public ProgressResponse? Progress(int queueId, string? riotId) =>
        Get($"progress:{queueId}:{riotId?.ToLowerInvariant()}", ProgressAge, (token, c) => _api.GetProgressAsync(token, queueId, riotId, c));

    // What a game earned. Asked again every little while until the website has counted the game, then kept.
    public GameEarnedResponse? GameEarned(string matchId, string? riotId) =>
        Get($"earned:{matchId}:{riotId?.ToLowerInvariant()}", EarnedAge, (token, c) => _api.GetGameEarnedAsync(token, matchId, riotId, c),
            earned => earned.Counted ? EarnedAge : NotCountedAge);

    // The month, the players around the owner and what the next game counts for.
    public LiveAchievementsResponse? LiveAchievements(int queueId, string? riotId) =>
        Get($"achievements:{queueId}:{riotId?.ToLowerInvariant()}", ProgressAge, (token, c) => _api.GetLiveAchievementsAsync(token, queueId, riotId, c));

    public NowResponse? Now(int queueId, string? riotId) =>
        Get($"now:{queueId}:{riotId?.ToLowerInvariant()}", NowAge, (token, c) => _api.GetNowAsync(token, queueId, riotId, c));

    public SiteGamesResponse? Games(int queueId, string? riotId) =>
        Get($"games:{queueId}:{riotId?.ToLowerInvariant()}", MineAge, (token, c) => _api.GetMyGamesAsync(token, queueId, riotId, c));

    public SiteGamesResponse? ChampionGames(int queueId, string? riotId, int championId) =>
        championId <= 0 ? null : Get($"championgames:{queueId}:{championId}:{riotId?.ToLowerInvariant()}", MineAge, (token, c) => _api.GetMyChampionGamesAsync(token, queueId, riotId, championId, c));

    public MyAugmentsResponse? MyAugments(int queueId, string? riotId) =>
        queueId != Game.Queues.Mayhem ? null : Get($"myaugments:{queueId}:{riotId?.ToLowerInvariant()}", MineAge, (token, c) => _api.GetMyAugmentsAsync(token, queueId, riotId, c));

    public EveningsResponse? Evenings(int queueId, string? riotId) =>
        Get($"evenings:{queueId}:{riotId?.ToLowerInvariant()}", EveningsAge, (token, c) => _api.GetEveningsAsync(token, queueId, riotId, c));

    public PicksResponse? Picks(int queueId, string? riotId) =>
        Get($"picks:{queueId}:{riotId?.ToLowerInvariant()}", PicksAge, (token, c) => _api.GetPicksAsync(token, queueId, riotId, c));

    public RaceResponse? Race(int queueId, string scope, string? riotId) =>
        Get($"race:{queueId}:{scope}:{riotId?.ToLowerInvariant()}", RaceAge, (token, c) => _api.GetRaceAsync(token, queueId, scope, riotId, c));

    public FriendsResponse? Friends(int queueId) =>
        Get($"friends:{queueId}", NowAge, (token, c) => _api.GetFriendsAsync(token, queueId, c));

    public AccountsResponse? Accounts(int queueId) =>
        Get($"accounts:{queueId}", MineAge, (token, c) => _api.GetAccountsAsync(token, queueId, c));

    public EventResponse? Event(int queueId, string? riotId) =>
        Get($"event:{queueId}:{riotId?.ToLowerInvariant()}", NowAge, (token, c) => _api.GetEventAsync(token, queueId, riotId, c));

    // The same people in another order are the same lobby.
    public LobbyResponse? Lobby(int queueId, IReadOnlyList<ScoutAsk> players) =>
        Get($"lobby:{queueId}:" + string.Join("|", players.Select(p => $"{p.GameName}#{p.TagLine}".ToLowerInvariant()).Order(StringComparer.Ordinal)), ScoutAge,
            (token, c) => _api.GetLobbyAsync(token, new LobbyRequest(queueId, [.. players]), c));

    // After a game the owner's own numbers change, so they're asked for again. What's kept stays on show meanwhile.
    public void RefreshMine()
    {
        foreach (var (key, entry) in _entries)
        {
            if (PerGame.Contains(key.Split(':')[0]))
            {
                lock (entry)
                {
                    entry.FetchedAt = null;
                    entry.FailedAt = null;
                }
            }
        }
    }

    // What anyone can see on the website, which is asked for before the companion is connected too.
    private static readonly string[] Public = ["champions", "guide", "items", "augments"];

    // The player's own numbers: asked only with a token.
    private T? Get<T>(string key, TimeSpan maxAge, Func<string, CancellationToken, Task<T>> fetch, Func<T, TimeSpan>? ageOf = null) where T : class =>
        Look(key, maxAge, (token, c) => token is null ? throw new InvalidOperationException("Asked without a token.") : fetch(token, c), ageOf);

    // What anyone can see on the website: asked with the token when there is one, and without before.
    private T? GetPublic<T>(string key, TimeSpan maxAge, Func<string?, CancellationToken, Task<T>> fetch) where T : class =>
        Look(key, maxAge, fetch);

    private T? Look<T>(string key, TimeSpan maxAge, Func<string?, CancellationToken, Task<T>> fetch, Func<T, TimeSpan>? ageOf = null) where T : class
    {
        var kind = key.Split(':')[0];

        var token = _authentication.Token;

        if ((token is null && !Public.Contains(kind)) || !IsOffered(kind))
        {
            return null;
        }

        // Another account's numbers aren't this one's.
        if (!string.Equals(Interlocked.Exchange(ref _token, token), token, StringComparison.Ordinal))
        {
            _entries.Clear();
        }

        var entry = _entries.GetOrAdd(key, _ => new Entry());
        var now = DateTimeOffset.UtcNow;

        lock (entry)
        {
            var age = ageOf is not null && entry.Value is T kept ? ageOf(kept) : maxAge;
            var stale = entry.FetchedAt is null || now - entry.FetchedAt > age;
            var waiting = entry.FailedAt is { } failed && now - failed < RetryAfterFailure;

            if (stale && !entry.Fetching && !waiting)
            {
                entry.Fetching = true;
                _ = FetchAsync(entry, kind, token, fetch);
            }

            return entry.Value as T;
        }
    }

    private bool IsOffered(string kind) => !_missing.TryGetValue(kind, out var until) || until < DateTimeOffset.UtcNow;

    private async Task FetchAsync<T>(Entry entry, string kind, string? token, Func<string?, CancellationToken, Task<T>> fetch)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            var value = await fetch(token, timeout.Token);

            lock (entry)
            {
                entry.Value = value;
                entry.FetchedAt = DateTimeOffset.UtcNow;
                entry.FailedAt = null;
            }

            Changed?.Invoke();
        }
        catch (ApiException exception)
        {
            lock (entry)
            {
                entry.FailedAt = DateTimeOffset.UtcNow;
            }

            if (exception.StatusCode is 404 or 405)
            {
                _missing[kind] = DateTimeOffset.UtcNow + RetryAfterMissing;
                Log.Info("The website doesn't offer these numbers yet", ("kind", kind));
                Changed?.Invoke();
            }
            else if (exception.Failure == ApiFailure.Unauthorized)
            {
                _authentication.ReportUnauthorized();
            }
            else
            {
                Log.Warn("Numbers from the website could not be fetched", ("reason", exception.Failure));
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or HttpRequestException)
        {
            lock (entry)
            {
                entry.FailedAt = DateTimeOffset.UtcNow;
            }
        }
        finally
        {
            lock (entry)
            {
                entry.Fetching = false;
            }
        }
    }

    private sealed class Entry
    {
        public object? Value { get; set; }

        public DateTimeOffset? FetchedAt { get; set; }

        public DateTimeOffset? FailedAt { get; set; }

        public bool Fetching { get; set; }
    }
}
