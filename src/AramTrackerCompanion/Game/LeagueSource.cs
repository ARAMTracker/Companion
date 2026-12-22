using System.Text.Json;
using AramTrackerCompanion.Lcu;

namespace AramTrackerCompanion.Game;

// Where the app reads the League client from: the real one, or the demo that plays a game without League.
internal interface ILeagueSource : IDisposable
{
    Task<JsonElement?> ReadAsync(string path, CancellationToken cancellation);

    Task ListenAsync(IReadOnlyCollection<string> events, Func<LeagueEvent, Task> onEvent, CancellationToken cancellation);

    Task<JsonElement?> ReadLiveGameAsync(CancellationToken cancellation);
}

internal interface ILeagueConnector
{
    // A made-up client: nothing it says is ever sent to ARAM Tracker.
    bool MadeUp => false;

    ILeagueSource? TryConnect();
}

internal sealed class LocalLeagueConnector : ILeagueConnector
{
    public ILeagueSource? TryConnect() => LeagueClientLocator.TryFind() is { } connection ? new LocalLeagueSource(connection) : null;
}

internal sealed class LocalLeagueSource(LeagueClientConnection connection) : ILeagueSource
{
    private readonly LeagueClientService _client = new(connection);
    private readonly LiveClientService _live = new();

    public Task<JsonElement?> ReadAsync(string path, CancellationToken cancellation) => _client.ReadAsync(path, cancellation);

    public Task ListenAsync(IReadOnlyCollection<string> events, Func<LeagueEvent, Task> onEvent, CancellationToken cancellation) =>
        _client.ListenAsync(events, onEvent, cancellation);

    public Task<JsonElement?> ReadLiveGameAsync(CancellationToken cancellation) => _live.GetAllGameDataAsync(cancellation);

    public void Dispose()
    {
        _client.Dispose();
        _live.Dispose();
    }
}
