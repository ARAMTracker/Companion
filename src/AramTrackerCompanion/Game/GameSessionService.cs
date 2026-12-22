using System.Net.WebSockets;
using System.Text.Json;
using AramTrackerCompanion.Lcu;

namespace AramTrackerCompanion.Game;

// Follows the League client for the app: who's signed in, recent games, champion select, the game in progress and
// the result. It has its own connection, apart from match tracking, so pausing uploads doesn't stop it. It only reads.
internal sealed class GameSessionService
{
    private const string PhaseEvent = "OnJsonApiEvent_lol-gameflow_v1_gameflow-phase";
    private const string ChampSelectEvent = "OnJsonApiEvent_lol-champ-select_v1_session";
    private const string LobbyEvent = "OnJsonApiEvent_lol-lobby_v2_lobby";

    // A friend coming online, joining a queue or starting a game: one friend at a time, or the whole list.
    private const string FriendsEvent = "OnJsonApiEvent_lol-chat_v1_friends";

    // The gameflow session changes when the lobby's queue does, which the phase (still "Lobby") doesn't show.
    private const string GameflowEvent = "OnJsonApiEvent_lol-gameflow_v1_session";

    private static readonly TimeSpan ClientSearchInterval = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ClientReadyTimeout = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan LiveInterval = TimeSpan.FromSeconds(2);

    // How often the champions offered are asked for, until the client has them.
    private static readonly TimeSpan OffersInterval = TimeSpan.FromSeconds(2);

    // A finished game takes a moment to reach the match history.
    private static readonly TimeSpan[] ResultDelays =
    [
        TimeSpan.FromSeconds(2),
        TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(10),
        TimeSpan.FromSeconds(20),
        TimeSpan.FromSeconds(40),
        TimeSpan.FromMinutes(1),
        TimeSpan.FromMinutes(2),
    ];

    private readonly object _gate = new();
    private readonly SemaphoreSlim _phaseGate = new(1, 1);
    private readonly HashSet<string> _lookingUp = [];
    private DateTimeOffset _offersAskedAt = DateTimeOffset.MinValue;

    // The client's friends who are in ARAM or Mayhem now, by the chat's id for them.
    private readonly Dictionary<string, LeagueFriend> _friends = [];

    private ILeagueConnector _connector;
    private GameSnapshot _snapshot;
    private CancellationTokenSource? _cancellation;
    private CancellationTokenSource? _following;
    private CancellationTokenSource? _live;
    private (ILeagueSource Source, CancellationToken Session)? _open;
    private Task _running = Task.CompletedTask;

    public GameSessionService(ILeagueConnector connector)
    {
        _connector = connector;
        _snapshot = GameSnapshot.Offline with { MadeUp = connector.MadeUp };
    }

    public event Action? Changed;

    public event Action<string>? PhaseChanged;

    public GameSnapshot Snapshot
    {
        get
        {
            lock (_gate)
            {
                return _snapshot;
            }
        }
    }

    public void Start()
    {
        if (_cancellation is not null)
        {
            return;
        }

        _cancellation = new CancellationTokenSource();
        var cancellation = _cancellation.Token;
        _running = Task.Run(() => RunAsync(cancellation), cancellation);
    }

    public async Task StopAsync()
    {
        if (_cancellation is null)
        {
            return;
        }

        _cancellation.Cancel();

        try
        {
            await _running;
        }
        catch (OperationCanceledException)
        {
        }

        _cancellation.Dispose();
        _cancellation = null;
    }

    // Follows another client from now on: the made-up one, or the real one again. Nothing is kept from the last.
    public void Use(ILeagueConnector connector)
    {
        lock (_gate)
        {
            _connector = connector;
            _following?.Cancel();
            _snapshot = GameSnapshot.Offline with { MadeUp = connector.MadeUp };
        }

        Changed?.Invoke();
    }

    private async Task RunAsync(CancellationToken cancellation)
    {
        while (!cancellation.IsCancellationRequested)
        {
            using var following = CancellationTokenSource.CreateLinkedTokenSource(cancellation);

            ILeagueConnector connector;

            lock (_gate)
            {
                _following = following;
                connector = _connector;
            }

            try
            {
                await FollowOnceAsync(connector, following.Token);
            }
            catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
            {
                // Another client was chosen.
            }
            finally
            {
                lock (_gate)
                {
                    _following = null;
                }
            }
        }
    }

