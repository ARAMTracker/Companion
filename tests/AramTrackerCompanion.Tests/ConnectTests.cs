using System.Net;
using AramTrackerCompanion.Account;
using AramTrackerCompanion.Api;
using AramTrackerCompanion.App;
using AramTrackerCompanion.Insights;
using AramTrackerCompanion.Settings;

namespace AramTrackerCompanion.Tests;

// Connecting without a code: the website's page is opened, the player confirms there, and the companion pairs with the
// code it collects. And what works before it's connected.
public class ConnectTests
{
    private const string BaseUrl = "https://example.test/api/v1/companion";
    private const string Secret = "s3cr3ts3cr3ts3cr3ts3cr3ts3cr3ts3cr3ts3cr3ts3cr3t";

    private const string PairAnswer = """
        {"token":"atc_test-token","installation":{"id":12,"name":"TEST-PC","created_at":"2026-12-16T12:00:00+00:00"},
         "players":[{"puuid":"x","game_name":"Snow Ball","tag_line":"EUW","region":"EUW","platform":"EUW1"}]}
        """;

    private static string Started(string url = "https://example.test/companion/connect/abcdefghijklmnopqrstuvwxyz123456") =>
        $$"""{"url":"{{url}}","secret":"{{Secret}}","expires_at":"{{DateTimeOffset.UtcNow.AddMinutes(10):O}}","poll_seconds":3}""";

    [Fact]
    public async Task The_page_is_opened_and_the_code_it_gives_once_confirmed_connects_the_companion()
    {
        using var directory = new TempDirectory();
        var polls = 0;
        var handler = new StubHandler((request, _) => request.RequestUri!.AbsolutePath switch
        {
            "/api/v1/companion/connect" => StubHandler.Json(HttpStatusCode.Created, Started()),
            "/api/v1/companion/connect/poll" => ++polls switch
            {
                1 => StubHandler.Json(HttpStatusCode.OK, """{"status":"pending"}"""),
                2 => StubHandler.Json(HttpStatusCode.ServiceUnavailable, "{}"),
                _ => StubHandler.Json(HttpStatusCode.OK, """{"status":"approved","pairing_code":"K7PX2MQ9"}"""),
            },
            "/api/v1/companion/pair" => StubHandler.Json(HttpStatusCode.Created, PairAnswer),
            _ => StubHandler.Json(HttpStatusCode.NotFound, "{}"),
        });
        using var api = new AramTrackerApiService(BaseUrl, handler);
        var authentication = new AuthenticationService(api, new SettingsService(directory.Path), new TokenStore(directory.Path)) { PollEvery = TimeSpan.FromMilliseconds(5) };
        Uri? opened = null;

        var end = await authentication.ConnectAsync("Snow Ball#EUW", page => opened = page, CancellationToken.None);

        Assert.Equal(ConnectEnd.Connected, end);
        Assert.True(authentication.IsLinked);
        Assert.Equal("https://example.test/companion/connect/abcdefghijklmnopqrstuvwxyz123456", opened?.AbsoluteUri);

        // It asked as who League is signed in as, without a token, and paired with the code it was given.
        var asked = handler.Requests.First(r => r.Path.EndsWith("/connect", StringComparison.Ordinal));
        Assert.Null(asked.Authorization);
        Assert.Contains("\"riot_id\":\"Snow Ball#EUW\"", asked.Body);
        Assert.Contains("K7PX2MQ9", handler.Requests.Single(r => r.Path.EndsWith("/pair", StringComparison.Ordinal)).Body);
        Assert.Equal(3, polls);
    }

    [Fact]
    public async Task Turned_down_on_the_website_it_stops_and_isnt_connected()
    {
        using var directory = new TempDirectory();
        var handler = new StubHandler((request, _) => request.RequestUri!.AbsolutePath.EndsWith("/poll", StringComparison.Ordinal)
            ? StubHandler.Json(HttpStatusCode.OK, """{"status":"denied"}""")
            : StubHandler.Json(HttpStatusCode.Created, Started()));
        using var api = new AramTrackerApiService(BaseUrl, handler);
        var authentication = new AuthenticationService(api, new SettingsService(directory.Path), new TokenStore(directory.Path)) { PollEvery = TimeSpan.FromMilliseconds(5) };

        Assert.Equal(ConnectEnd.Denied, await authentication.ConnectAsync(null, _ => { }, CancellationToken.None));
        Assert.False(authentication.IsLinked);
    }

    [Fact]
    public async Task Signing_in_on_the_website_failing_for_good_stops_it_with_the_websites_reason()
    {
        using var directory = new TempDirectory();
        var handler = new StubHandler((request, _) => request.RequestUri!.AbsolutePath.EndsWith("/poll", StringComparison.Ordinal)
            ? StubHandler.Json(HttpStatusCode.OK, """{"status":"failed","reason":"signups_closed","message":"New sign-ups are closed at the moment."}""")
            : StubHandler.Json(HttpStatusCode.Created, Started()));
        using var api = new AramTrackerApiService(BaseUrl, handler);
        var authentication = new AuthenticationService(api, new SettingsService(directory.Path), new TokenStore(directory.Path)) { PollEvery = TimeSpan.FromMilliseconds(5) };

        var failed = await Assert.ThrowsAsync<ApiException>(() => authentication.ConnectAsync(null, _ => { }, CancellationToken.None));

        Assert.Equal(ApiFailure.Refused, failed.Failure);
        Assert.Equal("New sign-ups are closed at the moment.", failed.Message);
        Assert.False(authentication.IsLinked);
    }

