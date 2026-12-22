using System.Buffers.Binary;
using System.Text;
using System.Text.Json.Nodes;
using AramTrackerCompanion.Api;
using AramTrackerCompanion.Discord;
using AramTrackerCompanion.Game;

namespace AramTrackerCompanion.Tests;

public class DiscordTests
{
    private static readonly NowResponse Now = new(
        2400,
        new SeasonInfo("December", null),
        new NowPlayer("Demo Player", "Demo Player", 6012, null, 30, 0, 100, null, null, "https://aramtracker.com/summoner/euw/Demo-DEMO"),
        new NowMonth(1148, 23, 13, 2, 4, 214, null, null, 57.5, new EveningStart(3, 183, 9)),
        null,
        null);

    private static (string Alias, string Name)? Champion(int id) => id == 89 ? ("Leona", "Leona") : null;

    private static GameSnapshot Connected(string phase, int queueId = Queues.Mayhem) =>
        GameSnapshot.Offline with { Status = LeagueStatus.Connected, Phase = phase, QueueId = queueId };

    [Fact]
    public void A_frame_is_its_kind_and_length_little_endian_then_the_json()
    {
        var frame = DiscordStatus.Encode(1, new JsonObject { ["cmd"] = "SET_ACTIVITY" });

        Assert.Equal(1, BinaryPrimitives.ReadInt32LittleEndian(frame));
        Assert.Equal(frame.Length - 8, BinaryPrimitives.ReadInt32LittleEndian(frame.AsSpan(4)));
        Assert.Equal("{\"cmd\":\"SET_ACTIVITY\"}", Encoding.UTF8.GetString(frame, 8, frame.Length - 8));
    }

    [Fact]
    public void In_a_game_it_shows_the_champion_the_mode_the_place_and_the_clock()
    {
        var started = DateTimeOffset.UtcNow.AddMinutes(-7);
        var game = Connected("InProgress") with { GameId = 1, GamePlayers = [new GamePlayer("me", 100, 89, 0, "Demo Player", "DEMO", true)] };

        var activity = DiscordPresence.For(game, Queues.Mayhem, Now, Champion, "16.24.1", started)!;

        Assert.Equal("Leona in ARAM Mayhem", activity.Details);
        Assert.Equal("#4 in December", activity.State);
        Assert.Equal(started, activity.Since);
        Assert.Equal("https://ddragon.leagueoflegends.com/cdn/16.24.1/img/champion/Leona.png", activity.LargeImage);
        Assert.Equal(Now.Player!.Url, activity.ButtonUrl);

        var command = DiscordStatus.Command(activity, 42);
        Assert.Equal("SET_ACTIVITY", command["cmd"]!.GetValue<string>());
        Assert.Equal(started.ToUnixTimeMilliseconds(), command["args"]!["activity"]!["timestamps"]!["start"]!.GetValue<long>());
        Assert.Equal("ARAM Tracker profile", command["args"]!["activity"]!["buttons"]![0]!["label"]!.GetValue<string>());
    }

    [Fact]
    public void Between_games_it_tells_the_evening_and_clears_when_there_is_nothing_to_say()
    {
        var lobby = DiscordPresence.For(Connected("Lobby"), Queues.Mayhem, Now, Champion, null, null)!;
        Assert.Equal("In an ARAM Mayhem lobby", lobby.Details);
        Assert.Equal("#4 in December", lobby.State);

        var between = DiscordPresence.For(Connected("None", 0) with { QueueId = null }, Queues.Mayhem, Now, Champion, null, null)!;
        Assert.Equal("ARAM Mayhem, +183 tonight in 3 games", between.Details);
        Assert.Equal("#4 in December", between.State);

        Assert.Null(DiscordPresence.For(Connected("None") with { QueueId = null }, Queues.Aram, null, Champion, null, null));
        Assert.Null(DiscordPresence.For(GameSnapshot.Offline, Queues.Aram, Now, Champion, null, null));
        Assert.Null(DiscordPresence.For(Connected("InProgress") with { MadeUp = true }, Queues.Mayhem, Now, Champion, null, null));

        // Cleared: the activity is null, which Discord takes as nothing to show.
        Assert.Null(DiscordStatus.Command(null, 42)["args"]!["activity"]);
    }