    // One connection, until the client closes, with a pause before the next try.
    private async Task FollowOnceAsync(ILeagueConnector connector, CancellationToken cancellation)
    {
        using var source = connector.TryConnect();

        if (source is null)
        {
            Update(cancellation, s => s.Status == LeagueStatus.NotRunning ? s : Closed(s));
            await Task.Delay(ClientSearchInterval, cancellation);
            return;
        }

        try
        {
            await FollowAsync(source, cancellation);
        }
        catch (Exception exception) when (exception is WebSocketException or HttpRequestException or IOException or InvalidDataException)
        {
            Log.Warn("League client session lost", ("reason", exception.Message));
        }
        catch (Exception exception) when (exception is not OperationCanceledException || !cancellation.IsCancellationRequested)
        {
            Log.Error("Following the League client failed unexpectedly", exception);
        }
        finally
        {
            StopLive();
        }

        Update(cancellation, Closed);
        await Task.Delay(ReconnectDelay, cancellation);
    }

    // The client closed: what it told about the player and their games stays, so the window isn't emptied.
    private static GameSnapshot Closed(GameSnapshot s) => GameSnapshot.Offline with
    {
        MadeUp = s.MadeUp,
        RecentGames = s.RecentGames,
        Summoner = s.Summoner,
        PostGame = s.PostGame,
        Opened = s.Opened,
        Augments = s.Augments,
        ClientChampions = s.ClientChampions,
    };

    private async Task FollowAsync(ILeagueSource source, CancellationToken cancellation)
    {
        Update(cancellation, s => s with { Status = LeagueStatus.Connecting });

        var summoner = await WaitForSummonerAsync(source, cancellation);

        if (summoner is null)
        {
            return;
        }

        using var session = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        var token = session.Token;

        lock (_gate)
        {
            _lookingUp.Clear();
            _friends.Clear();
        }

        Update(token, s => s with { Status = LeagueStatus.Connected, Summoner = summoner });
        _open = (source, token);

        try
        {
            var listening = source.ListenAsync([PhaseEvent, ChampSelectEvent, GameflowEvent, LobbyEvent, FriendsEvent], e => OnEventAsync(source, e, token), token);

            await LoadClientDataAsync(source, token);
            OnFriends(GameReaders.ReadFriends(await source.ReadAsync("lol-chat/v1/friends", token)), token);
            var phase = await source.ReadAsync("lol-gameflow/v1/gameflow-phase", token);
            await OnPhaseAsync(source, phase is { ValueKind: JsonValueKind.String } p ? p.GetString() ?? "None" : "None", token);

            await listening;
        }
        finally
        {
            _open = null;
            session.Cancel();
        }
    }

