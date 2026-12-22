using System.Diagnostics;
using System.Globalization;
using AramTrackerCompanion.Api;

namespace AramTrackerCompanion.Game;

// One made-up game and what it scored, by rules much like ARAM Tracker's, so the numbers on every screen agree.
internal sealed record DemoGame(
    long Id, int QueueId, int ChampionId, bool Win, int Kills, int Deaths, int Assists, long Damage, long Taken, DateTimeOffset EndedAt, int Minutes = 17, DemoEvent? Event = null)
{
    public string MatchId => "EUW1_" + Id.ToString(CultureInfo.InvariantCulture);

    public int Seconds => (Minutes * 60) + 12;

    public DateTimeOffset StartedAt => EndedAt.AddSeconds(-Seconds);

    // Event is the one it counted for. A bonus event adds a line, the way ARAM Tracker does.
    public List<PointsLine> Lines => Event is { OwnBoard: false } bonus && Scored.Sum(line => line.Points) is > 0 and var points
        ? [.. Scored, new PointsLine($"{bonus.Name} ×1.5", Math.Floor(points * (bonus.Multiplier - 1)))]
        : Scored;

    private List<PointsLine> Scored =>
    [
        new PointsLine(Win ? "Victory" : "Defeat", Win ? 40 : -25),
        new PointsLine("Kills", Math.Round(Kills * 2.5)),
        new PointsLine("Assists", Math.Round(Assists * 1.25, MidpointRounding.AwayFromZero)),
        new PointsLine("Deaths", Deaths * -4),
        new PointsLine("Damage dealt", Math.Round(Damage / 4000.0)),
        new PointsLine("Damage taken", Math.Round(Taken / 4000.0)),
        new PointsLine("Crowd control", 8),
    ];

    public double Points => Lines.Sum(line => line.Points);
}

// The evening DemoLeagueSource answers from: the phase the client is in, the champions on offer and the games played.
internal abstract class DemoEvening
{
    public const long FirstGameId = 7_390_000_000;

    // Champions the made-up player owns, so the ones that can turn up.
    public static readonly int[] Owned =
    [
        1, 3, 7, 12, 14, 17, 22, 25, 26, 32, 37, 40, 43, 51, 53, 54, 61, 63, 67, 69, 74, 81, 86, 89, 90, 96, 99, 101, 103, 111, 112,
        115, 117, 143, 157, 161, 201, 202, 222, 223, 234, 235, 238, 266, 267, 350, 360, 412, 432, 497, 518, 523, 526, 555, 777, 888, 902, 950,
    ];

    // Names for when the champion catalog hasn't loaded.
    private static readonly Dictionary<int, (string Alias, string Name)> Known = new()
    {
        [7] = ("Leblanc", "LeBlanc"),
        [12] = ("Alistar", "Alistar"),
        [14] = ("Sion", "Sion"),
        [25] = ("Morgana", "Morgana"),
        [51] = ("Caitlyn", "Caitlyn"),
        [63] = ("Brand", "Brand"),
        [81] = ("Ezreal", "Ezreal"),
        [86] = ("Garen", "Garen"),
        [89] = ("Leona", "Leona"),
        [99] = ("Lux", "Lux"),
        [101] = ("Xerath", "Xerath"),
        [157] = ("Yasuo", "Yasuo"),
        [222] = ("Jinx", "Jinx"),
        [238] = ("Zed", "Zed"),
        [267] = ("Nami", "Nami"),
    };

    // Filled in by the app once it knows more: the champion catalog, and a champion's usual build.
    public Func<int, (string Alias, string Name)?>? Names { get; init; }

    public Func<int, IReadOnlyList<int>?>? Build { get; init; }

    public Func<int, IReadOnlyList<string>?>? Tags { get; init; }

    // The event that's on, if any.
    public virtual DemoEvent? Event => null;

    // How many friends are in the lobby.
    public virtual int Party => 0;

