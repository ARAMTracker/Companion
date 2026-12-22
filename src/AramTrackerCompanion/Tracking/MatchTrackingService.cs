using System.Net.WebSockets;
using System.Text.Json;
using AramTrackerCompanion.Api;
using AramTrackerCompanion.Game;
using AramTrackerCompanion.Lcu;
using AramTrackerCompanion.Settings;

namespace AramTrackerCompanion.Tracking;

internal enum LeagueClientStatus
{
    TrackingPaused,
    NotRunning,
    Connecting,
    Connected,
    InGame,
}

internal sealed class MatchTrackingService
{
    private const int RecentGameCount = 20;
    // A day short of the website's 14-day limit.
    private static readonly TimeSpan MaxGameAge = UploadService.MaxGameAge - TimeSpan.FromDays(1);

    private static readonly TimeSpan RescanInterval = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan AfterGameRescanDelay = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan ClientSearchInterval = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan ClientReadyTimeout = TimeSpan.FromMinutes(2);

    // A finished game takes a moment to reach the match history.
    private static readonly TimeSpan[] CaptureDelays =
    [
        TimeSpan.FromSeconds(3),
        TimeSpan.FromSeconds(7),
        TimeSpan.FromSeconds(15),
        TimeSpan.FromSeconds(30),
        TimeSpan.FromMinutes(1),
        TimeSpan.FromMinutes(2),
        TimeSpan.FromMinutes(2),
    ];

    private static readonly HashSet<string> InGamePhases = ["GameStart", "InProgress", "Reconnect"];

    private readonly SettingsService _settings;
    private readonly Outbox _outbox;
    private readonly UploadService _uploads;
    private readonly SkillOrderStore? _skillOrders;
    private readonly PurchaseStore? _purchases;
    private readonly SemaphoreSlim _historyGate = new(1, 1);
    private readonly SemaphoreSlim _phaseGate = new(1, 1);

    private CancellationTokenSource? _cancellation;
    private Task _running = Task.CompletedTask;
    private LeagueClientService? _client;
    private (long GameId, long? QueueId)? _liveGame;
    private int _capturing;

    // How long a game that just ended waits for the client's challenges, which come a few seconds after it.
    private static readonly TimeSpan ChallengesWait = TimeSpan.FromSeconds(20);

    public MatchTrackingService(SettingsService settings, Outbox outbox, UploadService uploads, SkillOrderStore? skillOrders = null, PurchaseStore? purchases = null)
    {
        _settings = settings;
        _outbox = outbox;
        _uploads = uploads;
        _skillOrders = skillOrders;
        _purchases = purchases;
    }

    public event Action? StatusChanged;

    public LeagueClientStatus Status { get; private set; } = LeagueClientStatus.TrackingPaused;

    public bool IsRunning => _cancellation is not null;

    public bool IsClientConnected => Status is LeagueClientStatus.Connected or LeagueClientStatus.InGame;

    // A game is being played or read, so this is no moment to restart.
    public bool IsBusy => Status == LeagueClientStatus.InGame || Capturing > 0;

    // Finished games that haven't reached the client's match history yet.
    public int Capturing => Volatile.Read(ref _capturing);

    private List<int> Queues => _settings.Read(s => s.AcceptedQueues.ToList());

    public void Start()
    {
        if (_cancellation is not null)
        {
            return;
        }

        _cancellation = new CancellationTokenSource();
        var cancellation = _cancellation.Token;
        _running = Task.Run(() => RunAsync(cancellation), cancellation);
        Log.Info("Tracking started");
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
        SetStatus(LeagueClientStatus.TrackingPaused);
        Log.Info("Tracking stopped");
    }

    public async Task<bool> RescanAsync()
    {
        if (_client is not { } client || _cancellation is not { } cancellation)
        {
            return false;
        }

        _settings.Update(settings => settings.ProcessedMatchIds.Clear());
        await ImportRecentGamesAsync(client, cancellation.Token);
        return true;
    }

