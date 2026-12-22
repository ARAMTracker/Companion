namespace AramTrackerCompanion.Game;

internal enum LeagueStatus
{
    NotRunning,
    Connecting,
    Connected,
}

internal static class Queues
{
    public const int Aram = 450;
    public const int Mayhem = 2400;

    public static bool IsTracked(int? queueId) => queueId is Aram or Mayhem;

    public static string? Mode(int? queueId) => queueId switch
    {
        Aram => "aram",
        Mayhem => "mayhem",
        _ => null,
    };

    public static string Label(int? queueId) => queueId switch
    {
        Aram => "ARAM",
        Mayhem => "ARAM Mayhem",
        null => "",
        _ => "Another mode",
    };
}

internal sealed record Summoner(string Puuid, string GameName, string TagLine, int Level, int ProfileIconId);

// One of the player's own recent games, from the client's match history list.
internal sealed record RecentGame(
    long GameId,
    string MatchId,
    int QueueId,
    long StartedAt,
    int DurationSeconds,
    int ChampionId,
    bool Win,
    int Kills,
    int Deaths,
    int Assists,
    long Damage,
    bool Remake);

// NameHidden: the client hides this player's name (ranked champion select). The app never looks it up then.
internal sealed record ChampSelectMember(int CellId, string? Puuid, string? GameName, string? TagLine, int ChampionId, int SkinId, bool IsMe, bool NameHidden = false);

// Someone in the player's lobby. The client often leaves the name out, and it's looked up then.
internal sealed record LobbyMember(string Puuid, string? GameName, string? TagLine, int? IconId, bool IsMe);

internal sealed record ChampSelectTrade(long Id, int CellId, string State);

internal sealed record ChampSelectInfo(
    int LocalCellId,
    IReadOnlyList<ChampSelectMember> MyTeam,
    IReadOnlyList<int> Bench,
    bool BenchEnabled,
    int? RerollsRemaining,
    string TimerPhase,
    long TimerEndsAt,
    IReadOnlyList<ChampSelectTrade> Trades,
    // Whether the mode offers each player a few champions to pick from, as Mayhem does (GameSnapshot.Offered).
    bool SubsetPicks = false)
{
    public ChampSelectMember? Me => MyTeam.FirstOrDefault(member => member.IsMe);

    public bool CanTradeWith(int cellId) =>
        Trades.Any(trade => trade.CellId == cellId && string.Equals(trade.State, "AVAILABLE", StringComparison.OrdinalIgnoreCase));
}

// Count is how many are stacked in the slot (potions), and Price what the game says the item costs: 0 for one that
// isn't bought, like Poro-Snax.
internal sealed record LiveItem(int Id, string Name, int Slot, int Count = 1, int? Price = null);

internal sealed record LivePlayer(
    string GameName,
    string TagLine,
    string ChampionName,
    string? ChampionAlias,
    int SkinId,
    string Team,
    int Level,
    int Kills,
    int Deaths,
    int Assists,
    int CreepScore,
    IReadOnlyList<LiveItem> Items,
    bool IsDead,
    double RespawnTimer,
    bool IsMe);

// Moments are the player's highlights so far, from the game's own list of what happened (GameMoments). They're kept
// for the result and the evening's picture, and never shown while the game is played.
internal sealed record LiveGameInfo(double GameTime, string GameMode, IReadOnlyList<LivePlayer> Players, double? MyGold, IReadOnlyList<Moment>? Moments = null, LiveAbilities? MyAbilities = null)
{
    public LivePlayer? Me => Players.FirstOrDefault(player => player.IsMe);
}

// One thing worth remembering from a game: a multikill ("penta", "quadra", "triple"), "firstBlood", a "spree" of Size
// kills without dying, or "ace", the last kill of one. Seconds is when, in the game's own time. And the game's rivals:
// "nemesis", the enemy champion that got the player most (Size times), and "victim", the one they got most, with the
// champion's alias and name.
internal sealed record Moment(string Kind, int Seconds, int Size = 0, string? Champion = null, string? Name = null);

// A friend from the League client's friend list who is in ARAM or Mayhem right now: "inGame" (with the champion and
// when it began, in Unix milliseconds), "championSelect", "inQueue" or "lobby". Only read from the client, as it
// shows them anyway, and never sent anywhere.
internal sealed record LeagueFriend(string Key, string GameName, string? TagLine, int? IconId, string Status, int QueueId, int? ChampionId, long? Since);

