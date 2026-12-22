using System.Text.Json;
using AramTrackerCompanion.Api;
using AramTrackerCompanion.Game;
using AramTrackerCompanion.Tracking;

namespace AramTrackerCompanion.Tests;

// What a Mayhem game's match history hasn't got, from elsewhere in the client: everyone's purchases, followed in the
// game (PurchaseWatch), and snowballs and skillshots from the challenges (ClientChallenges). Shaped like what the client
// and the game sent in real games recorded on 20 December 2026.
public class MayhemExtrasTests
{
    private const long GameId = 8082748093;
    private const int LongSword = 1036;
    private const int Pickaxe = 1037;
    private const int BlackCleaver = 3071;
    private const int Potion = 2003;
    private const int PoroSnax = 220013;
    private const int Manamune = 3004;
    private const int Muramana = 3042;

    private static LivePlayer Player(string name, params LiveItem[] items) =>
        new(name, "EUW", "Garen", "Garen", 0, "ORDER", 1, 0, 0, 0, 0, items, false, 0, name == "Me");

    private static GameSnapshot At(double seconds, params LivePlayer[] players) => new()
    {
        Phase = "InProgress",
        GameId = GameId,
        Live = new LiveGameInfo(seconds, "KIWI", players, 0),
    };

    private static List<long[]> Bought(params long[][] purchases) => [.. purchases];

    private static LiveItem Item(int id, int slot, int count = 1, int? price = 500) => new(id, "", slot, count, price);

    [Fact]
    public void Follows_what_everyone_bought_and_when()
    {
        using var directory = new TempDirectory();
        var store = new PurchaseStore(directory.Path);
        var watch = new PurchaseWatch(store, id => id != Muramana);

        // The start: two potions and a Long Sword, and Poro-Snax, which nobody buys. Then a Pickaxe, then both go into
        // the Black Cleaver. A potion is drunk and another bought. Manamune turns into Muramana, which isn't a purchase.
        watch.See(At(12, Player("Me", Item(LongSword, 0), Item(Potion, 1, 2), Item(PoroSnax, 6, 2, price: 0)), Player("Them", Item(Manamune, 0))));
        watch.See(At(14, Player("Me", Item(LongSword, 0), Item(Potion, 1, 2), Item(PoroSnax, 6, 3, price: 0)), Player("Them", Item(Manamune, 0))));
        watch.See(At(40, Player("Me", Item(LongSword, 0), Item(Pickaxe, 2), Item(Potion, 1, 1)), Player("Them", Item(Manamune, 0))));
        watch.See(At(42, Player("Me", Item(BlackCleaver, 0), Item(Potion, 1, 2)), Player("Them", Item(Muramana, 0))));
        watch.See(new GameSnapshot { Phase = "WaitingForStats", GameId = GameId });

        var match = Match(("Me", "EUW"), ("them", "euw"), ("Nobody", "EUW"));
        Assert.Equal(2, store.FillInto(GameId, match));

        Assert.Equal(Bought([LongSword, 12], [Potion, 12], [Potion, 12], [Pickaxe, 40], [BlackCleaver, 42], [Potion, 42]), match.Participants[0].Purchases);
        Assert.Equal(Bought([Manamune, 12]), match.Participants[1].Purchases);
        Assert.Null(match.Participants[2].Purchases);

        // Used once: the game's purchases go with it.
        Assert.False(store.Has(GameId));
    }

    [Fact]
    public void Keeps_nothing_for_a_game_joined_late_read_with_a_gap_or_made_up()
    {
        using var directory = new TempDirectory();
        var store = new PurchaseStore(directory.Path);
        var watch = new PurchaseWatch(store);

        watch.See(At(300, Player("Me", Item(LongSword, 0))));
        watch.See(new GameSnapshot { Phase = "EndOfGame", GameId = GameId });
        Assert.False(store.Has(GameId));

        watch.See(At(10, Player("Me", Item(LongSword, 0))));
        watch.See(At(400, Player("Me", Item(BlackCleaver, 0))));
        watch.See(new GameSnapshot { Phase = "EndOfGame", GameId = GameId });
        Assert.False(store.Has(GameId));

        watch.See(At(10, Player("Me", Item(LongSword, 0))) with { MadeUp = true });
        watch.See(new GameSnapshot { Phase = "EndOfGame", GameId = GameId, MadeUp = true });
        Assert.False(store.Has(GameId));
    }

    [Fact]
    public void A_read_without_someones_items_doesnt_buy_them_again()
    {
        using var directory = new TempDirectory();
        var store = new PurchaseStore(directory.Path);
        var watch = new PurchaseWatch(store);

        watch.See(At(10, Player("Me", Item(LongSword, 0), Item(Potion, 1))));
        watch.See(At(12, Player("Me")));
        watch.See(At(14, Player("Me", Item(LongSword, 0), Item(Potion, 1))));
        watch.See(new GameSnapshot { Phase = "EndOfGame", GameId = GameId });

        var match = Match(("Me", "EUW"));
        store.FillInto(GameId, match);
        Assert.Equal(Bought([LongSword, 10], [Potion, 10]), match.Participants[0].Purchases);
    }

