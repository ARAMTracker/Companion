using System.Globalization;
using System.Text.Json;
using AramTrackerCompanion.Game;
using AramTrackerCompanion.Settings;

namespace AramTrackerCompanion.Insights;

internal enum DamageKind
{
    Physical,
    Magic,
    Mixed,
}

// A champion as Data Dragon describes it: what kind of champion, and its 1 to 10 ratings for attack, defence and magic.
internal sealed record ChampionInfo(int Id, string Alias, string Name, IReadOnlyList<string> Tags, int Attack, int Defense, int Magic, double AttackRange)
{
    public bool IsRanged => AttackRange >= 300;

    public bool IsFrontline => Tags.Contains("Tank") || (Tags.Contains("Fighter") && Defense >= 5);

    public DamageKind Damage =>
        Magic + Attack == 0 ? DamageKind.Mixed
        : Magic >= Attack + 3 ? DamageKind.Magic
        : Attack >= Magic + 3 ? DamageKind.Physical
        : Magic > Attack ? DamageKind.Magic
        : Attack > Magic ? DamageKind.Physical
        : DamageKind.Mixed;

    public string PrimaryTag => Tags.Count > 0 ? Tags[0] : "";
}

// Champion data from Data Dragon, Riot's public static data. Fetched once a day and kept on disk, so the app works
// offline with what it had. Until then, the League client's own champion list stands in, with fewer details.
internal sealed class ChampionCatalog : IDisposable
{
    private const string VersionsUrl = "https://ddragon.leagueoflegends.com/api/versions.json";
    private const string ChampionsUrl = "https://ddragon.leagueoflegends.com/cdn/{0}/data/en_US/champion.json";
    private static readonly TimeSpan RefreshAfter = TimeSpan.FromHours(20);

    private readonly HttpClient _http;
    private readonly string _cachePath;
    private volatile IReadOnlyDictionary<int, ChampionInfo> _champions = new Dictionary<int, ChampionInfo>();

    public ChampionCatalog(string dataDirectory, HttpMessageHandler? handler = null)
    {
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromSeconds(20);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.UserAgent);

        var directory = Path.Combine(dataDirectory, "cache");
        Directory.CreateDirectory(directory);
        _cachePath = Path.Combine(directory, "champions.json");
    }

    public event Action? Changed;

    public string? Version { get; private set; }

    public IReadOnlyDictionary<int, ChampionInfo> Champions => _champions;

    public ChampionInfo? Find(int id) => _champions.TryGetValue(id, out var champion) ? champion : null;

    public async Task LoadAsync(CancellationToken cancellation)
    {
        var cached = ReadCache();

        if (cached is not null)
        {
            Use(cached.Value.Version, cached.Value.Champions);
        }

        if (cached is { } fresh && DateTimeOffset.UtcNow - fresh.FetchedAt < RefreshAfter)
        {
            return;
        }

        try
        {
            using var versions = JsonDocument.Parse(await _http.GetStringAsync(VersionsUrl, cancellation));
            var latest = versions.RootElement.ValueKind == JsonValueKind.Array && versions.RootElement.GetArrayLength() > 0
                ? versions.RootElement[0].GetString()
                : null;

            if (latest is null)
            {
                return;
            }

            var json = await _http.GetStringAsync(string.Format(CultureInfo.InvariantCulture, ChampionsUrl, latest), cancellation);
            var champions = Parse(json);

            if (champions.Count < 100)
            {
                Log.Warn("Data Dragon sent a short champion list", ("count", champions.Count));
                return;
            }

            Use(latest, champions);
            WriteCache(latest, champions);
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or IOException or TaskCanceledException)
        {
            Log.Warn("Champion data could not be fetched, using what's kept", ("reason", exception.Message));
        }
    }

    // The League client's list fills in champions Data Dragon doesn't have yet, such as one released today.
    public IReadOnlyDictionary<int, ChampionInfo> With(GameSnapshot snapshot)
    {
        var known = _champions;

        if (snapshot.ClientChampions.Count == 0 || snapshot.ClientChampions.Keys.All(known.ContainsKey))
        {
            return known;
        }

        var merged = new Dictionary<int, ChampionInfo>(known);

        foreach (var (id, (alias, name, roles)) in snapshot.ClientChampions)
        {
            if (!merged.ContainsKey(id))
            {
                var tags = roles.Select(role => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(role)).ToList();
                var magic = tags.Contains("Mage") ? 8 : 3;
                var attack = tags.Contains("Marksman") || tags.Contains("Fighter") || tags.Contains("Assassin") ? 8 : 3;
                merged[id] = new ChampionInfo(id, alias, name, tags, attack, tags.Contains("Tank") ? 8 : 4, magic, tags.Contains("Marksman") || tags.Contains("Mage") ? 550 : 175);
            }
        }

        return merged;
    }

    public void Dispose() => _http.Dispose();

    internal static Dictionary<int, ChampionInfo> Parse(string json)
    {
        var champions = new Dictionary<int, ChampionInfo>();
        using var document = JsonDocument.Parse(json);

        if (!document.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
        {
            return champions;
        }

        foreach (var entry in data.EnumerateObject())
        {
            var champion = entry.Value;

            if (!int.TryParse(J.Str(champion, "key"), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                || J.Str(champion, "id") is not { Length: > 0 } alias)
            {
                continue;
            }

            var info = champion.TryGetProperty("info", out var i) ? i : default;
            var stats = champion.TryGetProperty("stats", out var s) ? s : default;

            champions[id] = new ChampionInfo(
                id,
                alias,
                J.Str(champion, "name") ?? alias,
                J.Arr(champion, "tags").Where(t => t.ValueKind == JsonValueKind.String).Select(t => t.GetString()!).ToList(),
                J.Int(info, "attack") ?? 0,
                J.Int(info, "defense") ?? 0,
                J.Int(info, "magic") ?? 0,
                J.Dbl(stats, "attackrange") ?? 0);
        }

        return champions;
    }

    private void Use(string version, IReadOnlyDictionary<int, ChampionInfo> champions)
    {
        Version = version;
        _champions = champions;
        Changed?.Invoke();
    }

    private (string Version, DateTimeOffset FetchedAt, Dictionary<int, ChampionInfo> Champions)? ReadCache()
    {
        try
        {
            if (!File.Exists(_cachePath))
            {
                return null;
            }

            var cache = JsonSerializer.Deserialize<CatalogCache>(File.ReadAllText(_cachePath));

            return cache is { Version.Length: > 0, Champions.Count: > 0 }
                ? (cache.Version, cache.FetchedAt, cache.Champions.ToDictionary(c => c.Id))
                : null;
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void WriteCache(string version, Dictionary<int, ChampionInfo> champions)
    {
        try
        {
            AtomicFile.WriteAllText(_cachePath, JsonSerializer.Serialize(new CatalogCache(version, DateTimeOffset.UtcNow, champions.Values.ToList())));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.Warn("Champion data could not be kept", ("reason", exception.Message));
        }
    }

    private sealed record CatalogCache(string Version, DateTimeOffset FetchedAt, List<ChampionInfo> Champions);
}