    private static GameSnapshot Playing() => Connected("InProgress") with
    {
        GameId = 1,
        GamePlayers = [new GamePlayer("me", 100, 89, 0, "Demo Player", "DEMO", true)],
        Live = new LiveGameInfo(420, "ARAM", [new LivePlayer("Demo Player", "DEMO", "Leona", "Leona", 0, "ORDER", 9, 4, 1, 7, 20, [], false, 0, true)], 1200),
    };

    [Fact]
    public void In_a_game_the_score_comes_before_the_place_and_the_party_after_it()
    {
        var activity = DiscordPresence.For(Playing(), Queues.Mayhem, Now, Champion, "16.24.1", null, party: 3, partyId: "party")!;

        Assert.Equal("4 / 1 / 7 · #4 in December", activity.State);
        Assert.Equal((3, 5, "party"), (activity.PartySize, activity.PartyMax, activity.PartyId));

        var party = DiscordStatus.Command(activity, 42)["args"]!["activity"]!["party"]!;
        Assert.Equal("party", party["id"]!.GetValue<string>());
        Assert.Equal([3, 5], party["size"]!.AsArray().Select(n => n!.GetValue<int>()));

        // Alone is no party, and Discord is told none.
        var alone = DiscordPresence.For(Playing(), Queues.Mayhem, Now, Champion, "16.24.1", null, party: 1, partyId: "party")!;
        Assert.Equal(0, alone.PartySize);
        Assert.Null(DiscordStatus.Command(alone, 42)["args"]!["activity"]!["party"]);
    }

    [Fact]
    public void In_champion_select_it_shows_the_champion_picked()
    {
        var pick = Connected("ChampSelect") with
        {
            ChampSelect = new ChampSelectInfo(0, [new ChampSelectMember(0, "me", "Demo Player", "DEMO", 89, 0, true)], [], true, null, "BAN_PICK", 0, []),
        };

        var activity = DiscordPresence.For(pick, Queues.Mayhem, Now, Champion, "16.24.1", null)!;

        Assert.Equal("Picking Leona in ARAM Mayhem", activity.Details);
        Assert.Equal("https://ddragon.leagueoflegends.com/cdn/16.24.1/img/champion/Leona.png", activity.LargeImage);
        Assert.Equal("#4 in December", activity.State);
    }

    // Each switch takes its part out, and with everything off there's still the mode, but nothing of the player's.
    [Fact]
    public void What_the_player_turns_off_isnt_shown()
    {
        var none = new DiscordShows(Champion: false, Score: false, Place: false, Evening: false, Party: false, Button: false);
        var game = DiscordPresence.For(Playing(), Queues.Mayhem, Now, Champion, "16.24.1", null, none, 3, "party")!;

        Assert.Equal("In an ARAM Mayhem game", game.Details);
        Assert.Null(game.State);
        Assert.Equal(DiscordPresence.Logo, game.LargeImage);
        Assert.Equal(0, game.PartySize);
        Assert.Null(game.ButtonUrl);

        var noPlace = DiscordPresence.For(Playing(), Queues.Mayhem, Now, Champion, "16.24.1", null, DiscordShows.All with { Place = false });
        Assert.Equal("4 / 1 / 7 · +183 tonight in 3 games", noPlace!.State);

        // Between games with neither the place nor the evening there's nothing to say, so the status clears.
        var between = Connected("None", 0) with { QueueId = null };
        Assert.Null(DiscordPresence.For(between, Queues.Mayhem, Now, Champion, null, null, DiscordShows.All with { Place = false, Evening = false }));
    }

    [Fact]
    public void Off_the_status_still_keeps_what_it_would_say_and_says_it_is_off()
    {
        using var status = new DiscordStatus("0");
        var activity = DiscordPresence.For(Playing(), Queues.Mayhem, Now, Champion, "16.24.1", null)!;
        var changes = 0;
        status.Changed += () => changes++;

        status.Show(false, activity);
        Assert.Equal(DiscordConnection.Off, status.Connection);
        Assert.Equal(activity, status.Preview);

        // On, without its loop started: waiting for Discord, and told once.
        status.Show(true, activity);
        Assert.Equal(DiscordConnection.Waiting, status.Connection);
        Assert.Equal(1, changes);
    }
}