    [Fact]
    public async Task Cancelled_it_tells_the_website_so_the_page_stops_offering_to_connect()
    {
        using var directory = new TempDirectory();
        using var cancel = new CancellationTokenSource();
        var handler = new StubHandler((request, _) =>
        {
            switch (request.RequestUri!.AbsolutePath)
            {
                case "/api/v1/companion/connect":
                    return StubHandler.Json(HttpStatusCode.Created, Started());
                case "/api/v1/companion/connect/poll":
                    cancel.Cancel();
                    return StubHandler.Json(HttpStatusCode.OK, """{"status":"pending"}""");
                default:
                    return new HttpResponseMessage(HttpStatusCode.NoContent);
            }
        });
        using var api = new AramTrackerApiService(BaseUrl, handler);
        var authentication = new AuthenticationService(api, new SettingsService(directory.Path), new TokenStore(directory.Path)) { PollEvery = TimeSpan.FromMilliseconds(5) };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => authentication.ConnectAsync(null, _ => { }, cancel.Token));

        var told = handler.Requests.Single(r => r.Path.EndsWith("/connect/cancel", StringComparison.Ordinal));
        Assert.Contains(Secret, told.Body);
        Assert.Null(told.Authorization);
    }

    [Fact]
    public async Task A_website_that_cant_connect_this_way_yet_says_to_use_a_code()
    {
        using var directory = new TempDirectory();
        var handler = new StubHandler((_, _) => StubHandler.Json(HttpStatusCode.NotFound, """{"message":"The route api/v1/companion/connect could not be found."}"""));
        using var api = new AramTrackerApiService(BaseUrl, handler);
        var authentication = new AuthenticationService(api, new SettingsService(directory.Path), new TokenStore(directory.Path));
        Uri? opened = null;

        var refused = await Assert.ThrowsAsync<ApiException>(() => authentication.ConnectAsync(null, page => opened = page, CancellationToken.None));

        Assert.StartsWith("ARAM Tracker can't be connected from the app yet. Use a code", refused.Message);
        Assert.Null(opened);
    }

    [Fact]
    public async Task Only_the_websites_own_page_is_ever_opened()
    {
        using var directory = new TempDirectory();
        var handler = new StubHandler((_, _) => StubHandler.Json(HttpStatusCode.Created, Started("https://evil.example/connect")));
        using var api = new AramTrackerApiService(BaseUrl, handler);
        var authentication = new AuthenticationService(api, new SettingsService(directory.Path), new TokenStore(directory.Path));
        Uri? opened = null;

        await Assert.ThrowsAsync<ApiException>(() => authentication.ConnectAsync(null, page => opened = page, CancellationToken.None));
        Assert.Null(opened);
    }

    [Fact]
    public async Task Builds_come_before_the_companion_is_connected_and_the_players_own_numbers_dont()
    {
        using var directory = new TempDirectory();
        var handler = new StubHandler((request, _) => request.RequestUri!.AbsolutePath == "/api/v1/companion/champions/89"
            ? StubHandler.Json(HttpStatusCode.OK, """{"champion_id":89,"queue_id":450,"patch":"16.24","patch_name":"26.24","games":40,"win_rate":52.5,"builds":[],"items":[],"spells":[],"runes":[],"augments":[],"url":null}""")
            : StubHandler.Json(HttpStatusCode.Unauthorized, "{}"));
        using var api = new AramTrackerApiService(BaseUrl, handler);
        var authentication = new AuthenticationService(api, new SettingsService(directory.Path), new TokenStore(directory.Path));
        var website = new SiteInsightsService(api, authentication);
        var arrived = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        website.Changed += () => arrived.TrySetResult();

        // Fetched when first asked for: at once from this website, a moment later from a real one.
        if (website.Guide(450, 89) is null)
        {
            await arrived.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }

        Assert.Equal(40, website.Guide(450, 89)?.Games);
        Assert.Null(website.Mine(450));
        Assert.DoesNotContain(handler.Requests, r => r.Path.Contains("/me/", StringComparison.Ordinal) || r.Authorization is not null);
    }

    [Fact]
    public void League_signed_in_to_an_account_not_on_the_profile_is_offered_to_add()
    {
        Assert.Equal("Smurf#EUW", AppStateBuilder.Unlinked("Smurf#EUW", ["Snow Ball#EUW"]));
        Assert.Null(AppStateBuilder.Unlinked("snow ball#euw", ["Snow Ball#EUW"]));
        Assert.Null(AppStateBuilder.Unlinked(null, ["Snow Ball#EUW"]));
        Assert.Null(AppStateBuilder.Unlinked("Smurf#EUW", []));
    }
}