    [Fact]
    public void Purchases_are_kept_on_disk_until_the_game_is_sent()
    {
        using var directory = new TempDirectory();
        var watch = new PurchaseWatch(new PurchaseStore(directory.Path));

        watch.See(At(10, Player("Me", Item(LongSword, 0))));
        watch.See(new GameSnapshot { Phase = "EndOfGame", GameId = GameId });

        Assert.True(new PurchaseStore(directory.Path).Has(GameId));
    }

    // One challenge as the client lists it after a game.
    private static string Challenge(long id, double before, double now) =>
        $$"""{"id": {{id}}, "name": "x", "previousValue": {{before}}, "currentValue": {{now}}, "gameModes": ["ARAM", "KIWI"]}""";

    private static JsonElement Answer(params string[] challenges) => JsonDocument.Parse($"[{string.Join(",", challenges)}]").RootElement.Clone();

    [Fact]
    public void Reads_a_games_snowballs_and_skillshots_from_how_far_it_moved_the_challenges()
    {
        // The first recorded game's player: 19 kills and 36 assists, 3 snowballs, 25 skillshots hit and 30 dodged.
        var answer = Answer(Challenge(101107, 40302, 40357), Challenge(101203, 9074, 9077), Challenge(101201, 38913, 38938), Challenge(101202, 80117, 80147), Challenge(401102, 1000, 2215));

        Assert.Equal(new Dictionary<string, long> { ["snowballs_hit"] = 3, ["skillshots_hit"] = 25, ["skillshots_dodged"] = 30, ["kills_near_enemy_turret"] = 0 }, ClientChallenges.Numbers(answer, 19, 36));
    }

    [Fact]
    public void Numbers_that_cant_be_this_games_are_left_out()
    {
        // Takedowns that aren't the game's kills and assists: the answer is about another game, or not all of one.
        Assert.Null(ClientChallenges.Numbers(Answer(Challenge(101107, 0, 40), Challenge(101203, 0, 5)), 19, 36));
        // Nothing moved at all.
        Assert.Null(ClientChallenges.Numbers(Answer(), 0, 0));
        // A number no game can have.
        Assert.Null(ClientChallenges.Numbers(Answer(Challenge(101107, 0, 55), Challenge(101203, 0, 90000)), 19, 36));
        // The client's other shape, a map by id, reads the same.
        var map = JsonDocument.Parse("""{"101107": {"id": 101107, "previousValue": 1, "currentValue": 3}, "101203": {"id": 101203, "previousValue": 7, "currentValue": 11}}""").RootElement;
        Assert.Equal(4, ClientChallenges.Numbers(map, 1, 1)!["snowballs_hit"]);
    }

    [Fact]
    public async Task Waits_for_the_players_own_and_then_asks_for_the_others()
    {
        var asked = new List<string>();
        var calls = 0;

        Task<JsonElement?> Read(string path, CancellationToken _)
        {
            asked.Add(path);

            if (path.Contains("my-updated", StringComparison.Ordinal))
            {
                // It comes on the third try, as it does a few seconds after a game.
                return Task.FromResult<JsonElement?>(++calls < 3 ? null : Answer(Challenge(101107, 0, 2)));
            }

            return Task.FromResult<JsonElement?>(path.EndsWith("/them", StringComparison.Ordinal) ? Answer(Challenge(101107, 0, 4)) : null);
        }

        var answers = await ClientChallenges.FetchAsync(Read, GameId, "me", ["me", "them", "other"], TimeSpan.FromSeconds(20), default, (_, _) => Task.CompletedTask);

        Assert.Equal(new[] { "me", "them" }, answers.Keys.Order());
        Assert.Equal(5, asked.Count);

        // An older game: one try, and nobody else is asked.
        asked.Clear();
        calls = -100;
        Assert.Empty(await ClientChallenges.FetchAsync(Read, GameId, "me", ["me", "them"], TimeSpan.Zero, default, (_, _) => Task.CompletedTask));
        Assert.Single(asked);
    }

    [Fact]
    public void Adds_the_numbers_to_a_players_stats()
    {
        var match = Match(("Me", "EUW"), ("Them", "EUW"));
        match.Participants[0].Stats = new() { ["penta_kills"] = 1 };
        var answers = new Dictionary<string, JsonElement>
        {
            ["Me-puuid"] = Answer(Challenge(101107, 0, 3), Challenge(101203, 0, 6)),
            ["Them-puuid"] = Answer(Challenge(101107, 0, 99)),
        };

        Assert.Equal(1, ClientChallenges.Apply(match, answers));
        Assert.Equal(1, match.Participants[0].Stats!["penta_kills"]);
        Assert.Equal(6, match.Participants[0].Stats!["snowballs_hit"]);
        Assert.Null(match.Participants[1].Stats);
    }

    private static MatchSubmission Match(params (string Name, string Tag)[] players) => new()
    {
        MatchId = $"EUW1_{GameId}",
        QueueId = Queues.Mayhem,
        GameStart = 1797628156419,
        GameDuration = 1200,
        Participants = [.. players.Select(p => new ParticipantSubmission { Puuid = $"{p.Name}-puuid", GameName = p.Name, TagLine = p.Tag, Kills = 1, Assists = 2 })],
    };
}
