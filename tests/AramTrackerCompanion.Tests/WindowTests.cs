using System.Text.Json;
using AramTrackerCompanion.Account;
using AramTrackerCompanion.Api;
using AramTrackerCompanion.App;
using AramTrackerCompanion.Game;
using AramTrackerCompanion.Insights;
using AramTrackerCompanion.Settings;
using AramTrackerCompanion.Tracking;
using AramTrackerCompanion.Updates;

namespace AramTrackerCompanion.Tests;

// The window's state with everything behind it, on a made-up evening.
internal sealed class DemoWindow : IAsyncDisposable
{
    // Set it to a folder to keep each state as JSON, to look at the page with. The companion's cache/champions.json,
    // copied there as catalog.json, gives them their champions.
    private const string PreviewDirectoryVariable = "ARAMTRACKER_COMPANION_PREVIEWS";

    private static readonly string? Previews = Environment.GetEnvironmentVariable(PreviewDirectoryVariable);

    private readonly TempDirectory _directory = new();
    private readonly AramTrackerApiService _api = new("https://example.test/api/v1/companion", new StubHandler((_, _) => throw new HttpRequestException("offline")));
    private readonly UpdateService _updates;
    private readonly ChampionCatalog _catalog;
    private readonly ItemCatalog _items;

    public DemoWindow(DemoEvening evening)
    {
        if (Previews is { Length: > 0 } && File.Exists(Path.Combine(Previews, "catalog.json")))
        {
            Directory.CreateDirectory(Path.Combine(_directory.Path, "cache"));
            File.Copy(Path.Combine(Previews, "catalog.json"), Path.Combine(_directory.Path, "cache", "champions.json"));
        }

        var settings = new SettingsService(_directory.Path);
        var authentication = new AuthenticationService(_api, settings, new TokenStore(_directory.Path));
        var outbox = new Outbox(_directory.Path);
        var uploads = new UploadService(_api, authentication, outbox, new Outbox(_directory.Path, Outbox.WaitingFile), settings);
        var tracking = new MatchTrackingService(settings, outbox, uploads);
        var website = new SiteInsightsService(_api, authentication);
        _updates = new UpdateService(_api, authentication, settings, () => new HeartbeatRequest("2.0.0", false, 0, 0, null), _directory.Path);
        _catalog = new ChampionCatalog(_directory.Path, new StubHandler((_, _) => throw new HttpRequestException("offline")));
        Game = new GameSessionService(new DemoLeagueConnector(evening));
        Builder = new AppStateBuilder(settings, authentication, tracking, outbox, uploads, new StartupService("ARAMTrackerCompanion.Test"), _updates, Game, _catalog,
            website, new Uri("https://example.test/"), () => false) { MadeUp = new DemoSite(website, evening) };

        // A few of Data Dragon's items, so a game has prices and the other team's defences.
        _items = new ItemCatalog(_directory.Path, new StubHandler((_, _) => throw new HttpRequestException("offline")));
        _items.Use(ItemCatalog.Parse(InGameTests.ItemJson));
        Builder.Items = _items;

        // As the app does: the highlights of the game going on are kept for its result.
        var moments = new MomentStore(_directory.Path);
        Builder.Moments = moments;
        Game.Changed += () => moments.Note(Game.Snapshot);
    }

    public GameSessionService Game { get; }

    public AppStateBuilder Builder { get; }

    public async Task StartAsync()
    {
        await _catalog.LoadAsync(CancellationToken.None);
        Game.Start();
    }