    public abstract string Phase { get; }

    public abstract int QueueId { get; }

    public abstract long GameId { get; }

    public abstract int Mine { get; }

    public abstract int Skin { get; }

    // The four teammates' champions.
    public abstract IReadOnlyList<int> Allies { get; }

    public abstract IReadOnlyList<int> Bench { get; }

    public abstract int Rerolls { get; }

    public abstract double SelectSecondsLeft { get; }

    // How far the game in progress is. Null on the loading screen.
    public abstract double? GameMinutes { get; }

    // Newest first, the one that just ended included.
    public abstract IReadOnlyList<DemoGame> Played { get; }

    // How long ARAM Tracker takes to count a game.
    public virtual TimeSpan CountingTakes => TimeSpan.FromSeconds(6);

    public (string Alias, string Name) NameOf(int championId) =>
        Names?.Invoke(championId) ?? (Known.TryGetValue(championId, out var known) ? known : ("", $"Champion {championId}"));
}

// "--demo": the same evening over and over, by the clock. Lobby, champion select with a bench that moves, a game that
// ticks and the result.
internal sealed class ScriptedEvening(Func<double>? clock = null) : DemoEvening
{
    private const int Cycle = 240;

    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly DateTimeOffset _began = DateTimeOffset.UtcNow;

    private double Elapsed => clock?.Invoke() ?? _clock.Elapsed.TotalSeconds;

    private double Seconds => Elapsed % Cycle;

    private int Round => (int)(Elapsed / Cycle);

    // 0 lobby, 6 champion select, 76 in game (loading screen to 82), 166 end of game, 200 lobby.
    public override string Phase => Seconds switch
    {
        < 6 => "Lobby",
        < 76 => "ChampSelect",
        < 166 => "InProgress",
        < 200 => "EndOfGame",
        _ => "Lobby",
    };

    public override int QueueId => Queues.Mayhem;

    public override int Party => 2;

    public override long GameId => FirstGameId + Round;

    // The player swaps from Ezreal to Leona from the bench at 30 seconds, and the Yasuo player to Brand at 16.
    public override int Mine => Seconds >= 30 ? 89 : 81;

    public override int Skin => Mine == 89 ? 3 : 0;

    public override IReadOnlyList<int> Allies => [99, Seconds >= 16 ? 63 : 157, 238, 51];

    public override IReadOnlyList<int> Bench
    {
        get
        {
            var bench = new List<int> { 222, 89, 14, 63, 267 };

            if (Seconds >= 16)
            {
                bench.Remove(63);
                bench.Insert(0, 157);
            }

            if (Seconds >= 30)
            {
                bench.Remove(89);
                bench.Insert(0, 81);
            }

            if (Seconds >= 44)
            {
                bench.Insert(0, 7);
            }

            return bench;
        }
    }

    public override int Rerolls => Seconds >= 30 ? 0 : 1;

    public override double SelectSecondsLeft => Math.Max(0, 76 - Seconds);

    public override double? GameMinutes => Phase == "InProgress" && Seconds >= 82 ? (Seconds - 82) / 6 : null;

