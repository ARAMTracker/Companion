using System.Globalization;
using System.Text.Json;
using AramTrackerCompanion.Settings;

namespace AramTrackerCompanion.Game;

// The highlights of the games the app watched, by game id, so the result and the evening's picture still have them
// after the game and after a restart. Kept on this PC only, for the last 300 games. A made-up game's are kept in memory.
internal sealed class MomentStore
{
    private const int Most = 300;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly object _gate = new();
    private readonly string _path;
    private readonly Dictionary<long, Kept> _games;
    private readonly Dictionary<long, Kept> _madeUp = [];

    public MomentStore(string directory)
    {
        _path = Path.Combine(directory, "moments.json");
        _games = Load();
    }

    // The game in progress: its highlights are kept when they've changed.
    public void Note(GameSnapshot snapshot)
    {
        if (snapshot.GameId is not { } id || snapshot.Live?.Moments is not { Count: > 0 } moments)
        {
            return;
        }

        string? json = null;

        lock (_gate)
        {
            var into = snapshot.MadeUp ? _madeUp : _games;

            if (into.TryGetValue(id, out var known) && known.Moments.SequenceEqual(moments))
            {
                return;
            }

            into[id] = new Kept(id, DateTimeOffset.UtcNow, [.. moments]);

            if (!snapshot.MadeUp)
            {
                foreach (var old in _games.Values.OrderByDescending(k => k.At).Skip(Most).ToList())
                {
                    _games.Remove(old.GameId);
                }

                json = JsonSerializer.Serialize(_games.Values.ToList(), Json);
            }
        }

        if (json is not null)
        {
            try
            {
                AtomicFile.WriteAllText(_path, json);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                Log.Warn("Keeping the game's highlights failed", ("error", exception.Message));
            }
        }
    }

    // A game's highlights by its match id ("EUW1_7390000001", the game id after the platform), or none.
    public IReadOnlyList<Moment> For(string matchId)
    {
        if (!long.TryParse(matchId[(matchId.LastIndexOf('_') + 1)..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var id))
        {
            return [];
        }

        lock (_gate)
        {
            return _madeUp.GetValueOrDefault(id)?.Moments ?? _games.GetValueOrDefault(id)?.Moments ?? [];
        }
    }

    private Dictionary<long, Kept> Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                return (JsonSerializer.Deserialize<List<Kept>>(File.ReadAllText(_path), Json) ?? [])
                    .Where(k => k.Moments is { Count: > 0 })
                    .DistinctBy(k => k.GameId)
                    .ToDictionary(k => k.GameId);
            }
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Warn("Reading the kept highlights failed", ("error", exception.Message));
        }

        return [];
    }

    private sealed record Kept(long GameId, DateTimeOffset At, List<Moment> Moments);
}
