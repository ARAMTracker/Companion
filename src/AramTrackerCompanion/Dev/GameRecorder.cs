using System.Text.Json;
using System.Text.RegularExpressions;
using AramTrackerCompanion.Lcu;

namespace AramTrackerCompanion.Dev;

// Writes down everything the League client and the game say about one ARAM or Mayhem game, from champion select until
// some minutes after it, to see what there is to build on. Only in development builds (see the project file): a
// release doesn't contain this code.
//
// It only reads, as the rest of the app does, and only addresses about the game: no chat, sign-in, store or friends.
// Passwords, tokens and keys are taken out before anything is written. The files stay on this PC and are never sent.
internal sealed partial class GameRecorder(string root, Func<IRecorderSource?> connect) : IDisposable
{
    internal const string Challenges = "lol-challenges/v1/challenges/local-player";
    internal const string AllGameData = "liveclientdata/allgamedata";
    private const string MyChallenges = "lol-challenges/v1/my-updated-challenges/{game}";
    private const string EveryonesChallenges = "lol-challenges/v1/updated-challenges/{game}/player ";
    private const string Session = "lol-gameflow/v1/session";
    private const string Game = "lol-match-history/v1/games/{game}";
    private const string Timeline = "lol-match-history/v1/game-timelines/{game}";

    // ARAM, and Mayhem with its relatives. Any other game on the Howling Abyss is recorded too.
    private static readonly long[] Queues = [450, 2400, 2401, 2403, 2405, 2410, 2450];

    private static readonly string[] InSelect =
    [
        Session,
        "lol-champ-select/v1/session",
        "lol-champ-select/v1/session/timer",
        "lol-champ-select/v1/session/my-selection",
        "lol-champ-select/v1/session/champion-swaps",
        "lol-champ-select/v1/ongoing-champion-swap",
        "lol-champ-select/v1/pickable-champion-ids",
        "lol-champ-select/v1/disabled-champion-ids",
        "lol-champ-select/v1/skin-selector-info",
        "lol-champ-select/v1/team-boost",
        "lol-champ-select/v1/aw-set",
        "lol-champ-select/v1/pin-drop-notification",
        "lol-champ-select/v1/sfx-notifications",
        "lol-lobby-team-builder/champ-select/v1/session",
        "lol-lobby-team-builder/champ-select/v1/subset-champion-list",
        "lol-lobby-team-builder/champ-select/v1/crowd-favorte-champion-list",
        "lol-lobby-team-builder/champ-select/v1/aw-set",
        "lol-lobby-team-builder/champ-select/v1/team-boost",
    ];

    // Once, when the recording starts: how things stood before the game, to compare with after it.
    private static readonly string[] Before =
    [
        Challenges,
        "lol-champion-mastery/v1/local-player/champion-mastery",
        "lol-statstones/v2/player-summary-self",
        "lol-honor-v2/v1/recognition-history",
        "lol-game-queues/v1/queues/{queue}",
        "lol-maps/v2/map/12/KIWI",
    ];

    private static readonly string[] AfterGame =
    [
        Session,
        "lol-pre-end-of-game/v1/currentSequenceEvent",
        "lol-end-of-game/v1/gameclient-eog-stats-block",
        "lol-end-of-game/v1/eog-stats-block",
        "lol-end-of-game/v1/champion-mastery-updates",
        MyChallenges,
        "lol-champion-mastery/v1/notifications",
        "lol-honor-v2/v1/ballot",
        "lol-honor-v2/v1/recognition-history",
        "lol-statstones/v1/eog-notifications/{game}",
        "lol-gameflow/v1/early-exit-notifications/eog",
        Game,
        Timeline,
    ];

    // What the game itself serves beside the whole: asked for once, to see if any of it has more.
    private static readonly string[] GameParts =
    [
        "swagger/v3/openapi.json", "liveclientdata/activeplayer", "liveclientdata/activeplayerabilities",
        "liveclientdata/activeplayerrunes", "liveclientdata/playerlist", "liveclientdata/eventdata", "liveclientdata/gamestats",
    ];

    private static readonly TimeSpan KeepLooking = TimeSpan.FromMinutes(10);

    private GameRecording? _now;
    private volatile string _phase = "None";

    // What to say about it, and the folder.
    public event Action<string, string>? Finished;

    // A test's waits take no time.
    internal Func<TimeSpan, CancellationToken, Task> Wait { get; init; } = Task.Delay;

    internal Func<DateTimeOffset> Clock { get; init; } = () => DateTimeOffset.Now;