    private async Task RunAsync(CancellationToken cancellation)
    {
        while (!cancellation.IsCancellationRequested)
        {
            var connection = LeagueClientLocator.TryFind();

            if (connection is null)
            {
                SetStatus(LeagueClientStatus.NotRunning);
                await Task.Delay(ClientSearchInterval, cancellation);
                continue;
            }

            try
            {
                await TrackClientAsync(connection, cancellation);
            }
            catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception) when (exception is WebSocketException or HttpRequestException or IOException or InvalidDataException)
            {
                Log.Warn("League client connection lost", ("reason", exception.Message));
            }
            catch (Exception exception)
            {
                Log.Error("Tracking failed unexpectedly", exception);
            }

            SetStatus(LeagueClientStatus.NotRunning);
            await Task.Delay(ReconnectDelay, cancellation);
        }
    }

    private async Task TrackClientAsync(LeagueClientConnection connection, CancellationToken cancellation)
    {
        SetStatus(LeagueClientStatus.Connecting);

        using var client = new LeagueClientService(connection);
        using var session = CancellationTokenSource.CreateLinkedTokenSource(cancellation);

        if (!await WaitUntilReadyAsync(client, cancellation))
        {
            return;
        }

        _client = client;
        _liveGame = null;
        Log.Info("League client connected", ("processId", connection.ProcessId));

        try
        {
            var listening = client.ListenForPhaseChangesAsync(phase => OnPhaseAsync(client, phase, session.Token), session.Token);

            var phase = await client.GetGameflowPhaseAsync(session.Token);
            await OnPhaseAsync(client, phase ?? "None", session.Token);
            await ImportRecentGamesAsync(client, session.Token);
            _ = RescanPeriodicallyAsync(client, session.Token);

            await listening;
            Log.Info("League client closed");
        }
        finally
        {
            _client = null;
            _liveGame = null;
            session.Cancel();
        }
    }

    // The lockfile appears before the client's plugins answer.
    private static async Task<bool> WaitUntilReadyAsync(LeagueClientService client, CancellationToken cancellation)
    {
        var deadline = DateTimeOffset.UtcNow + ClientReadyTimeout;

        while (DateTimeOffset.UtcNow < deadline)
        {
            if (await client.GetCurrentSummonerAsync(cancellation) is not null)
            {
                return true;
            }

            await Task.Delay(TimeSpan.FromSeconds(3), cancellation);
        }

        return false;
    }

    private async Task OnPhaseAsync(LeagueClientService client, string phase, CancellationToken cancellation)
    {
        await _phaseGate.WaitAsync(cancellation);

        try
        {
            await HandlePhaseAsync(client, phase, cancellation);
        }
        finally
        {
            _phaseGate.Release();
        }
    }

    private async Task HandlePhaseAsync(LeagueClientService client, string phase, CancellationToken cancellation)
    {
        Log.Info("Gameflow phase", ("phase", phase));

        // What the end-of-game screen knows about the player, to see what more could be sent.
        if (phase == "EndOfGame" && await client.ReadAsync("lol-end-of-game/v1/eog-stats-block", cancellation) is { } block)
        {
            Log.Info("End-of-game stats", ("stats", ClientStats.EndOfGame(block)), ("players", ClientStats.Players(block)), ("snowballs", ClientStats.Snowballs(block)));
        }

        if (InGamePhases.Contains(phase))
        {
            SetStatus(LeagueClientStatus.InGame);
            _liveGame ??= await ReadLiveGameAsync(client, cancellation);
            return;
        }

        SetStatus(LeagueClientStatus.Connected);

        if (_liveGame is not { } ended)
        {
            return;
        }

        _liveGame = null;

        if (ended.QueueId is { } queueId && !Queues.Any(queue => queue == queueId))
        {
            Log.Info("Game ended in a mode that isn't sent", ("queueId", queueId));
            return;
        }

        Log.Info("Game ended", ("gameId", ended.GameId), ("queueId", ended.QueueId));
        _ = CaptureAsync(client, ended.GameId, cancellation);
        _ = RescanAfterAsync(client, AfterGameRescanDelay, cancellation);
    }

    private async Task RescanPeriodicallyAsync(LeagueClientService client, CancellationToken cancellation)
    {
        while (!cancellation.IsCancellationRequested)
        {
            if (!await RescanAfterAsync(client, RescanInterval, cancellation))
            {
                return;
            }
        }
    }

    private async Task<bool> RescanAfterAsync(LeagueClientService client, TimeSpan delay, CancellationToken cancellation)
    {
        try
        {
            await Task.Delay(delay, cancellation);
            await ImportRecentGamesAsync(client, cancellation);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
        catch (Exception exception) when (exception is WebSocketException or HttpRequestException or IOException or InvalidDataException)
        {
            Log.Warn("Checking recent games failed", ("reason", exception.Message));
            return true;
        }
        catch (Exception exception)
        {
            Log.Error("Checking recent games failed unexpectedly", exception);
            return true;
        }
    }

    private static async Task<(long, long?)?> ReadLiveGameAsync(LeagueClientService client, CancellationToken cancellation)
    {
        if (await client.GetGameflowSessionAsync(cancellation) is not { ValueKind: JsonValueKind.Object } session
            || !session.TryGetProperty("gameData", out var gameData)
            || gameData.ValueKind != JsonValueKind.Object
            || !gameData.TryGetProperty("gameId", out var gameId)
            || !gameId.TryGetInt64(out var id)
            || id <= 0)
        {
            return null;
        }

        long? queueId = gameData.TryGetProperty("queue", out var queue)
            && queue.ValueKind == JsonValueKind.Object
            && queue.TryGetProperty("id", out var queueIdElement)
            && queueIdElement.TryGetInt64(out var parsed)
                ? parsed
                : null;

        return (id, queueId);
    }

    private async Task CaptureAsync(LeagueClientService client, long gameId, CancellationToken cancellation)
    {
        Interlocked.Increment(ref _capturing);

        try
        {
            foreach (var delay in CaptureDelays)
            {
                await Task.Delay(delay, cancellation);

                if (await client.GetGameAsync(gameId, cancellation) is { } game && await HandleAsync(client, game, cancellation, justEnded: true))
                {
                    return;
                }
            }

            Log.Warn("Finished game never appeared in the match history", ("gameId", gameId));
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            Log.Error("Capturing a finished game failed", exception, ("gameId", gameId));
        }
        finally
        {
            Interlocked.Decrement(ref _capturing);
        }
    }

    private async Task ImportRecentGamesAsync(LeagueClientService client, CancellationToken cancellation)
    {
        await _historyGate.WaitAsync(cancellation);

        try
        {
            if (await client.GetRecentGamesAsync(RecentGameCount, cancellation) is not { ValueKind: JsonValueKind.Object } history
                || !history.TryGetProperty("games", out var page)
                || page.ValueKind != JsonValueKind.Object
                || !page.TryGetProperty("games", out var games)
                || games.ValueKind != JsonValueKind.Array)
            {
                Log.Warn("Recent match history was not available");
                return;
            }

            var oldest = DateTimeOffset.UtcNow - MaxGameAge;
            var queues = Queues;

            foreach (var summary in games.EnumerateArray().Reverse())
            {
                if (!MatchMapper.IsFrom(summary, queues)
                    || MatchMapper.MatchId(summary) is not { } matchId
                    || _settings.IsProcessed(matchId)
                    || !summary.TryGetProperty("gameId", out var gameIdElement)
                    || !gameIdElement.TryGetInt64(out var gameId)
                    || !summary.TryGetProperty("gameCreation", out var created)
                    || !created.TryGetInt64(out var createdMs)
                    || DateTimeOffset.FromUnixTimeMilliseconds(createdMs) < oldest)
                {
                    continue;
                }

                if (await client.GetGameAsync(gameId, cancellation) is { } game)
                {
                    await HandleAsync(client, game, cancellation);
                }
            }
        }
        finally
        {
            _historyGate.Release();
        }
    }

    // A game from the match history, with the client's timeline of it when it's one to send, and for Mayhem what its
    // challenges say. A game that just ended waits a little for those, which come a few seconds after it.
    private async Task<bool> HandleAsync(LeagueClientService client, JsonElement game, CancellationToken cancellation, bool justEnded = false)
    {
        JsonElement? timeline = null;
        Dictionary<string, JsonElement>? challenges = null;

        if (MatchMapper.IsFrom(game, Queues) && MatchMapper.MatchId(game) is { } matchId && !_settings.IsProcessed(matchId) && MatchMapper.GameId(game) is { } gameId)
        {
            timeline = await client.GetTimelineAsync(gameId, cancellation);

            if (game.TryGetProperty("queueId", out var queue) && queue.TryGetInt32(out var queueId) && queueId == Game.Queues.Mayhem)
            {
                var me = await client.GetCurrentSummonerAsync(cancellation) is { ValueKind: JsonValueKind.Object } summoner
                    && summoner.TryGetProperty("puuid", out var puuid) ? puuid.GetString() : null;
                challenges = await ClientChallenges.FetchAsync(client.ReadAsync, gameId, me, MatchMapper.Puuids(game).Values, justEnded ? ChallengesWait : TimeSpan.Zero, cancellation);
            }
        }

        return Handle(game, timeline, challenges);
    }

    private bool Handle(JsonElement game, JsonElement? timeline = null, IReadOnlyDictionary<string, JsonElement>? challenges = null)
    {
        var result = MatchMapper.Map(game, Queues);
        var matchId = MatchMapper.MatchId(game);

        switch (result.Outcome)
        {
            case MapOutcome.Mapped when _settings.IsProcessed(result.Match!.MatchId):
                return true;

            case MapOutcome.Mapped:
                // Every player's skill order and purchases from the client's timeline, when it has one.
                Log.Info("Timeline", ("matchId", result.Match!.MatchId), ("found", ClientTimeline.Apply(result.Match!, timeline, game)));
                // And what numbers the match history has, to see what more could be sent.
                Log.Info("Match history stats", ("matchId", result.Match!.MatchId), ("keys", ClientStats.Keys(game)), ("snowballs", ClientStats.Snowballs(game)));

                // Else the player's own skill order, when the game was followed from its start.
                if (MatchMapper.GameId(game) is { } gameId && _skillOrders?.Find(gameId) is { } kept
                    && result.Match!.Participants.FirstOrDefault(p => p.Puuid == kept.Puuid) is { Skills: null } mine)
                {
                    mine.Skills = kept.Order;
                }

                // In Mayhem, whose timeline has no purchases: everyone's, followed in the game. And snowballs and
                // skillshots from the client's challenges.
                if (result.Match!.QueueId == Game.Queues.Mayhem)
                {
                    var bought = MatchMapper.GameId(game) is { } played && _purchases is not null ? _purchases.FillInto(played, result.Match!) : 0;
                    var counted = challenges is null ? 0 : ClientChallenges.Apply(result.Match!, challenges);
                    Log.Info("Mayhem extras", ("matchId", result.Match!.MatchId), ("purchasesFor", bought), ("challengesFor", counted), ("challengesAnswered", challenges?.Count ?? 0));
                }

                _outbox.Add(result.Match!);
                _settings.MarkProcessed(result.Match!.MatchId, tracked: true);
                Log.Info("Match queued", ("matchId", result.Match.MatchId), ("players", result.Match.Participants.Count));
                _uploads.Wake();
                return true;

            case MapOutcome.NotTracked:
                return true;

            case MapOutcome.Unusable:
                if (matchId is not null)
                {
                    _settings.MarkProcessed(matchId, tracked: false);
                }

                Log.Info("Match skipped", ("matchId", matchId), ("reason", result.Reason));
                return true;

            default:
                Log.Info("Match not ready yet", ("matchId", matchId), ("reason", result.Reason));
                return false;
        }
    }

    private void SetStatus(LeagueClientStatus status)
    {
        if (Status == status)
        {
            return;
        }

        Status = status;
        StatusChanged?.Invoke();
    }
}