    public override IReadOnlyList<DemoGame> Played
    {
        get
        {
            var now = DateTimeOffset.UtcNow;
            DemoGame Earlier(int back, int champion, int queue, bool win, int k, int d, int a, long damage, long taken, int minutes) =>
                new(FirstGameId - back, queue, champion, win, k, d, a, damage, taken, now.AddMinutes(-18 - (back * 31) - (back >= 7 ? 900 : 0)), minutes);

            List<DemoGame> games =
            [
                Earlier(1, 89, Queues.Mayhem, true, 6, 9, 24, 27_250, 71_000, 17),
                Earlier(2, 81, Queues.Mayhem, false, 11, 12, 19, 52_300, 24_000, 21),
                Earlier(3, 63, Queues.Mayhem, true, 19, 10, 14, 77_800, 22_000, 23),
                Earlier(4, 14, Queues.Aram, true, 7, 8, 21, 39_100, 80_000, 19),
                Earlier(5, 89, Queues.Aram, true, 4, 6, 31, 21_700, 66_000, 18),
                Earlier(6, 222, Queues.Mayhem, false, 14, 11, 12, 61_200, 21_000, 22),
                Earlier(7, 99, Queues.Aram, false, 9, 13, 22, 44_900, 18_000, 20),
                Earlier(8, 89, Queues.Mayhem, true, 8, 7, 25, 29_400, 60_000, 16),
                Earlier(9, 267, Queues.Aram, true, 2, 5, 36, 12_800, 16_000, 18),
                Earlier(10, 81, Queues.Aram, false, 12, 9, 10, 41_300, 19_000, 19),
            ];

            if (Seconds >= 166)
            {
                games.Insert(0, new DemoGame(GameId, Queues.Mayhem, 89, true, 6, 9, 27, 31_250, 88_400, _began.AddSeconds((Round * Cycle) + 166)));
            }

            return games;
        }
    }
}

// The practice client's evening: every phase lasts until the player moves on, and every game played is kept, so a whole
// evening can be gone through in a minute. Used from the window's thread and read from the connection's.
internal sealed class PracticeEvening : DemoEvening
{
    private const int BenchSize = 5;
    private const int SelectSeconds = 60;

    // Straight to the result goes through the game, as the client would.
    private static readonly TimeSpan Loading = TimeSpan.FromMilliseconds(900);

    // Counts on when the practice client is opened again, so no two games share an id.
    private static int _dealt;

    private readonly object _gate = new();
    private readonly Random _random = new();
    private readonly List<DemoGame> _played = [];
    private string _phase = "Lobby";
    private DateTimeOffset _since = DateTimeOffset.UtcNow;
    private DateTimeOffset? _endsAt;
    private int _queueId = Queues.Mayhem;
    private long _gameId = FirstGameId;
    private int _mine = 81;
    private List<int> _allies = [99, 157, 238, 51];
    private List<int> _bench = [];
    private int _rerolls = 1;
    private bool _win = true;
    private bool _remake;
    private DemoEvent? _event;
    private int _party;

    public event Action? Changed;

    public override DemoEvent? Event => Read(() => _event);

    public override int Party => Read(() => _party);

    public override string Phase
    {
        get
        {
            lock (_gate)
            {
                if (_phase == "InProgress" && _endsAt is { } ends && DateTimeOffset.UtcNow >= ends)
                {
                    End();
                }

                return _phase;
            }
        }
    }

    public override int QueueId => Read(() => _queueId);

    public override long GameId => Read(() => _gameId);

    public override int Mine => Read(() => _mine);

    public override int Skin => 0;

    public override IReadOnlyList<int> Allies => Read(() => _allies.ToList());

    public override IReadOnlyList<int> Bench => Read(() => _bench.ToList());

    public override int Rerolls => Read(() => _rerolls);

    public override double SelectSecondsLeft => Read(() => Math.Max(0, SelectSeconds - (DateTimeOffset.UtcNow - _since).TotalSeconds));

    // A minute of the game every two seconds, after a moment of loading.
    public override double? GameMinutes => Read(() =>
        _phase != "InProgress" || (DateTimeOffset.UtcNow - _since) < Loading ? (double?)null : Math.Min(25, (DateTimeOffset.UtcNow - _since).TotalSeconds / 2));

    public override IReadOnlyList<DemoGame> Played => Read(() => _played.ToList());

    public bool SlowCounting { get; set; }

    // Slow is what ARAM takes on a busy evening: long enough to be in the next champion select already.
    public override TimeSpan CountingTakes => TimeSpan.FromSeconds(SlowCounting ? 45 : 3);

    public bool Win
    {
        get => Read(() => _win);
        set => Write(() => _win = value);
    }