    // All ten players of a game from the client's match history, for the game page. Nothing happens when the client is
    // closed or doesn't have the game: the page then shows what the website knows.
    public void OpenGame(long gameId)
    {
        if (_open is not var (source, cancellation) || Snapshot.Opened?.GameId == gameId)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                if (GameReaders.ReadPostGame(await source.ReadAsync($"lol-match-history/v1/games/{gameId}", cancellation), Snapshot.Summoner?.Puuid) is { } game)
                {
                    Update(cancellation, s => s with { Opened = game });
                }
            }
            catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException or HttpRequestException)
            {
            }
        });
    }

    private static async Task<Summoner?> WaitForSummonerAsync(ILeagueSource source, CancellationToken cancellation)
    {
        var deadline = DateTimeOffset.UtcNow + ClientReadyTimeout;

        while (DateTimeOffset.UtcNow < deadline)
        {
            if (GameReaders.ReadSummoner(await source.ReadAsync("lol-summoner/v1/current-summoner", cancellation)) is { } summoner)
            {
                return summoner;
            }

            await Task.Delay(TimeSpan.FromSeconds(3), cancellation);
        }

        return null;
    }

    // Read once per connection: the lists the app labels things with, and the player's own numbers.
    private async Task LoadClientDataAsync(ILeagueSource source, CancellationToken cancellation)
    {
        var champions = GameReaders.ReadClientChampions(await source.ReadAsync("lol-game-data/assets/v1/champion-summary.json", cancellation));
        var augments = GameReaders.ReadAugments(await source.ReadAsync("lol-game-data/assets/v1/cherry-augments.json", cancellation));
        var pool = GameReaders.ReadPool(await source.ReadAsync("lol-champions/v1/owned-champions-minimal", cancellation));
        var mastery = GameReaders.ReadMastery(await source.ReadAsync("lol-champion-mastery/v1/local-player/champion-mastery", cancellation));
        var history = GameReaders.ReadRecentGames(await source.ReadAsync("lol-match-history/v1/products/lol/current-summoner/matches?begIndex=0&endIndex=19", cancellation));

        Update(cancellation, s => s with
        {
            ClientChampions = champions.Count > 0 ? champions : s.ClientChampions,
            Augments = augments.Count > 0 ? augments : s.Augments,
            Pool = pool ?? s.Pool,
            Mastery = mastery.Count > 0 ? mastery : s.Mastery,
            RecentGames = history.Count > 0 ? history : s.RecentGames,
        });
    }

    private async Task OnEventAsync(ILeagueSource source, LeagueEvent e, CancellationToken cancellation)
    {
        switch (e.Name)
        {
            case PhaseEvent when e.Data.ValueKind == JsonValueKind.String:
                await OnPhaseAsync(source, e.Data.GetString() ?? "None", cancellation);
                break;

            case GameflowEvent when e.Data.ValueKind == JsonValueKind.Object:
                if (GameReaders.ReadQueueId(e.Data) is { } queueId && queueId != Snapshot.QueueId)
                {
                    Update(cancellation, s => s with { QueueId = queueId });
                }

                break;

            case LobbyEvent when Snapshot.InLobby:
                OnLobby(source, e.EventType == "Delete" ? [] : GameReaders.ReadLobby(e.Data, Snapshot.Summoner?.Puuid), cancellation);
                break;

            case ChampSelectEvent when e.EventType == "Delete":
                Update(cancellation, s => s with { ChampSelect = null });
                break;

            case ChampSelectEvent when e.Data.ValueKind == JsonValueKind.Object:
                OnChampSelect(source, GameReaders.ReadChampSelect(e.Data), cancellation);
                break;

            case FriendsEvent when e.Data.ValueKind == JsonValueKind.Array:
                OnFriends(GameReaders.ReadFriends(e.Data), cancellation);
                break;

            case FriendsEvent:
                OnFriend(e, cancellation);
                break;
        }
    }

    // The whole friend list, as on connecting.
    private void OnFriends(List<LeagueFriend> playing, CancellationToken cancellation)
    {
        lock (_gate)
        {
            _friends.Clear();

            foreach (var friend in playing)
            {
                _friends[friend.Key] = friend;
            }
        }

        PublishFriends(cancellation);
    }

    // One friend changed: they're in ARAM or Mayhem now, or they aren't any more.
    private void OnFriend(LeagueEvent e, CancellationToken cancellation)
    {
        var data = e.Data;
        var fromUri = Uri.UnescapeDataString(e.Uri[(e.Uri.LastIndexOf('/') + 1)..]);
        var key = data.ValueKind == JsonValueKind.Object ? J.Str(data, "pid") ?? J.Str(data, "id") ?? J.Str(data, "puuid") ?? fromUri : fromUri;
        var friend = e.EventType == "Delete" ? null : GameReaders.ReadFriend(data);

        lock (_gate)
        {
            if (friend is null)
            {
                _friends.Remove(key);
            }
            else
            {
                _friends[friend.Key] = friend;
            }
        }

        PublishFriends(cancellation);
    }

    // Into the snapshot only when who's playing changed: most of what the friend list says is about other things.
    private void PublishFriends(CancellationToken cancellation)
    {
        List<LeagueFriend> playing;

        lock (_gate)
        {
            playing = [.. _friends.Values
                .OrderBy(f => f.Status switch { "inGame" => 0, "championSelect" => 1, "inQueue" => 2, _ => 3 })
                .ThenBy(f => f.Since ?? long.MaxValue)
                .ThenBy(f => f.GameName, StringComparer.CurrentCultureIgnoreCase)];
        }

        if (!playing.SequenceEqual(Snapshot.FriendsPlaying))
        {
            Update(cancellation, s => s with { FriendsPlaying = playing });
        }
    }

    private void OnLobby(ILeagueSource source, List<LobbyMember> lobby, CancellationToken cancellation)
    {
        if (!lobby.SequenceEqual(Snapshot.Lobby))
        {
            Update(cancellation, s => s with { Lobby = lobby });
        }

        LookUpNames(source, lobby.Where(m => !m.IsMe && m.GameName is null).Select(m => m.Puuid), cancellation);
    }

    private void OnChampSelect(ILeagueSource source, ChampSelectInfo? champSelect, CancellationToken cancellation)
    {
        Update(cancellation, s => s with { ChampSelect = champSelect });

        if (champSelect is not null && Queues.IsTracked(Snapshot.QueueId))
        {
            LookUpNames(source, champSelect.MyTeam.Where(m => !m.IsMe && !m.NameHidden && m.GameName is null && m.Puuid is not null).Select(m => m.Puuid!), cancellation);
        }

        // A mode that offers champions to pick from (Mayhem) has them in a list of their own, not in the session.
        if (champSelect is { SubsetPicks: true, Me.ChampionId: 0 } && Snapshot.Offered.Count == 0 && DateTimeOffset.UtcNow - _offersAskedAt > OffersInterval)
        {
            _offersAskedAt = DateTimeOffset.UtcNow;
            _ = ReadOffersAsync(source, cancellation);
        }
    }

    private async Task ReadOffersAsync(ILeagueSource source, CancellationToken cancellation)
    {
        try
        {
            var offered = GameReaders.ReadOffered(await source.ReadAsync("lol-lobby-team-builder/champ-select/v1/subset-champion-list", cancellation));

            if (offered.Count > 0)
            {
                Update(cancellation, s => s with { Offered = s.ChampSelect is null ? s.Offered : offered });
                Log.Info("Champions offered", ("ids", string.Join(", ", offered)));
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            Log.Error("Reading the champions offered failed", exception);
        }
    }

    private async Task OnPhaseAsync(ILeagueSource source, string phase, CancellationToken cancellation)
    {
        await _phaseGate.WaitAsync(cancellation);

        try
        {
            var before = Snapshot.Phase;

            if (before == phase && Snapshot.Status == LeagueStatus.Connected && phase != "None")
            {
                return;
            }

            var gameflow = await source.ReadAsync("lol-gameflow/v1/session", cancellation);
            var queueId = GameReaders.ReadQueueId(gameflow);
            var gameId = GameReaders.ReadGameId(gameflow);
            var me = Snapshot.Summoner;

            Update(cancellation, s => s with { Phase = phase, QueueId = queueId ?? (phase is "None" ? null : s.QueueId), GameId = gameId ?? s.GameId });

            switch (phase)
            {
                case "ChampSelect":
                    var pickable = GameReaders.ReadIds(await source.ReadAsync("lol-champ-select/v1/pickable-champion-ids", cancellation));
                    _offersAskedAt = DateTimeOffset.MinValue;
                    Update(cancellation, s => s with { Pickable = pickable, Offered = [], Live = null, GamePlayers = [] });
                    OnChampSelect(source, GameReaders.ReadChampSelect(await source.ReadAsync("lol-champ-select/v1/session", cancellation)), cancellation);
                    break;

                case "GameStart" or "InProgress" or "Reconnect":
                    var players = GameReaders.ReadGamePlayers(gameflow, me?.Puuid);
                    Update(cancellation, s => s with { ChampSelect = null, Offered = [], GamePlayers = players.Count > 0 ? players : s.GamePlayers });

                    if (Queues.IsTracked(queueId))
                    {
                        LookUpNames(source, players.Where(p => !p.IsMe).Select(p => p.Puuid), cancellation);
                    }

                    StartLive(source, cancellation);
                    break;

                default:
                    var wasInGame = before is "GameStart" or "InProgress" or "Reconnect";

                    // Started on the end-of-game screen: that game is the one the player wants to see.
                    var justEnded = phase is "WaitingForStats" or "PreEndOfGame" or "EndOfGame" && before == "None";
                    StopLive();
                    Update(cancellation, s => s with { ChampSelect = null, Live = phase is "WaitingForStats" or "PreEndOfGame" or "EndOfGame" ? s.Live : null });

                    // Leaving the end-of-game screen: the match history has caught up by now.
                    if (before is "WaitingForStats" or "PreEndOfGame" or "EndOfGame" && !justEnded)
                    {
                        var history = GameReaders.ReadRecentGames(await source.ReadAsync("lol-match-history/v1/products/lol/current-summoner/matches?begIndex=0&endIndex=19", cancellation));
                        Update(cancellation, s => s with { RecentGames = history.Count > 0 ? history : s.RecentGames });
                    }

                    if ((wasInGame || justEnded) && Snapshot.GameId is { } endedGame)
                    {
                        Update(cancellation, s => s with { PendingGameId = endedGame, PostGame = s.PostGame?.GameId == endedGame ? s.PostGame : null });
                        _ = CaptureResultAsync(source, endedGame, me?.Puuid, cancellation);
                    }

                    break;
            }

            OnLobby(source, Snapshot.InLobby ? GameReaders.ReadLobby(await source.ReadAsync("lol-lobby/v2/lobby", cancellation), me?.Puuid) : [], cancellation);

            PhaseChanged?.Invoke(phase);
        }
        finally
        {
            _phaseGate.Release();
        }
    }

    private void StartLive(ILeagueSource source, CancellationToken cancellation)
    {
        lock (_gate)
        {
            if (_live is not null)
            {
                return;
            }

            _live = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        }

        var token = _live.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                while (!token.IsCancellationRequested)
                {
                    var live = GameReaders.ReadLiveGame(await source.ReadLiveGameAsync(token), Snapshot.Summoner);

                    if (live is not null)
                    {
                        Update(token, s => s with { Live = live });
                    }

                    await Task.Delay(LiveInterval, token);
                }
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception)
            {
                Log.Error("Reading the game in progress failed", exception);
            }
        }, token);
    }

    private void StopLive()
    {
        CancellationTokenSource? live;

        lock (_gate)
        {
            live = _live;
            _live = null;
        }

        live?.Cancel();
        live?.Dispose();
    }

    private async Task CaptureResultAsync(ILeagueSource source, long gameId, string? puuid, CancellationToken cancellation)
    {
        try
        {
            foreach (var delay in ResultDelays)
            {
                await Task.Delay(delay, cancellation);

                if (GameReaders.ReadPostGame(await source.ReadAsync($"lol-match-history/v1/games/{gameId}", cancellation), puuid) is { Players.Count: >= 2 } result)
                {
                    var history = GameReaders.ReadRecentGames(await source.ReadAsync("lol-match-history/v1/products/lol/current-summoner/matches?begIndex=0&endIndex=19", cancellation));

                    // Unless a newer game has ended meanwhile: that's the one to wait for.
                    Update(cancellation, s => s with
                    {
                        PostGame = s.PendingGameId is null || s.PendingGameId == gameId ? result : s.PostGame,
                        PendingGameId = s.PendingGameId == gameId ? null : s.PendingGameId,
                        RecentGames = history.Count > 0 ? history : s.RecentGames,
                    });
                    return;
                }
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception exception)
        {
            Log.Error("Reading a finished game failed", exception, ("gameId", gameId));
        }

        Update(cancellation, s => s with { PendingGameId = s.PendingGameId == gameId ? null : s.PendingGameId });
    }

    // Riot IDs for player ids, one lookup each, for players whose name the client shows anyway.
    private void LookUpNames(ILeagueSource source, IEnumerable<string> puuids, CancellationToken cancellation)
    {
        var missing = new List<string>();

        lock (_gate)
        {
            foreach (var puuid in puuids)
            {
                if (!_snapshot.Names.ContainsKey(puuid) && _lookingUp.Add(puuid))
                {
                    missing.Add(puuid);
                }
            }
        }

        if (missing.Count == 0)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            var found = new Dictionary<string, (string, string)>();

            foreach (var puuid in missing)
            {
                try
                {
                    if (GameReaders.ReadSummoner(await source.ReadAsync($"lol-summoner/v2/summoners/puuid/{Uri.EscapeDataString(puuid)}", cancellation)) is { GameName.Length: > 0 } summoner)
                    {
                        found[puuid] = (summoner.GameName, summoner.TagLine);
                    }
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }

            lock (_gate)
            {
                foreach (var puuid in missing)
                {
                    _lookingUp.Remove(puuid);
                }
            }

            if (found.Count > 0)
            {
                Update(cancellation, s =>
                {
                    var names = new Dictionary<string, (string, string)>(s.Names);

                    foreach (var (puuid, name) in found)
                    {
                        names[puuid] = name;
                    }

                    // Old names are dropped once there are many, so this doesn't grow all evening.
                    return s with { Names = names.Count > 200 ? found : names };
                });
            }
        }, cancellation);
    }

    // Nothing is taken from a connection that's over: its last answers can come after another client was chosen.
    private void Update(CancellationToken connection, Func<GameSnapshot, GameSnapshot> change)
    {
        bool changed;

        lock (_gate)
        {
            if (connection.IsCancellationRequested)
            {
                return;
            }

            var next = change(_snapshot);
            changed = !ReferenceEquals(next, _snapshot);
            _snapshot = next;
        }

        if (changed)
        {
            Changed?.Invoke();
        }
    }
}