// The points in each of the player's own abilities, as the game has them now.
internal sealed record LiveAbilities(int Q, int W, int E, int R)
{
    public static readonly LiveAbilities None = new(0, 0, 0, 0);

    public int Spent => Q + W + E + R;

    public int Of(char slot) => slot switch
    {
        'Q' => Q,
        'W' => W,
        'E' => E,
        'R' => R,
        _ => 0,
    };
}

// The ten players as the client knows them once a game has started, before the game's own data is up.
internal sealed record GamePlayer(string Puuid, int TeamId, int ChampionId, int SkinIndex, string? GameName, string? TagLine, bool IsMe);

internal sealed record PostGamePlayer(
    string? GameName,
    string? TagLine,
    int TeamId,
    int ChampionId,
    bool Win,
    int Kills,
    int Deaths,
    int Assists,
    long Damage,
    long DamageTaken,
    long Healing,
    long Gold,
    int MinionsKilled,
    int Level,
    IReadOnlyList<int> Items,
    IReadOnlyList<int> Augments,
    bool IsMe);

// Remake is a game ended early by a vote, or over within four minutes: nothing in it counts, for anyone.
internal sealed record PostGameInfo(long GameId, string MatchId, int QueueId, int DurationSeconds, long StartedAt, IReadOnlyList<PostGamePlayer> Players, bool Remake = false)
{
    public PostGamePlayer? Me => Players.FirstOrDefault(player => player.IsMe);
}

internal sealed record AugmentInfo(int Id, string Name, string? Icon, string? Rarity);

// Everything the app knows about the League client at one moment. Replaced whole, never changed in place.
internal sealed record GameSnapshot
{
    public static readonly GameSnapshot Offline = new();

    // Read from a made-up client (the practice client or "--demo"), so none of it is the player's.
    public bool MadeUp { get; init; }

    public LeagueStatus Status { get; init; } = LeagueStatus.NotRunning;
    public string Phase { get; init; } = "None";
    public int? QueueId { get; init; }
    public long? GameId { get; init; }
    public Summoner? Summoner { get; init; }
    public IReadOnlyList<RecentGame> RecentGames { get; init; } = [];
    public IReadOnlyList<LobbyMember> Lobby { get; init; } = [];
    public ChampSelectInfo? ChampSelect { get; init; }
    public IReadOnlySet<int>? Pickable { get; init; }

    // The champions the mode offers the player to pick from (Mayhem's two), read while they have none yet.
    public IReadOnlyList<int> Offered { get; init; } = [];
    public IReadOnlySet<int>? Pool { get; init; }
    public IReadOnlyDictionary<int, int> Mastery { get; init; } = new Dictionary<int, int>();
    public IReadOnlyList<GamePlayer> GamePlayers { get; init; } = [];
    public LiveGameInfo? Live { get; init; }
    // The last finished game. It stays through the next champion select and game, so a result that came late isn't lost.
    public PostGameInfo? PostGame { get; init; }

    // A game the player opened from their list, read from the client's match history.
    public PostGameInfo? Opened { get; init; }
    // A game that has ended and isn't in the match history yet.
    public long? PendingGameId { get; init; }

    // The client's friends who are in ARAM or Mayhem right now, in a game first.
    public IReadOnlyList<LeagueFriend> FriendsPlaying { get; init; } = [];
    public IReadOnlyDictionary<int, AugmentInfo> Augments { get; init; } = new Dictionary<int, AugmentInfo>();

    // Riot IDs the client gave for player ids, for players whose name the client shows anyway.
    public IReadOnlyDictionary<string, (string GameName, string TagLine)> Names { get; init; } = new Dictionary<string, (string, string)>();
    public IReadOnlyDictionary<int, (string Alias, string Name, IReadOnlyList<string> Roles)> ClientChampions { get; init; } =
        new Dictionary<int, (string, string, IReadOnlyList<string>)>();

    public bool InChampSelect => Phase == "ChampSelect" && ChampSelect is not null;

    public bool InLobby => Phase is "Lobby" or "Matchmaking" or "ReadyCheck";

    public bool InGame => Phase is "GameStart" or "InProgress" or "Reconnect";

    public bool AfterGame => Phase is "WaitingForStats" or "PreEndOfGame" or "EndOfGame";
}
