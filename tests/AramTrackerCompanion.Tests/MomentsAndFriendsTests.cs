using System.Text.Json;
using AramTrackerCompanion.Game;

namespace AramTrackerCompanion.Tests;

public class MomentsAndFriendsTests
{
    private static readonly HashSet<string> Me = new(["Demo Player", "Demo Player#DEMO"], StringComparer.OrdinalIgnoreCase);

    private static JsonElement Game(params object[] events) =>
        JsonSerializer.SerializeToElement(new Dictionary<string, object> { ["events"] = new Dictionary<string, object> { ["Events"] = events } });

    private static Dictionary<string, object> Kill(double at, string killer, string victim) =>
        new() { ["EventName"] = "ChampionKill", ["EventTime"] = at, ["KillerName"] = killer, ["VictimName"] = victim };

    private static Dictionary<string, object> Multi(double at, int size, string killer = "Demo Player") =>
        new() { ["EventName"] = "Multikill", ["EventTime"] = at, ["KillerName"] = killer, ["KillStreak"] = size };

    [Fact]
    public void A_pentakill_is_one_moment_and_only_the_players_own_count()
    {
        var moments = GameMoments.Read(Game(
            Multi(600, 2), Multi(603, 3), Multi(607, 4), Multi(612, 5),
            Multi(900, 2), Multi(904, 3),
            Multi(950, 4, "Someone Else")), Me, "ORDER");

        Assert.Equal([new Moment("penta", 612), new Moment("triple", 904)], moments);
    }

    [Fact]
    public void First_blood_a_run_of_kills_and_the_last_kill_of_an_ace_are_moments()
    {
        var moments = GameMoments.Read(Game(
            Kill(100, "Demo Player", "A"),
            new Dictionary<string, object> { ["EventName"] = "FirstBlood", ["EventTime"] = 100.0, ["Recipient"] = "Demo Player" },
            Kill(200, "Demo Player", "B"), Kill(300, "Demo Player", "C"), Kill(400, "Demo Player", "D"), Kill(500, "Demo Player", "E"),
            Kill(600, "E", "Demo Player"),
            Kill(700, "Demo Player", "A"),
            new Dictionary<string, object> { ["EventName"] = "Ace", ["EventTime"] = 700.0, ["Acer"] = "Demo Player", ["AcingTeam"] = "ORDER" },
            new Dictionary<string, object> { ["EventName"] = "Ace", ["EventTime"] = 800.0, ["Acer"] = "Demo Player", ["AcingTeam"] = "CHAOS" }), Me, "ORDER");

        Assert.Equal([new Moment("firstBlood", 100), new Moment("spree", 500, 5), new Moment("ace", 700)], moments);
    }

    [Fact]
    public void The_enemy_who_got_the_player_most_and_the_one_they_got_most_are_the_games_rivals()
    {
        var others = new Dictionary<string, (string Alias, string Name, string Team)>(StringComparer.OrdinalIgnoreCase)
        {
            ["Get Excited"] = ("Jinx", "Jinx", "CHAOS"),
            ["Cow Tipping"] = ("Alistar", "Alistar", "CHAOS"),
            ["Poro Rider"] = ("Lux", "Lux", "ORDER"),
        };

        var moments = GameMoments.Read(Game(
            Kill(100, "Get Excited", "Demo Player"), Kill(200, "Get Excited", "Demo Player"), Kill(300, "Cow Tipping", "Demo Player"), Kill(400, "Get Excited", "Demo Player"),
            Kill(150, "Demo Player", "Cow Tipping"), Kill(250, "Demo Player", "Cow Tipping"),
            Kill(500, "Turret_T2_C_05_A", "Demo Player"), Kill(600, "Poro Rider", "Demo Player")), Me, "ORDER", others);

        // Jinx three times; Alistar only twice, which isn't a rival yet; a turret and a teammate never are.
        Assert.Equal([new Moment("nemesis", 400, 3, "Jinx", "Jinx")], moments.Where(m => m.Kind is "nemesis" or "victim"));
    }

    [Fact]
    public void A_game_without_events_or_without_the_player_has_no_moments()
    {
        Assert.Empty(GameMoments.Read(JsonSerializer.SerializeToElement(new { gameData = new { } }), Me, "ORDER"));
        Assert.Empty(GameMoments.Read(Game(Multi(600, 5)), new HashSet<string>(), "ORDER"));
    }

    [Fact]
    public void Highlights_are_kept_for_the_game_and_after_a_restart_but_a_made_up_games_only_in_memory()
    {
        using var directory = new TempDirectory();
        var live = new LiveGameInfo(700, "KIWI", [], null, [new Moment("quadra", 650)]);

        new MomentStore(directory.Path).Note(GameSnapshot.Offline with { GameId = 7_400_000_001, Live = live });
        var practice = new MomentStore(directory.Path);
        practice.Note(GameSnapshot.Offline with { GameId = 7_400_000_002, Live = live, MadeUp = true });

        Assert.Equal([new Moment("quadra", 650)], new MomentStore(directory.Path).For("EUW1_7400000001"));
        Assert.Equal([new Moment("quadra", 650)], practice.For("EUW1_7400000002"));
        Assert.Empty(new MomentStore(directory.Path).For("EUW1_7400000002"));
        Assert.Empty(practice.For("not a match"));
    }

    private static JsonElement Friend(string availability, string status, string queue, string champion = "", string started = "") => JsonSerializer.SerializeToElement(new
    {
        availability,
        gameName = "Binding Betty",
        gameTag = "EUW",
        icon = 4025,
        pid = "betty@eu1.pvp.net",
        product = "league_of_legends",
        lol = new Dictionary<string, string> { ["gameStatus"] = status, ["queueId"] = queue, ["championId"] = champion, ["timeStamp"] = started },
    });

    [Fact]
    public void A_friend_counts_while_in_aram_or_mayhem_and_the_client_writes_its_numbers_as_text()
    {
        Assert.Equal(
            new LeagueFriend("betty@eu1.pvp.net", "Binding Betty", "EUW", 4025, "inGame", 2400, 25, 1_765_900_000_000),
            GameReaders.ReadFriend(Friend("dnd", "inGame", "2400", "25", "1765900000000")));
        Assert.Equal("lobby", GameReaders.ReadFriend(Friend("chat", "hosting_ARAM_UNRANKED_5x5", "450"))?.Status);
        Assert.Null(GameReaders.ReadFriend(Friend("chat", "championSelect", "450"))?.ChampionId);

        Assert.Null(GameReaders.ReadFriend(Friend("dnd", "inGame", "420", "25", "1765900000000")));
        Assert.Null(GameReaders.ReadFriend(Friend("offline", "inGame", "450")));
        Assert.Null(GameReaders.ReadFriend(Friend("chat", "outOfGame", "450")));
    }
}