    public async Task RunAsync(CancellationToken cancellation)
    {
        try
        {
            while (!cancellation.IsCancellationRequested)
            {
                try
                {
                    using var source = connect();

                    if (source is not null)
                    {
                        await FollowAsync(source, cancellation);
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    Log.Error("The recorder stumbled", exception);
                }

                await Wait(TimeSpan.FromSeconds(3), cancellation);
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            Finish();
        }
    }

    // Something the app itself saw.
    public void Note(string source, object value) => _now?.Save(source, _phase, 200, JsonSerializer.SerializeToElement(value));

    public void Dispose() => Finish();

    private async Task FollowAsync(IRecorderSource source, CancellationToken cancellation)
    {
        using var ours = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        var listening = ListenAsync(source, ours.Token);

        try
        {
            while (!cancellation.IsCancellationRequested)
            {
                var (status, body) = await source.LeagueAsync("lol-gameflow/v1/gameflow-phase", cancellation);

                if (status == 0)
                {
                    // The client closed: nothing more comes.
                    Finish();
                    return;
                }

                _phase = body is { ValueKind: JsonValueKind.String } text ? text.GetString() ?? "None" : "None";
                await StepAsync(source, _phase, cancellation);
                await Wait(TimeSpan.FromSeconds(_now is { Stage: RecordingStage.Playing } ? 2 : 1), cancellation);
            }
        }
        finally
        {
            await ours.CancelAsync();
            await listening;
        }
    }

    private async Task StepAsync(IRecorderSource source, string phase, CancellationToken cancellation)
    {
        switch (phase)
        {
            case "ChampSelect":
                if (_now is { Stage: not RecordingStage.Select } previous)
                {
                    // The next game began before this one was done with: one last look at it.
                    await ReadAsync(source, [Challenges], cancellation, "after");
                    await ReadAsync(source, [MyChallenges, Game, Timeline], cancellation);
                    previous.EndedAt ??= Clock();
                    Finish();
                }

                if (_now is not null || await BeginAsync(source, RecordingStage.Select, cancellation))
                {
                    await ReadAsync(source, InSelect, cancellation);
                }

                break;

            case "GameStart" or "InProgress" or "Reconnect":
                if (_now is not null || await BeginAsync(source, RecordingStage.Playing, cancellation))
                {
                    _now!.Stage = RecordingStage.Playing;
                    await PlayAsync(source, _now, cancellation);
                }

                break;

            case "None" or "Lobby" or "Matchmaking" or "ReadyCheck" when _now is { Stage: RecordingStage.Select } left:
                // Someone left champion select: there was no game.
                _now = null;
                left.Discard();
                break;

            default:
                if (_now is { } recording)
                {
                    await AfterAsync(source, recording, cancellation);
                }

                break;
        }
    }

    private async Task<bool> BeginAsync(IRecorderSource source, RecordingStage stage, CancellationToken cancellation)
    {
        var (_, session) = await source.LeagueAsync(Session, cancellation);
        var queue = Number(session, "gameData", "queue", "id") ?? 0;
        var map = Number(session, "map", "id") ?? Number(session, "gameData", "queue", "mapId") ?? 0;

        if (!Queues.Contains(queue) && map != 12)
        {
            return false;
        }

        _now = new GameRecording(root, Clock, queue == 2400 ? "mayhem" : $"queue {queue}", queue) { Stage = stage };
        Log.Info("Recording a game", ("queue", queue), ("from", stage));
        await ReadAsync(source, Before, cancellation, "before");
        return true;
    }

    private async Task PlayAsync(IRecorderSource source, GameRecording recording, CancellationToken cancellation)
    {
        var (status, live) = await source.GameAsync(AllGameData, cancellation);

        if (status == 200 && live is { } data)
        {
            recording.SaveLive(_phase, data);

            if (recording.Once("game parts"))
            {
                foreach (var part in GameParts)
                {
                    var (answer, body) = await source.GameAsync(part, cancellation);
                    recording.Save($"game: {part}", _phase, answer, body);
                }
            }
        }

        if (recording.Due("session", TimeSpan.FromSeconds(10)))
        {
            await ReadAsync(source, [Session], cancellation);
        }
    }

    private async Task AfterAsync(IRecorderSource source, GameRecording recording, CancellationToken cancellation)
    {
        recording.Stage = RecordingStage.After;
        recording.EndedAt ??= Clock();
        var since = Clock() - recording.EndedAt.Value;

        // Often at first, when the screens come and go, and now and then later.
        if (since < TimeSpan.FromMinutes(2) || recording.Due("after", TimeSpan.FromSeconds(15)))
        {
            await ReadAsync(source, AfterGame, cancellation);
        }

        if (recording.Due("challenges", TimeSpan.FromSeconds(12)))
        {
            await ReadAsync(source, [Challenges], cancellation, "after");
            await AskForEveryoneAsync(source, recording, cancellation);
        }

        if (since > TimeSpan.FromSeconds(90) && recording.Once("first summary"))
        {
            recording.WriteSummary();
        }

        if (since > KeepLooking)
        {
            Finish();
        }
    }

    // Whether the client says which challenges a game moved for the others in it too, or only for the player.
    private static async Task AskForEveryoneAsync(IRecorderSource source, GameRecording recording, CancellationToken cancellation)
    {
        if (recording.Last(Game) is not { ValueKind: JsonValueKind.Object } game || recording.GameId is not { } id
            || !game.TryGetProperty("participantIdentities", out var people) || people.ValueKind != JsonValueKind.Array)
        {
            return;
        }

        var number = 0;

        foreach (var person in people.EnumerateArray())
        {
            number++;
            var name = EveryonesChallenges + number;

            if (recording.Last(name) is null
                && person.TryGetProperty("player", out var player) && player.TryGetProperty("puuid", out var puuid) && puuid.GetString() is { Length: > 0 } who)
            {
                var (status, body) = await source.LeagueAsync($"lol-challenges/v1/updated-challenges/{id}/{Uri.EscapeDataString(who)}", cancellation);
                recording.Save(name, "after", status, body);
            }
        }
    }

    private async Task ReadAsync(IRecorderSource source, IEnumerable<string> paths, CancellationToken cancellation, string? when = null)
    {
        foreach (var path in paths)
        {
            if (_now is not { } recording)
            {
                return;
            }

            if (path.Contains("{game}", StringComparison.Ordinal) && recording.GameId is null)
            {
                continue;
            }

            var address = path.Replace("{game}", $"{recording.GameId}", StringComparison.Ordinal).Replace("{queue}", $"{recording.Queue}", StringComparison.Ordinal);
            var (status, body) = await source.LeagueAsync(address, cancellation);
            recording.Save(path == Challenges ? $"{path} ({when})" : path, when ?? _phase, status, body);

            // In champion select the session still has the last game's number, so only a game that's begun says which it is.
            if (path == Session && Number(body, "gameData", "gameId") is > 0 and var id && recording.Stage != RecordingStage.Select)
            {
                recording.GameId = id;
            }
        }
    }

    private async Task ListenAsync(IRecorderSource source, CancellationToken cancellation)
    {
        while (!cancellation.IsCancellationRequested)
        {
            try
            {
                await source.ListenAsync(heard =>
                {
                    if (!PrivateAddress().IsMatch(heard.Uri))
                    {
                        _now?.Heard(_phase, heard);
                    }

                    return Task.CompletedTask;
                }, cancellation);

                await Wait(TimeSpan.FromSeconds(5), cancellation);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception exception)
            {
                Log.Warn("The recorder lost the client's events", ("error", exception.GetType().Name));

                if (!await PauseAsync(cancellation))
                {
                    return;
                }
            }
        }
    }

    private async Task<bool> PauseAsync(CancellationToken cancellation)
    {
        try
        {
            await Wait(TimeSpan.FromSeconds(5), cancellation);
            return true;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private void Finish()
    {
        if (Interlocked.Exchange(ref _now, null) is not { } recording)
        {
            return;
        }

        if (recording.Stage == RecordingStage.Select)
        {
            recording.Discard();
            return;
        }

        try
        {
            var text = recording.WriteSummary();
            recording.Dispose();
            Log.Info("Recorded a game", ("folder", Path.GetFileName(recording.Folder)));
            Finished?.Invoke(text, recording.Folder);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.Error("The recording couldn't be finished", exception);
        }
    }

    internal static long? Number(JsonElement? from, params string[] path)
    {
        if (from is not { } at)
        {
            return null;
        }

        foreach (var name in path)
        {
            if (at.ValueKind != JsonValueKind.Object || !at.TryGetProperty(name, out at))
            {
                return null;
            }
        }

        return at.ValueKind == JsonValueKind.Number && at.TryGetInt64(out var number) ? number : null;
    }

    [GeneratedRegex("token|voice|chat|login|rso|entitlement", RegexOptions.IgnoreCase)]
    private static partial Regex PrivateAddress();
}
