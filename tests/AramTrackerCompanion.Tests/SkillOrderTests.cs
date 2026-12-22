using System.Text.Json;
using AramTrackerCompanion.Game;

namespace AramTrackerCompanion.Tests;

public class SkillOrderTests
{
    private static readonly Summoner Me = new("me-puuid", "Me", "EUW", 30, 1);

    private static GameSnapshot Playing(long gameId, int q, int w, int e, int r, string phase = "InProgress") => new()
    {
        Phase = phase,
        GameId = gameId,
        Summoner = Me,
        Live = new LiveGameInfo(60, "KIWI", [], 0, MyAbilities: new LiveAbilities(q, w, e, r)),
    };

    // Points as the game has them after each read, from three at the start (Q, W and E together) to the end.
    private static IEnumerable<GameSnapshot> Game(long gameId, string order, int firstRead = 3)
    {
        for (var spent = firstRead; spent <= order.Length; spent++)
        {
            var taken = order[..spent];
            yield return Playing(gameId, taken.Count(c => c == 'Q'), taken.Count(c => c == 'W'), taken.Count(c => c == 'E'), taken.Count(c => c == 'R'));
        }
    }

    [Fact]
    public void Reads_the_players_ability_points_from_the_game()
    {
        var data = JsonDocument.Parse("""
            {
              "activePlayer": {"riotId": "Me#EUW", "level": 7, "abilities": {"Passive": {}, "Q": {"abilityLevel": 3}, "W": {"abilityLevel": 1}, "E": {"abilityLevel": 2}, "R": {"abilityLevel": 1}}},
              "allPlayers": [{"riotId": "Me#EUW", "championName": "Lux", "team": "ORDER", "scores": {}}],
              "gameData": {"gameTime": 300}
            }
            """).RootElement;

        Assert.Equal(new LiveAbilities(3, 1, 2, 1), GameReaders.ReadLiveGame(data, null)!.MyAbilities);
    }

    [Fact]
    public void Points_that_came_together_go_in_the_order_the_abilities_end_up_maxed()
    {
        // Q, E and W at the start in one read, then one point a read: E is maxed first, then Q, then W.
        string[] steps = ["QWE", "E", "E", "R", "E", "Q", "E", "Q", "R", "Q", "Q", "W", "W", "R", "W", "W"];

        Assert.Equal("EQW", SkillOrder.MaxOrder(steps));
        Assert.Equal("EQWEEREQEQRQQWWRWW", SkillOrder.Join(steps));
        Assert.Equal("QQ", SkillOrder.Step(new LiveAbilities(1, 1, 1, 0), new LiveAbilities(3, 1, 1, 0)));
    }

    [Fact]
    public void Keeps_the_order_of_a_game_followed_from_its_start_when_it_ends()
    {
        using var directory = new TempDirectory();
        var store = new SkillOrderStore(directory.Path);
        var watch = new SkillOrderWatch(store);

        foreach (var snapshot in Game(7001, "QWEQQRQWQWRWWEERE"))
        {
            watch.See(snapshot);
        }

        Assert.Null(store.Find(7001));
        watch.See(new GameSnapshot { Phase = "WaitingForStats", GameId = 7001, Summoner = Me });

        Assert.Equal(new KeptSkillOrder(7001, "me-puuid", "QWEQQRQWQWRWWEERE"), store.Find(7001));
        // Kept on disk until the game is sent.
        Assert.Equal("QWEQQRQWQWRWWEERE", new SkillOrderStore(directory.Path).Find(7001)?.Order);
    }

    [Fact]
    public void Keeps_nothing_for_a_game_joined_late_or_a_made_up_one()
    {
        using var directory = new TempDirectory();
        var store = new SkillOrderStore(directory.Path);
        var watch = new SkillOrderWatch(store);

        // First read at level 8: the order of the points before can't be known.
        foreach (var snapshot in Game(7002, "QWEQQRQWQWRWWEERE", firstRead: 8))
        {
            watch.See(snapshot);
        }

        watch.See(new GameSnapshot { Phase = "EndOfGame", GameId = 7002, Summoner = Me });

        foreach (var snapshot in Game(7003, "QWEQQRQWQWRWWEERE"))
        {
            watch.See(snapshot with { MadeUp = true });
        }

        watch.See(new GameSnapshot { Phase = "EndOfGame", GameId = 7003, Summoner = Me, MadeUp = true });

        Assert.Null(store.Find(7002));
        Assert.Null(store.Find(7003));
    }

    [Fact]
    public void A_new_game_ends_the_one_before()
    {
        using var directory = new TempDirectory();
        var store = new SkillOrderStore(directory.Path);
        var watch = new SkillOrderWatch(store);

        foreach (var snapshot in Game(7004, "EQWEEREQEQ"))
        {
            watch.See(snapshot);
        }

        watch.See(Playing(7005, 1, 1, 1, 0));

        Assert.Equal("EQWEEREQEQ", store.Find(7004)?.Order);
    }
}
