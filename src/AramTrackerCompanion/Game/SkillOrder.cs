using System.Text.Json;
using AramTrackerCompanion.Settings;

namespace AramTrackerCompanion.Game;

// A skill order: the ability each level's point went to, as letters, first level first, like "QWEQQRQEQ". The game
// only says how many points each ability has, read every two seconds, so points that came between two reads are put
// in the order the abilities end up maxed in. That only matters for the three points spent at the start.
internal static class SkillOrder
{
    public const int MaxLevels = 18;

    // Fewer points than this don't say which ability is maxed first, and aren't sent.
    public const int MinLevels = 9;

    // The letters for the points that came between two reads.
    public static string Step(LiveAbilities before, LiveAbilities now)
    {
        var step = "";

        foreach (var slot in "QWER")
        {
            step += new string(slot, Math.Max(0, now.Of(slot) - before.Of(slot)));
        }

        return step;
    }

    // The order the basic abilities are maxed in, like "QEW": the first to get five points first, then more points,
    // then the one that got its first point earlier.
    public static string MaxOrder(IReadOnlyList<string> steps)
    {
        var points = new Dictionary<char, int> { ['Q'] = 0, ['W'] = 0, ['E'] = 0 };
        var maxedAt = new Dictionary<char, int>();
        var firstAt = new Dictionary<char, int>();

        for (var index = 0; index < steps.Count; index++)
        {
            foreach (var slot in steps[index].Where(points.ContainsKey))
            {
                points[slot]++;
                firstAt.TryAdd(slot, index);

                if (points[slot] == 5)
                {
                    maxedAt[slot] = index;
                }
            }
        }

        return new string([.. "QWE"
            .OrderBy(slot => maxedAt.GetValueOrDefault(slot, int.MaxValue))
            .ThenByDescending(slot => points[slot])
            .ThenBy(slot => firstAt.GetValueOrDefault(slot, int.MaxValue))]);
    }

    // The whole order, each step's points in the order the abilities end up maxed in, R last.
    public static string Join(IReadOnlyList<string> steps)
    {
        var priority = MaxOrder(steps) + "R";
        var order = string.Concat(steps.Select(step => new string([.. step.OrderBy(slot => priority.IndexOf(slot))])));

        return order.Length > MaxLevels ? order[..MaxLevels] : order;
    }
}

// Follows the player's ability points while a game is played, from the game's own data, and keeps the game's skill
// order when it ends, for the upload. Not for a game it joined late: the order of the points before it can't be known.
internal sealed class SkillOrderWatch(SkillOrderStore store)
{
    // The points that can be in before the game first answers: the three a game starts with, and the R that Jayce,
    // Elise and Nidalee have from the start.
    private const int MostBeforeFirstRead = 4;

    private readonly List<string> _steps = [];
    private long? _game;
    private string? _puuid;
    private LiveAbilities _last = LiveAbilities.None;
    private bool _joinedLate;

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

        if (!playing || snapshot.Live?.MyAbilities is not { } now)
        {
            return;
        }

        if (_game is null)
        {
            _game = snapshot.GameId;
            _puuid = snapshot.Summoner?.Puuid;
            _joinedLate = now.Spent > MostBeforeFirstRead;
        }

        // Fewer points than before is a read that went wrong: the order can't be trusted any more.
        if (now.Q < _last.Q || now.W < _last.W || now.E < _last.E || now.R < _last.R)
        {
            _joinedLate = true;
        }

        var step = SkillOrder.Step(_last, now);

        if (step.Length > 0)
        {
            _steps.Add(step);
        }

        _last = now;
    }

    private void Finish()
    {
        var order = SkillOrder.Join(_steps);

        if (!_joinedLate && _game is { } game && _puuid is not null && order.Length >= SkillOrder.MinLevels)
        {
            store.Keep(game, _puuid, order);
            Log.Info("Skill order kept", ("gameId", game), ("levels", order.Length));
        }

        _steps.Clear();
        _game = null;
        _puuid = null;
        _last = LiveAbilities.None;
        _joinedLate = false;
    }
}

// The player's skill order in their last games, by game id, until the game is sent: skills.json.
internal sealed class SkillOrderStore
{
    private const int Kept = 40;

    private readonly string _path;
    private readonly object _gate = new();
    private readonly List<KeptSkillOrder> _orders;

    public SkillOrderStore(string directory)
    {
        _path = Path.Combine(directory, "skills.json");
        _orders = Load();
    }

    public void Keep(long gameId, string puuid, string order)
    {
        lock (_gate)
        {
            _orders.RemoveAll(o => o.GameId == gameId);
            _orders.Add(new KeptSkillOrder(gameId, puuid, order));

            if (_orders.Count > Kept)
            {
                _orders.RemoveRange(0, _orders.Count - Kept);
            }

            Save();
        }
    }

    public KeptSkillOrder? Find(long gameId)
    {
        lock (_gate)
        {
            return _orders.LastOrDefault(o => o.GameId == gameId);
        }
    }

    private List<KeptSkillOrder> Load()
    {
        try
        {
            if (File.Exists(_path))
            {
                return JsonSerializer.Deserialize<List<KeptSkillOrder>>(File.ReadAllText(_path)) ?? [];
            }
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            Log.Error("Reading the kept skill orders failed", exception);
        }

        return [];
    }

    private void Save()
    {
        try
        {
            AtomicFile.WriteAllText(_path, JsonSerializer.Serialize(_orders));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.Error("Keeping a skill order failed", exception);
        }
    }
}

internal sealed record KeptSkillOrder(long GameId, string Puuid, string Order);