    // The next game to end is a remake: over in three minutes, so nothing in it counts.
    public bool Remake
    {
        get => Read(() => _remake);
        set => Write(() => _remake = value);
    }

    // Goes to a phase from any other, the way the client would get there.
    public void Go(string phase) => Write(() =>
    {
        switch (phase)
        {
            case "Lobby":
                _phase = "Lobby";
                break;

            case "ChampSelect":
                Deal();
                _phase = "ChampSelect";
                break;

            case "InProgress":
                if (_phase is "Lobby" or "EndOfGame")
                {
                    Deal();
                }

                _phase = "InProgress";
                _endsAt = null;
                break;

            case "EndOfGame" when _phase == "InProgress":
                End();
                return;

            case "EndOfGame" when _phase != "EndOfGame":
                if (_phase == "Lobby")
                {
                    Deal();
                }

                _phase = "InProgress";
                _endsAt = DateTimeOffset.UtcNow + Loading;
                break;

            default:
                return;
        }

        _since = DateTimeOffset.UtcNow;
    });

    // The mode of the next game. The one being played keeps its own.
    public void Choose(int queueId) => Write(() =>
    {
        if (Queues.IsTracked(queueId) && _phase is "Lobby" or "EndOfGame")
        {
            _queueId = queueId;
        }
    });

    public void Choose(DemoEvent? live) => Write(() => _event = live);

    public void Invite(int friends) => Write(() => _party = Math.Clamp(friends, 0, 4));

    public void Swap(int championId) => Write(() =>
    {
        var index = _bench.IndexOf(championId);

        if (_phase == "ChampSelect" && index >= 0)
        {
            (_bench[index], _mine) = (_mine, championId);
        }
    });

    public void Reroll() => Write(() =>
    {
        if (_phase == "ChampSelect" && _rerolls > 0)
        {
            _rerolls--;
            _bench.Insert(0, _mine);
            _mine = Draw([.. _bench, .. _allies]);
        }
    });

    // A new game: a champion, a team and what they left on the bench.
    private void Deal()
    {
        _gameId = FirstGameId + ++_dealt;

        var taken = new List<int>();

        for (var i = 0; i < 5 + BenchSize; i++)
        {
            taken.Add(Draw(taken));
        }

        _mine = taken[0];
        _allies = taken.GetRange(1, 4);
        _bench = taken.GetRange(5, BenchSize);
        _rerolls = 1;
        _endsAt = null;
    }

    private int Draw(IReadOnlyCollection<int> taken)
    {
        var left = Owned.Where(id => !taken.Contains(id)).ToArray();
        return left[_random.Next(left.Length)];
    }

    private void End()
    {
        _phase = "EndOfGame";
        _since = DateTimeOffset.UtcNow;
        _endsAt = null;

        var remake = _remake;
        _remake = false;

        _played.Insert(0, new DemoGame(
            _gameId,
            _queueId,
            _mine,
            _win,
            remake ? _random.Next(0, 2) : _win ? _random.Next(8, 19) : _random.Next(4, 13),
            remake ? _random.Next(0, 2) : _win ? _random.Next(4, 10) : _random.Next(9, 17),
            remake ? _random.Next(0, 3) : _win ? _random.Next(16, 33) : _random.Next(8, 20),
            (remake ? _random.Next(1, 4) : _random.Next(22, 78)) * 1000L,
            (remake ? _random.Next(1, 4) : _random.Next(18, 84)) * 1000L,
            _since,
            remake ? 3 : 17,
            Event: _event is { } live && (live.Class is null || Tags?.Invoke(_mine)?.Contains(live.Class) == true) ? live : null));
    }

    private T Read<T>(Func<T> read)
    {
        lock (_gate)
        {
            return read();
        }
    }

    private void Write(Action change)
    {
        lock (_gate)
        {
            change();
        }

        Changed?.Invoke();
    }
}
