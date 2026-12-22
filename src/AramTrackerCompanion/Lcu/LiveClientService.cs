using System.Net;
using System.Net.Security;
using System.Text.Json;

namespace AramTrackerCompanion.Lcu;

// The game's own Live Client Data API, on 127.0.0.1:2999 while a game runs. Riot documents it for third-party apps.
// It needs no password and only reads.
internal sealed class LiveClientService : IDisposable
{
    private const string BaseAddress = "https://127.0.0.1:2999/liveclientdata/";

    private readonly HttpClient _http;

    public LiveClientService()
    {
        var handler = new SocketsHttpHandler
        {
            UseProxy = false,
            SslOptions = { RemoteCertificateValidationCallback = AcceptLocalCertificate },
        };

        _http = new HttpClient(handler) { BaseAddress = new Uri(BaseAddress), Timeout = TimeSpan.FromSeconds(3) };
    }

    public async Task<JsonElement?> GetAllGameDataAsync(CancellationToken cancellation)
    {
        try
        {
            using var response = await _http.GetAsync("allgamedata", cancellation);

            if (response.StatusCode != HttpStatusCode.OK)
            {
                return null;
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellation);
            using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellation);
            return document.RootElement.Clone();
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or IOException)
        {
            return null;
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        {
            return null;
        }
    }

    public void Dispose() => _http.Dispose();

    // The game serves a Riot-signed certificate, and only on 127.0.0.1.
    private static bool AcceptLocalCertificate(object sender, object? certificate, object? chain, SslPolicyErrors errors) => true;
}
