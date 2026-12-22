using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using AramTrackerCompanion.Lcu;

namespace AramTrackerCompanion.Dev;

// Where the recorder reads from: the League client and the running game, or a test's stand-in for both.
internal interface IRecorderSource : IDisposable
{
    Task<(int Status, JsonElement? Body)> LeagueAsync(string path, CancellationToken cancellation);

    Task<(int Status, JsonElement? Body)> GameAsync(string path, CancellationToken cancellation);

    Task ListenAsync(Func<LeagueEvent, Task> onEvent, CancellationToken cancellation);
}

internal sealed class RecorderSource : IRecorderSource
{
    // The parts of the client that have to do with a game. Their events are asked for by name, so nothing else arrives.
    private static readonly string[] Plugins =
    [
        "lol-gameflow", "lol-champ-select", "lol-lobby-team-builder", "lol-end-of-game", "lol-pre-end-of-game", "lol-honor-v2",
        "lol-replays", "lol-statstones", "lol-challenges", "lol-champion-mastery", "lol-highlights", "lol-objectives",
        "lol-event-mission", "lol-cap-missions", "lol-spectator",
    ];

    private readonly LeagueClientService _events;
    private readonly HttpClient _league;
    private readonly HttpClient _game;

    private RecorderSource(LeagueClientConnection connection)
    {
        _events = new LeagueClientService(connection);
        _league = Http($"https://127.0.0.1:{connection.Port}/", 10);
        _league.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.ASCII.GetBytes($"riot:{connection.Password}")));
        _game = Http("https://127.0.0.1:2999/", 3);
    }

    public static RecorderSource? TryConnect() => LeagueClientLocator.TryFind() is { } connection ? new RecorderSource(connection) : null;

    public Task<(int Status, JsonElement? Body)> LeagueAsync(string path, CancellationToken cancellation) => GetAsync(_league, path, cancellation);

    public Task<(int Status, JsonElement? Body)> GameAsync(string path, CancellationToken cancellation) => GetAsync(_game, path, cancellation);

    public async Task ListenAsync(Func<LeagueEvent, Task> onEvent, CancellationToken cancellation)
    {
        var (_, help) = await LeagueAsync("help", cancellation);

        if (help is not { ValueKind: JsonValueKind.Object } all || !all.TryGetProperty("events", out var events) || events.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        var names = events.EnumerateObject().Select(e => e.Name).Where(IsAboutTheGame).ToList();

        if (names.Count > 0)
        {
            await _events.ListenAsync(names, onEvent, cancellation);
        }
    }

    public void Dispose()
    {
        _events.Dispose();
        _league.Dispose();
        _game.Dispose();
    }

    private static bool IsAboutTheGame(string name) =>
        Plugins.Any(p => name.StartsWith($"OnJsonApiEvent_{p}_", StringComparison.Ordinal))
        && !name.Contains("voice", StringComparison.OrdinalIgnoreCase)
        && !name.Contains("token", StringComparison.OrdinalIgnoreCase);

    private static HttpClient Http(string address, int seconds) => new(new SocketsHttpHandler
    {
        UseProxy = false,
        // Both serve a certificate of Riot's own, and only on this PC.
        SslOptions = { RemoteCertificateValidationCallback = static (_, _, _, _) => true },
    })
    {
        BaseAddress = new Uri(address),
        Timeout = TimeSpan.FromSeconds(seconds),
    };

    // 0 when nobody answered, and a number below it when the answer couldn't be read.
    private static async Task<(int Status, JsonElement? Body)> GetAsync(HttpClient http, string path, CancellationToken cancellation)
    {
        try
        {
            using var response = await http.GetAsync(path, cancellation);

            if (response.StatusCode != HttpStatusCode.OK)
            {
                return ((int)response.StatusCode, null);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellation);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellation);
            return (200, document.RootElement.Clone());
        }
        catch (HttpRequestException)
        {
            return (0, null);
        }
        catch (Exception exception) when (exception is JsonException or IOException)
        {
            return (-1, null);
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            return (-2, null);
        }
    }
}
