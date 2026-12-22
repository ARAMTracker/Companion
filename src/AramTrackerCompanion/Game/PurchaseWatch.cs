using System.Text.Json;
using AramTrackerCompanion.Api;
using AramTrackerCompanion.Settings;

namespace AramTrackerCompanion.Game;

// What everyone in a game bought and when, followed from the game's own data, which lists all ten players' items. The
// League client's timeline of a Mayhem game has no purchases, so this is the only way to them, and they go with the
// game for the website's build guide: the order items are finished in, and what players start with.
//
// An item is bought when a player holds more of it than at the last read, two seconds before. Parts bought and
// combined between two reads aren't seen, but a finished item always is, which is what the order is read from. Items
// that aren't bought are left out: those the game says cost nothing (Poro-Snax), and those that only come from
// another (Muramana from Manamune). Not kept for a game joined late or read with a long gap, where times would be
// wrong.
internal sealed class PurchaseWatch(PurchaseStore store, Func<int, bool>? purchasable = null)
{
    // The website's start is the first minute: a game first read later than that may have missed it.
    private const double LatestFirstRead = 60;

    // Purchases in a longer gap than this between two reads would get the wrong time.
    private const double LongestGap = 45;

    private const int Most = 80;

    private readonly Dictionary<string, Dictionary<int, int>> _held = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<long[]>> _bought = new(StringComparer.Ordinal);
    private long? _game;
    private double _lastRead;
    private bool _broken;

    public void See(GameSnapshot snapshot)
    {
        if (snapshot.MadeUp)
        {
            return;
        }

        var playing = snapshot.InGame && snapshot.GameId is not null;

        if (_game is { } game && (!playing || snapshot.GameId != game))
        {
            Finish();
        }

        if (!playing || snapshot.Live is not { Players.Count: > 0 } live)
        {
            return;
        }

        if (_game is null)
        {
            _game = snapshot.GameId;
            _broken = live.GameTime > LatestFirstRead;
        }
        else if (live.GameTime - _lastRead > LongestGap)
        {
            _broken = true;
        }

        _lastRead = Math.Max(_lastRead, live.GameTime);
        var seconds = (long)Math.Max(0, live.GameTime);

        foreach (var player in live.Players)
        {
            if (PurchaseStore.Key(player.GameName, player.TagLine) is not { } key)
            {
                continue;
            }

            var now = new Dictionary<int, int>();
            var slot = new Dictionary<int, int>();

            foreach (var item in player.Items.Where(Bought))
            {
                now[item.Id] = now.GetValueOrDefault(item.Id) + item.Count;
                slot.TryAdd(item.Id, item.Slot);
            }

            var before = _held.GetValueOrDefault(key);

            // A read without a player's items is a read that went wrong (nobody sells everything at once): with it, the
            // next read would buy them all again.
            if (now.Count == 0 && before is { Count: >= 2 })
            {
                continue;
            }

            var list = _bought.TryGetValue(key, out var existing) ? existing : _bought[key] = [];

            // Bought between the same two reads: in the order they sit in, which is the order they were bought in.
            foreach (var (id, count) in now.OrderBy(entry => slot[entry.Key]))
            {
                for (var held = before?.GetValueOrDefault(id) ?? 0; held < count && list.Count < Most; held++)
                {
                    list.Add([id, seconds]);
                }
            }

            _held[key] = now;
        }
    }

    private bool Bought(LiveItem item) => item.Price != 0 && (purchasable?.Invoke(item.Id) ?? true);

    private void Finish()
    {
        var bought = _bought.Where(player => player.Value.Count > 0).ToDictionary(player => player.Key, player => player.Value);

        if (!_broken && _game is { } game && bought.Count > 0)
        {
            store.Keep(game, bought);
            Log.Info("Purchases kept", ("gameId", game), ("players", bought.Count));
        }
        else if (_game is { } skipped)
        {
            Log.Info("Purchases not kept", ("gameId", skipped), ("reason", _broken ? "joined late or read with a gap" : "nothing bought"));
        }

        _held.Clear();
        _bought.Clear();
        _game = null;
        _lastRead = 0;
        _broken = false;
    }
}

// Everyone's purchases in the last games, by game id and Riot ID, until the game is sent: purchases.json. A game's are
// taken out when it's sent, and only the last few are kept.
internal sealed class PurchaseStore
{
    private const int Kept = 10;

    private readonly string _path;
    private readonly object _gate = new();
    private readonly List<KeptPurchases> _games;

    public PurchaseStore(string directory)
    {
        _path = Path.Combine(directory, "purchases.json");
        _games = Load();
    }

    // A player's Riot ID as the game and the match history both write it, without case.
    public static string? Key(string? gameName, string? tagLine) =>
        string.IsNullOrWhiteSpace(gameName) ? null : $"{gameName.Trim()}#{tagLine?.Trim()}".ToLowerInvariant();

    public void Keep(long gameId, Dictionary<string, List<long[]>> byPlayer)
    {
        lock (_gate)
        {
            _games.RemoveAll(g => g.GameId == gameId);
            _games.Add(new KeptPurchases(gameId, byPlayer));

            if (_games.Count > Kept)
            {
                _games.RemoveRange(0, _games.Count - Kept);
            }

            Save();
        }
    }

    // Puts a game's purchases on the players who have none yet, and forgets them. Says for how many.
    public int FillInto(long gameId, MatchSubmission match)
    {
        lock (_gate)
        {
            if (_games.FindLast(g => g.GameId == gameId) is not { } kept)
            {
                return 0;
            }

            var filled = 0;

            foreach (var player in match.Participants.Where(p => p.Purchases is null))
            {
                if (Key(player.GameName, player.TagLine) is { } key && kept.ByPlayer.TryGetValue(key, out var bought) && bought.Count > 0)
                {
                    player.Purchases = bought;
                    filled++;
                }
            }

            _games.RemoveAll(g => g.GameId == gameId);
            Save();
            return filled;
        }
    }

    public bool Has(long gameId)
    {
        lock (_gate)
        {
            return _games.Any(g => g.GameId == gameId);
        }
    }

    private List<KeptPurchases> Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                return JsonSerializer.Deserialize<List<KeptPurchases>>(File.ReadAllText(_path)) ?? [];
            }
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Error("Reading the kept purchases failed", exception);
        }

        return [];
    }

    private void Save()
    {
        try
        {
            AtomicFile.WriteAllText(_path, JsonSerializer.Serialize(_games));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.Error("Keeping purchases failed", exception);
        }
    }
}

internal sealed record KeptPurchases(long GameId, Dictionary<string, List<long[]>> ByPlayer);