    // The state once it's as asked for, kept for looking at under the name.
    public async Task<ViewState> UntilAsync(Func<ViewState, bool> there, string name)
    {
        var until = DateTime.UtcNow.AddSeconds(15);
        var state = Builder.Build();

        while (!there(state) && DateTime.UtcNow < until)
        {
            await Task.Delay(100);
            state = Builder.Build();
        }

        Assert.True(there(state), $"{name}: still {state.Stage}");

        if (Previews is { Length: > 0 })
        {
            File.WriteAllText(Path.Combine(Previews, name + ".json"), JsonSerializer.Serialize(state, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        }

        return state;
    }

    public async ValueTask DisposeAsync()
    {
        await Game.StopAsync();
        _updates.Dispose();
        _catalog.Dispose();
        _items.Dispose();
        _api.Dispose();
        _directory.Dispose();
    }
}

public class WindowTests
{
    [Fact]
    public async Task The_demo_evening_goes_through_every_stage()
    {
        var seconds = 0.0;
        await using var window = new DemoWindow(new ScriptedEvening(() => Volatile.Read(ref seconds)));
        await window.StartAsync();

        Task<ViewState> AtAsync(double second, Func<ViewState, bool> there, string name)
        {
            Volatile.Write(ref seconds, second);
            return window.UntilAsync(there, name);
        }

        // The friend list is read a moment after the rest of the client.
        var ready = await AtAsync(1, s => s is { Stage: "ready", League: { Status: "connected", Summoner: not null }, Friends.Playing.Count: > 0 } && s.Evening.Games.Any(g => g.Kills > 0), "ready");
        Assert.Equal("Mayhem", ready.Mode.Label);
        Assert.Equal(4, ready.Now!.Month!.Rank);
        Assert.NotEmpty(ready.Friends!.Friends);
        // The client's friends in ARAM or Mayhem now: one the website follows is on their row, the others have their own.
        Assert.Equal("inGame", ready.Friends.Friends.Single(f => f.Name == "Binding Betty#EUW").Now?.Status);
        Assert.Equal(["Shadow Clone", "Windwall Wanda"], ready.Friends.Playing!.Select(p => p.Name).Order());

        foreach (var page in new[] { "race", "games", "champions" })
        {
            window.Builder.Page = page;
            var open = await AtAsync(1, _ => true, page);
            Assert.True(page switch { "race" => open.Race is not null, "games" => open.Games is { Count: > 0 }, _ => open.Champions is not null });
        }

        // In Mayhem the champions page has the augment collection.
        var collection = (await AtAsync(1, s => s.Champions?.Collection is { Loaded: true }, "collection")).Champions!.Collection!;
        Assert.Equal(5, collection.Taken);
        Assert.True(collection.Total > collection.Taken);

        window.Builder.ChampionId = 89;
        await AtAsync(1, _ => true, "champion");
        window.Builder.Page = "now";

        var pick = await AtAsync(10, s => s.Pick is { Me: not null, Candidates.Count: > 4, History.Loaded: true }, "pick");
        Assert.True(pick.Pick!.InPoints);
        Assert.Contains(pick.Pick.Candidates, c => c.Source == "bench" && c.Expected is not null);
        // The player's own last games on the champion they have, however long ago.
        Assert.Equal(3, pick.Pick.History!.Recent.Count);
        Assert.All(pick.Pick.History.Recent, g => Assert.Equal(pick.Pick.Me!.Id, g.Champion.Id));
        await AtAsync(40, s => s.Pick?.Me?.Id == 89, "pick-swapped");

        var playing = await AtAsync(130, s => s.Playing is { Started: true, Items.Count: > 1 }, "playing");
        Assert.NotEmpty(playing.Playing!.Goals);
        // What's left to pay for the build's items comes with their parts, and the other team's items add up to armor.
        Assert.Contains(playing.Playing.Recipes!, r => r.Id == 3068 && r.From.Contains(1029));
        Assert.True(playing.Playing.Theirs is { Armor: > 0, Players.Count: 5 });
        // Nothing of what stood out is shown while the game is played.
        Assert.DoesNotContain("moments", JsonSerializer.Serialize(playing.Playing, new JsonSerializerOptions(JsonSerializerDefaults.Web)), StringComparison.Ordinal);

        // Near the end of the game, its quadra kill.
        await AtAsync(165, s => s.Playing is { GameTime: > 700 }, "playing-late");

        await AtAsync(167, s => s.Result is { Earned: null or { Counted: false }, Pending: false }, "result-counting");
        var result = await AtAsync(168, s => s.Result?.Earned is { Counted: true }, "result");
        Assert.Equal(10, result.Result!.Players.Count);
        Assert.Equal((4, 2), (result.Result.Earned!.Race!.Before.Rank, result.Result.Earned.Race.After.Rank));
        // What stood out in the game, kept from its own list of events, and the augment taken for the first time.
        Assert.Contains(result.Result.Game.Moments!, m => m.Kind == "firstBlood");
        Assert.Contains(result.Result.Game.Moments!, m => m.Kind is "quadra" or "penta");
        // Jinx got the player three times, and they got Alistar three times.
        Assert.Contains(new Moment("nemesis", 780, 3, "Jinx", "Jinx"), result.Result.Game.Moments!);
        Assert.Contains(result.Result.Game.Moments!, m => m is { Kind: "victim", Size: 3 });
        Assert.Equal(new CollectionCount(1, 6, 8), result.Result.Collection);
        Assert.Single(result.Result.Augments, a => a.New);
    }

    [Fact]
    public async Task The_practice_client_goes_where_it_is_told_and_keeps_every_game()
    {
        var evening = new PracticeEvening();
        await using var window = new DemoWindow(evening);
        window.Builder.Practice = new PracticePart(null, null, 0);
        await window.StartAsync();

        var lobby = await window.UntilAsync(s => s is { Stage: "ready", League.Phase: "Lobby" }, "practice-lobby");
        Assert.NotNull(lobby.App.Practice);
        Assert.Empty(lobby.Evening.Games);

        evening.Go("ChampSelect");
        var pick = await window.UntilAsync(s => s.Pick?.Me?.Id == evening.Mine, "practice-pick");
        var bench = evening.Bench[0];
        evening.Swap(bench);
        Assert.NotEqual(bench, pick.Pick!.Me!.Id);
        await window.UntilAsync(s => s.Pick?.Me?.Id == bench, "practice-swapped");

        // Straight from champion select to the end goes through the game.
        evening.Go("EndOfGame");
        var first = await window.UntilAsync(s => s.Result?.Earned is { Counted: true }, "practice-result");
        Assert.Equal(bench, first.Result!.Game.Champion.Id);
        Assert.Single(first.Evening.Games);

        evening.Win = false;
        evening.Choose(Queues.Aram);
        evening.Go("EndOfGame");
        evening.Go("InProgress");
        var second = await window.UntilAsync(s => s is { Stage: "playing", Mode.Key: "aram" }, "practice-playing");
        evening.Go("EndOfGame");
        var ended = await window.UntilAsync(s => s.Result?.Earned is { Counted: true } && s.Result.Mode == "aram", "practice-result-aram");
        Assert.False(ended.Result!.Game.Win);
        Assert.Equal(2, evening.Played.Count);
        Assert.Single(ended.Evening.Games);
        Assert.NotNull(second.Playing);
    }

    [Fact]
    public async Task Friends_in_the_lobby_show_how_it_goes_together()
    {
        var evening = new PracticeEvening();
        await using var window = new DemoWindow(evening);
        await window.StartAsync();
        var alone = await window.UntilAsync(s => s.League.Phase == "Lobby", "lobby-alone");
        Assert.Null(alone.Lobby);

        evening.Invite(1);
        var two = await window.UntilAsync(s => s.Lobby?.Mates is [{ Together: not null }], "lobby-two");
        Assert.Equal(("Poro Rider", 20), (two.Lobby!.Mates[0].Name, two.Lobby.Mates[0].Together!.Wins));
        Assert.Equal((89, 99), (two.Lobby.Mates[0].Pairs[0].Mine.Id, two.Lobby.Mates[0].Champion!.Id));

        evening.Invite(2);
        await window.UntilAsync(s => s.Lobby is { Mates.Count: 2, Party: not null }, "lobby-three");
        evening.Invite(4);
        await window.UntilAsync(s => s.Lobby?.Mates.Count == 4, "lobby-five");

        // Someone leaves, and the lobby is over once champion select starts.
        evening.Invite(0);
        await window.UntilAsync(s => s.Lobby is null, "lobby-left");
        evening.Invite(3);
        await window.UntilAsync(s => s.Lobby?.Mates.Count == 3, "lobby-four");
        evening.Go("ChampSelect");
        await window.UntilAsync(s => s is { Stage: "pick", Lobby: null }, "lobby-over");
    }

    [Fact]
    public async Task An_event_that_counts_one_class_points_at_its_champions()
    {
        static IReadOnlyList<string> Tags(int id) => id == 89 ? ["Tank"] : ["Mage"];
        var evening = new PracticeEvening { Tags = Tags };
        await using var window = new DemoWindow(evening);
        await window.StartAsync();

        var quiet = await window.UntilAsync(s => s.League.Phase == "Lobby", "event-next");
        Assert.Null(quiet.Event!.Live);
        Assert.StartsWith("Winter Brawl", quiet.Event.Next!.Name);

        evening.Choose(DemoEvents.Find("class"));
        var weekend = await window.UntilAsync(s => s.Event?.Live is not null, "event-class");
        Assert.True(weekend.Event!.Live!.OwnBoard);
        Assert.Null(weekend.Event.Live.Rank);

        evening.Go("ChampSelect");
        await window.UntilAsync(s => s.Pick?.Me is not null, "event-class-pick");

        foreach (var live in DemoEvents.All.Where(e => e.Class is null))
        {
            evening.Choose(live);
            evening.Go("EndOfGame");
            var ended = await window.UntilAsync(s => s.Result?.Earned is { Counted: true } && s.Result.Game.MatchId.EndsWith(evening.GameId.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal), $"event-{live.Key}");
            Assert.True(ended.Result!.Earned!.Event!.Counted);
            Assert.Equal(live.OwnBoard, ended.Result.Earned.Breakdown!.All(line => !line.Label.Contains(live.Name, StringComparison.Ordinal)));
            Assert.NotNull(ended.Event!.Live!.Rank);
            evening.Go("Lobby");
            await window.UntilAsync(s => s.League.Phase == "Lobby", $"event-{live.Key}-ready");
        }
    }

    [Fact]
    public async Task Another_champions_build_can_be_looked_at_until_the_pick_changes()
    {
        static IReadOnlyList<string> Tags(int id) => ["Mage"];
        var evening = new PracticeEvening { Tags = Tags };
        await using var window = new DemoWindow(evening);
        await window.StartAsync();
        evening.Go("ChampSelect");

        var own = await window.UntilAsync(s => s.Pick is { Shown: not null, Candidates.Count: > 5 }, "shown-own");
        Assert.Equal(evening.Mine, own.Pick!.Shown!.Id);

        var bench = evening.Bench[2];
        window.Builder.ShownChampion = bench;
        var other = await window.UntilAsync(s => s.Pick?.Shown?.Id == bench, "shown-bench");
        Assert.Equal(bench, other.Pick!.Guide!.ChampionId);

        evening.Swap(evening.Bench[0]);
        var swapped = await window.UntilAsync(s => s.Pick?.Me?.Id == evening.Mine, "shown-swapped");
        Assert.Equal(evening.Mine, swapped.Pick!.Shown!.Id);
    }


    [Fact]
    public async Task A_score_that_comes_late_shows_in_the_next_champion_select()
    {
        var evening = new PracticeEvening { SlowCounting = true };
        await using var window = new DemoWindow(evening);
        await window.StartAsync();

        evening.Go("InProgress");
        await window.UntilAsync(s => s.Stage == "playing", "late-playing");
        evening.Go("EndOfGame");
        var result = await window.UntilAsync(s => s.Result is { Pending: false, Status: "counting" }, "late-result");
        Assert.Null(result.Last);

        evening.Go("ChampSelect");
        var waiting = await window.UntilAsync(s => s is { Stage: "pick", Pick.Me: not null }, "late-waiting");
        Assert.Equal(result.Result!.Game.MatchId, waiting.Last!.Game.MatchId);
        Assert.Equal("counting", waiting.Last.Status);

        evening.SlowCounting = false;
        var counted = await window.UntilAsync(s => s is { Stage: "pick", Last.Earned.Counted: true }, "late-counted");
        Assert.Equal("counted", counted.Last!.Status);
        Assert.Empty(counted.Last.Players);
    }

    [Fact]
    public async Task Another_account_shows_its_own_month_and_games_until_the_next_champion_select()
    {
        var evening = new PracticeEvening();
        await using var window = new DemoWindow(evening);
        await window.StartAsync();

        evening.Go("EndOfGame");
        var result = await window.UntilAsync(s => s.Result?.Earned is { Counted: true }, "account-main");
        Assert.Equal(("Demo Player#DEMO", true), (result.Account.Tiles.Single(a => a.Viewed).RiotId, result.Account.Tiles.Single(a => a.Viewed).SignedIn));

        window.Builder.PickedAccount = "demo smurf#demo";
        window.Builder.Page = "games";
        var other = await window.UntilAsync(s => s.Games is { Count: > 0 }, "account-other");
        Assert.Equal("ready", other.Stage);
        Assert.Equal("Demo Smurf#DEMO", other.Account.Tiles.Single(a => a.Viewed).RiotId);
        Assert.Equal("Demo Smurf", other.Now!.Player!.Name);
        Assert.DoesNotContain(other.Games!, g => g.MatchId == result.Result!.Game.MatchId);

        // A pick is always for the account that's playing.
        evening.Go("ChampSelect");
        var pick = await window.UntilAsync(s => s.Stage == "pick", "account-pick");
        Assert.Equal("Demo Player", pick.Now!.Player!.Name);
    }

    [Fact]
    public async Task Nothing_is_kept_when_the_window_follows_another_client()
    {
        await using var window = new DemoWindow(new PracticeEvening());
        await window.StartAsync();
        await window.UntilAsync(s => s.League.Status == "connected", "switch-before");

        window.Game.Use(new NoClient());

        for (var i = 0; i < 10; i++)
        {
            Assert.Equal((false, LeagueStatus.NotRunning), (window.Game.Snapshot.MadeUp, window.Game.Snapshot.Status));
            Assert.Null(window.Game.Snapshot.Summoner);
            await Task.Delay(50);
        }

        window.Game.Use(new DemoLeagueConnector(new PracticeEvening()));
        await window.UntilAsync(s => s is { League.Status: "connected", App.Demo: true }, "switch-after");
    }

    [Fact]
    public async Task Reads_friends_accounts_and_the_evening_the_way_the_website_sends_them()
    {
        using var api = new AramTrackerApiService("https://example.test/api/v1/companion", new StubHandler((request, _) => StubHandler.Json(System.Net.HttpStatusCode.OK, request.RequestUri!.AbsolutePath switch
        {
            var path when path.EndsWith("/me/friends", StringComparison.Ordinal) => """
                {"queue_id":2400,"following":3,"friends":[{"id":7,"name":"Poro Rider#EUW","icon_id":4895,"level":54,"metal":"verdigris","on_now":true,"last_played_at":"2026-12-14T19:40:00+00:00","wins":1,
                "points":79.5,"games":[{"match_id":"EUW1_1","champion_id":99,"win":true,"points":79.5},{"match_id":"EUW1_2","champion_id":25,"win":false,"points":null}],"url":"https://example.test/u/7"}]}
                """,
            var path when path.EndsWith("/me/accounts", StringComparison.Ordinal) => """
                {"queue_id":2400,"accounts":[{"riot_id":"Main#EUW","main":true,"icon_id":6012,"level":30,"metal":"gold","points":1148,"games":23,"rank":4},
                {"riot_id":"Second#EUW","main":false,"icon_id":null,"level":null,"metal":null,"points":0,"games":0,"rank":null}]}
                """,
            _ => """{"queue_id":2400,"month":{"points":1148,"games":23,"wins":13,"streak":2,"rank":4,"total":214,"rows":[],"chance":null,"average":57.5,"evening":{"games":3,"points":183,"from_rank":9}}}""",
        })));

        var friend = Assert.Single((await api.GetFriendsAsync("token", Queues.Mayhem, CancellationToken.None)).Friends!);
        Assert.Equal((true, 4895, 79.5), (friend.OnNow, friend.IconId!.Value, friend.Points));
        Assert.Equal([99, 25], friend.Games!.Select(g => g.ChampionId));

        var accounts = (await api.GetAccountsAsync("token", Queues.Mayhem, CancellationToken.None)).Accounts!;
        Assert.Equal((true, 4), (accounts[0].Main, accounts[0].Rank!.Value));
        Assert.Null(accounts[1].Rank);

        Assert.Equal(new EveningStart(3, 183, 9), (await api.GetNowAsync("token", Queues.Mayhem, null, CancellationToken.None)).Month!.Evening);
    }

    private sealed class NoClient : ILeagueConnector
    {
        public ILeagueSource? TryConnect() => null;
    }

    [Fact]
    public void Every_file_the_page_loads_is_in_the_exe()
    {
        foreach (var file in new[] { "index.html", "app.css", "app.js", "dom.js", "icons.js", "parts.js", "moments.js", "ingame.js", "shop.js", "views.js", "poster.js", "pictures.js", "events.js", "lobby.js", "report.js", "practice.html", "practice.css", "practice.js", "logo.svg", "fonts/Geist-SemiBold.ttf" })
        {
            Assert.Contains(file, WebAssets.Names);
        }
    }

    private static readonly Rectangle Screen = new(0, 0, 1920, 1040);

    [Fact]
    public void The_window_sits_beside_the_client_where_there_is_room()
    {
        // A 1280 pixel client in the middle leaves 320 on each side, which is just enough.
        Assert.Equal(new Rectangle(1602, 150, 318, 720), DockPlacement.Beside(new Rectangle(320, 150, 1280, 720), Screen, 1));

        var right = DockPlacement.Beside(new Rectangle(0, 150, 1280, 720), Screen, 1)!.Value;
        Assert.Equal((1282, 150, 720), (right.X, right.Y, right.Height));
        Assert.Equal(DockPlacement.WidestWidth, right.Width);

        var left = DockPlacement.Beside(new Rectangle(640, 150, 1280, 720), Screen, 1)!.Value;
        Assert.Equal(638, left.Right);

        // A 1600 pixel client leaves 160: the panel goes over its empty right edge.
        Assert.Equal(new Rectangle(1604, 70, 316, 900), DockPlacement.Beside(new Rectangle(160, 70, 1600, 900), Screen, 1));

        // A client that fills the screen.
        Assert.Null(DockPlacement.Beside(new Rectangle(0, 0, 1920, 1040), Screen, 1));
    }
}

public class NewsWatchTests
{
    private static NowResponse Month(int rank, int games, params NewsItem[] news) => new(2400, null, null, new NowMonth(1148, games, 10, 0, rank, 50,
    [
        new RaceRow(1, false, rank - 1, "Poro Rider#EUW", 1179, 9, null, 0, null, null, null, null, null),
        new RaceRow(2, true, rank, "Me", 1148, games, null, 0, null, null, null, null, null),
    ], null, 50), null, new NewsInfo(news.Length, [.. news], null));

    [Fact]
    public void Looking_at_another_account_is_not_losing_places()
    {
        var watch = new NewsWatch();
        var now = DateTimeOffset.UtcNow;
        NowResponse Of(string name, int rank) => Month(rank, 23) with { Player = new NowPlayer(name, name, null, null, 1, 0, 100, null, null, null) };

        Assert.Null(watch.Look(Of("Main", 4), 0, now, out _));
        Assert.Null(watch.Look(Of("Second", 41), 0, now, out _));
        Assert.Null(watch.Look(Of("Main", 4), 0, now, out _));
        Assert.NotNull(watch.Look(Of("Main", 5), 0, now, out _));
    }

    private static NewsItem Item(long id, string kind) => new(id, kind, null, $"Item {id}", "Text", null, DateTimeOffset.UtcNow);

    [Fact]
    public void Someone_passing_the_owner_is_said_once_and_a_place_lost_by_playing_is_not()
    {
        var watch = new NewsWatch();
        var now = DateTimeOffset.UtcNow;

        Assert.Null(watch.Look(Month(4, 23), 0, now, out _));

        var note = watch.Look(Month(5, 23), 0, now, out _);
        Assert.Equal("Poro Rider passed you", note!.Title);
        Assert.Equal("You're #5 now, 31 points behind.", note.Text);

        Assert.Null(watch.Look(Month(6, 23), 0, now.AddMinutes(20), out _));
        Assert.NotNull(watch.Look(Month(7, 23), 0, now.AddHours(3), out _));
        Assert.Null(watch.Look(Month(9, 24), 0, now.AddHours(6), out _));
    }

    [Fact]
    public void News_is_told_from_the_first_look_on_and_only_what_a_result_does_not_show()
    {
        var watch = new NewsWatch();
        var now = DateTimeOffset.UtcNow;

        Assert.Null(watch.Look(Month(4, 23, Item(40, "event_started")), 0, now, out var newest));
        Assert.Equal(40, newest);

        Assert.Null(watch.Look(Month(4, 23, Item(41, "achievement")), 40, now, out newest));
        Assert.Equal("Item 42", watch.Look(Month(4, 23, Item(42, "champion_top_lost"), Item(41, "achievement")), newest, now, out newest)!.Title);
        Assert.Equal(42, newest);
    }
}
