using System.Globalization;
using System.Text.Json;
using AramTrackerCompanion.Game;
using AramTrackerCompanion.Settings;

namespace AramTrackerCompanion.Insights;

// An item as Data Dragon describes it: its whole price, the items it's built from, and the armor and magic resist it
// gives. Purchasable is false for one that only comes another way, such as Muramana from Manamune.
internal sealed record ItemInfo(int Id, string Name, int Gold, IReadOnlyList<int> From, int Armor, int MagicResist, bool Purchasable);

// Item data from Data Dragon, Riot's public static data, for Howling Abyss: the map ARAM and Mayhem are played on. In a
// game it says what's left to pay for the next item and what the other team's items give them. Fetched once a day and
// kept on disk, like the champions, so it works offline with what it had.
internal sealed class ItemCatalog : IDisposable
{
    private const string VersionsUrl = "https://ddragon.leagueoflegends.com/api/versions.json";
    private const string ItemsUrl = "https://ddragon.leagueoflegends.com/cdn/{0}/data/en_US/item.json";
    private const string HowlingAbyss = "12";

    // An item is built from three or four others at most, and those from a few more: deeper is a mistake in the data.
    private const int Deepest = 4;

    private static readonly TimeSpan RefreshAfter = TimeSpan.FromHours(20);

    private readonly HttpClient _http;
    private readonly string _cachePath;
    private volatile IReadOnlyDictionary<int, ItemInfo> _items = new Dictionary<int, ItemInfo>();

    public ItemCatalog(string dataDirectory, HttpMessageHandler? handler = null)
    {
        _http = handler is null ? new HttpClient() : new HttpClient(handler);
        _http.Timeout = TimeSpan.FromSeconds(30);
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.UserAgent);

        var directory = Path.Combine(dataDirectory, "cache");
        Directory.CreateDirectory(directory);
        _cachePath = Path.Combine(directory, "items.json");
    }

    public event Action? Changed;

    public IReadOnlyDictionary<int, ItemInfo> Items => _items;

    public ItemInfo? Find(int id) => _items.TryGetValue(id, out var item) ? item : null;

    public async Task LoadAsync(CancellationToken cancellation)
    {
        var cached = ReadCache();

        if (cached is not null)
        {
            Use(cached.Value.Items);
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

            var items = Parse(await _http.GetStringAsync(string.Format(CultureInfo.InvariantCulture, ItemsUrl, latest), cancellation));

            if (items.Count < 100)
            {
                Log.Warn("Data Dragon sent a short item list", ("count", items.Count));
                return;
            }

            Use(items);
            WriteCache(latest, items);
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or IOException or TaskCanceledException)
        {
            Log.Warn("Item data could not be fetched, using what's kept", ("reason", exception.Message));
        }
    }

    // The items asked for and every item they're built from, down to the ones built from nothing, each once. An id
    // Data Dragon doesn't have is left out.
    public List<ItemInfo> WithParts(IEnumerable<int> ids)
    {
        var items = _items;
        var found = new Dictionary<int, ItemInfo>();

        void Add(int id, int depth)
        {
            if (depth > Deepest || found.ContainsKey(id) || !items.TryGetValue(id, out var item))
            {
                return;
            }

            found[id] = item;

            foreach (var part in item.From)
            {
                Add(part, depth + 1);
            }
        }

        foreach (var id in ids)
        {
            Add(id, 0);
        }

        return [.. found.Values];
    }

    public void Dispose() => _http.Dispose();

    internal static Dictionary<int, ItemInfo> Parse(string json)
    {
        var items = new Dictionary<int, ItemInfo>();
        using var document = JsonDocument.Parse(json);

        if (!document.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
        {
            return items;
        }

        foreach (var entry in data.EnumerateObject())
        {
            var item = entry.Value;

            if (!int.TryParse(entry.Name, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                || J.Str(item, "name") is not { Length: > 0 } name
                || !item.TryGetProperty("maps", out var maps)
                || J.Bool(maps, HowlingAbyss) != true)
            {
                continue;
            }

            var gold = item.TryGetProperty("gold", out var g) ? g : default;
            var stats = item.TryGetProperty("stats", out var s) ? s : default;

            items[id] = new ItemInfo(
                id,
                name,
                J.Int(gold, "total") ?? 0,
                [.. J.Arr(item, "from").Select(part => int.TryParse(part.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var from) ? from : 0).Where(from => from > 0)],
                (int)Math.Round(J.Dbl(stats, "FlatArmorMod") ?? 0),
                (int)Math.Round(J.Dbl(stats, "FlatSpellBlockMod") ?? 0),
                J.Bool(gold, "purchasable") ?? false);
        }

        return items;
    }

    // The items to go by from now on: Data Dragon's, or what was kept of them.
    internal void Use(IReadOnlyDictionary<int, ItemInfo> items)
    {
        _items = items;
        Changed?.Invoke();
    }

    private (string Version, DateTimeOffset FetchedAt, Dictionary<int, ItemInfo> Items)? ReadCache()
    {
        try
        {
            if (!File.Exists(_cachePath))
            {
                return null;
            }

            var cache = JsonSerializer.Deserialize<ItemCache>(File.ReadAllText(_cachePath));

            return cache is { Version.Length: > 0, Items.Count: > 0 }
                ? (cache.Version, cache.FetchedAt, cache.Items.ToDictionary(i => i.Id))
                : null;
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private void WriteCache(string version, Dictionary<int, ItemInfo> items)
    {
        try
        {
            AtomicFile.WriteAllText(_cachePath, JsonSerializer.Serialize(new ItemCache(version, DateTimeOffset.UtcNow, [.. items.Values])));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.Warn("Item data could not be kept", ("reason", exception.Message));
        }
    }

    private sealed record ItemCache(string Version, DateTimeOffset FetchedAt, List<ItemInfo> Items);
}
