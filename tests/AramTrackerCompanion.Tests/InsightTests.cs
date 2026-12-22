using System.Text;
using System.Text.Json;
using AramTrackerCompanion.App;
using AramTrackerCompanion.Game;
using AramTrackerCompanion.Insights;
using AramTrackerCompanion.Lcu;

namespace AramTrackerCompanion.Tests;

public class InsightTests
{
    private static readonly Dictionary<int, ChampionInfo> Champions = new()
    {
        [81] = new(81, "Ezreal", "Ezreal", ["Marksman", "Mage"], 7, 2, 6, 550),
        [89] = new(89, "Leona", "Leona", ["Tank", "Support"], 4, 8, 3, 125),
        [99] = new(99, "Lux", "Lux", ["Mage", "Support"], 2, 4, 9, 550),
        [157] = new(157, "Yasuo", "Yasuo", ["Fighter", "Assassin"], 8, 4, 4, 175),
        [238] = new(238, "Zed", "Zed", ["Assassin"], 9, 2, 1, 125),
        [51] = new(51, "Caitlyn", "Caitlyn", ["Marksman"], 8, 2, 2, 650),
        [222] = new(222, "Jinx", "Jinx", ["Marksman"], 9, 2, 4, 525),
        [63] = new(63, "Brand", "Brand", ["Mage"], 2, 2, 9, 550),
    };

    private static ChampSelectInfo Session(int mine, int[] bench, int[] teammates, int? rerolls = 0, int[]? tradeable = null) => new(
        LocalCellId: 0,
        MyTeam: [new ChampSelectMember(0, "me", "Me", "EUW", mine, 0, IsMe: true), .. teammates.Select((id, i) => new ChampSelectMember(i + 1, $"p{i}", null, null, id, 0, IsMe: false))],
        Bench: bench,
        BenchEnabled: true,
        RerollsRemaining: rerolls,
        TimerPhase: "FINALIZATION",
        TimerEndsAt: 0,
        Trades: [.. (tradeable ?? []).Select(cell => new ChampSelectTrade(cell, cell, "AVAILABLE"))]);

    [Fact]
    public void A_team_without_a_frontline_has_the_tank_on_the_bench_pointed_out_never_ordered()
    {
        var result = SuggestionEngine.Suggest(new SuggestionInput
        {
            Session = Session(81, bench: [89, 222], teammates: [99, 157, 238, 51]),
            Champions = Champions,
            ModeLabel = "Mayhem",
        });

        Assert.Equal(AdviceKind.Swap, result.Advice.Kind);
        Assert.Equal(89, result.Advice.ChampionId);
        // What's there and how it compares, never what to do.
        Assert.Equal("Leona is on the bench", result.Advice.Headline);
        Assert.Contains(result.Candidates.Single(c => c.ChampionId == 89).Reasons, r => r.Text == "Your team's only frontline" && r.Tone > 0);
        Assert.Contains("No frontline yet", result.Team.Notes);
    }

    [Fact]
    public void Champions_offered_to_pick_from_are_compared_and_the_choice_stays_the_players()
    {
        // Mayhem: no champion yet, Leona and Jinx offered, and no frontline on the team.
        var result = SuggestionEngine.Suggest(new SuggestionInput
        {
            Session = Session(0, bench: [], teammates: [99, 157, 238, 51]),
            Champions = Champions,
            ModeLabel = "Mayhem",
            Offered = [222, 89],
        });

        Assert.Equal([CandidateSource.Offer, CandidateSource.Offer], result.Candidates.Where(c => c.ChampionId is 89 or 222).Select(c => c.Source));
        Assert.Equal(AdviceKind.Choose, result.Advice.Kind);
        Assert.Equal("Jinx or Leona", result.Advice.Headline);
        Assert.Equal(89, result.Advice.ChampionId);
        Assert.StartsWith("Leona is expected to do better on this team.", result.Advice.Detail);

        // Once the player has a champion, what was offered doesn't come into it.
        var picked = SuggestionEngine.Suggest(new SuggestionInput
        {
            Session = Session(89, bench: [], teammates: [99, 157, 238, 51]),
            Champions = Champions,
            ModeLabel = "Mayhem",
            Offered = [222, 89],
        });

        Assert.DoesNotContain(picked.Candidates, c => c.Source == CandidateSource.Offer);
    }

    [Fact]
    public void A_tank_is_not_judged_by_the_teams_damage_mix()
    {
        var reasons = SuggestionEngine.Fit(Champions[89], [Champions[157], Champions[238], Champions[51]]).Select(r => r.Reason.Text).ToList();

        Assert.Contains("Your team's only frontline", reasons);
        Assert.DoesNotContain(reasons, r => r.Contains("damage", StringComparison.Ordinal));
    }

    [Fact]
    public void Few_games_count_for_little_and_say_so()
    {
        var small = SuggestionEngine.PopulationDelta(new PlayRecord(10, 9));
        var large = SuggestionEngine.PopulationDelta(new PlayRecord(2000, 1100));

        Assert.True(small < 2.0, $"9 of 10 counted for {small}");
        Assert.True(large > small, "2,000 games at 55% should count for more than 10 at 90%");

        var result = SuggestionEngine.Suggest(new SuggestionInput
        {
            Session = Session(81, bench: [222], teammates: [89, 99, 157, 238]),
            Champions = Champions,
            ModeLabel = "Mayhem",
            Population = new Dictionary<int, PlayRecord> { [222] = new(10, 9) },
        });

        Assert.Contains(result.Candidates.Single(c => c.ChampionId == 222).Reasons, r => r.Text == "Won 9 of 10 in Mayhem");
    }

    [Fact]
    public void Nothing_better_on_the_bench_says_the_champion_does_best()
    {
        var result = SuggestionEngine.Suggest(new SuggestionInput
        {
            Session = Session(89, bench: [238], teammates: [99, 157, 51, 63]),
            Champions = Champions,
            Population = new Dictionary<int, PlayRecord> { [89] = new(800, 440), [238] = new(800, 380) },
        });

        Assert.Equal(AdviceKind.Keep, result.Advice.Kind);
        Assert.Equal("Leona does best here", result.Advice.Headline);
    }

    [Fact]
    public void A_bench_champion_outside_the_pool_is_never_advised()
    {
        var result = SuggestionEngine.Suggest(new SuggestionInput
        {
            Session = Session(81, bench: [89], teammates: [99, 157, 238, 51]),
            Champions = Champions,
            Pickable = new HashSet<int> { 81, 222 },
        });

        Assert.NotEqual(AdviceKind.Swap, result.Advice.Kind);
        Assert.False(result.Candidates.Single(c => c.ChampionId == 89).Available);
    }

    [Fact]
    public void No_headline_or_line_under_it_tells_the_player_what_to_do()
    {
        string[] orders = ["Take", "Keep", "Reroll", "Ask", "Swap", "Pick", "Trade", "Lock", "Go", "Play"];
        var weakZed = new Dictionary<int, PlayRecord> { [238] = new(3000, 1200), [222] = new(3000, 1650), [63] = new(3000, 1650), [99] = new(3000, 1650) };
        var trade = new Dictionary<int, PlayRecord> { [81] = new(1000, 400), [99] = new(1000, 620) };

        SuggestionInput[] games =
        [
            new() { Session = Session(81, bench: [89, 222], teammates: [99, 157, 238, 51]), Champions = Champions },
            new() { Session = Session(89, bench: [238], teammates: [99, 157, 51, 63]), Champions = Champions, Population = new Dictionary<int, PlayRecord> { [89] = new(800, 440), [238] = new(800, 380) } },
            new() { Session = Session(238, bench: [], teammates: [89, 157, 51, 81], rerolls: 1), Champions = Champions, Population = weakZed, Pool = new HashSet<int> { 238, 222, 63, 99 } },
            new() { Session = Session(81, bench: [], teammates: [99, 157, 238, 51], tradeable: [1]), Champions = Champions, Population = trade },
        ];

        var kinds = new HashSet<AdviceKind>();

        foreach (var game in games)
        {
            var advice = SuggestionEngine.Suggest(game).Advice;
            kinds.Add(advice.Kind);

            Assert.DoesNotContain(orders, order => advice.Headline.StartsWith(order + " ", StringComparison.Ordinal));
            Assert.DoesNotContain(orders, order => advice.Detail.StartsWith(order + " ", StringComparison.Ordinal));
        }

        Assert.Equal([AdviceKind.Swap, AdviceKind.Keep, AdviceKind.Reroll, AdviceKind.Trade], kinds);
    }

    [Fact]
    public void The_bench_wins_over_a_trade_unless_the_trade_is_clearly_better()
    {
        var population = new Dictionary<int, PlayRecord> { [89] = new(1000, 520), [99] = new(1000, 530) };

        var result = SuggestionEngine.Suggest(new SuggestionInput
        {
            Session = Session(81, bench: [89], teammates: [99, 157, 238, 51], tradeable: [1]),
            Champions = Champions,
            Population = population,
        });

        Assert.Equal(AdviceKind.Swap, result.Advice.Kind);
    }

    [Fact]
    public void A_weak_champion_with_a_reroll_left_is_shown_to_trail_the_pool()
    {
        var population = new Dictionary<int, PlayRecord>
        {
            [238] = new(3000, 1200),
            [222] = new(3000, 1650),
            [63] = new(3000, 1650),
            [99] = new(3000, 1650),
        };

        var result = SuggestionEngine.Suggest(new SuggestionInput
        {
            Session = Session(238, bench: [], teammates: [89, 157, 51, 81], rerolls: 1),
            Champions = Champions,
            Population = population,
            Pool = new HashSet<int> { 238, 222, 63, 99 },
        });

        Assert.Equal(AdviceKind.Reroll, result.Advice.Kind);
        Assert.Equal("Your pool beats Zed here", result.Advice.Headline);
    }

    [Fact]
    public void An_open_quest_about_a_class_points_at_the_champions_that_count()
    {
        var result = SuggestionEngine.Suggest(new SuggestionInput
        {
            Session = Session(81, bench: [63, 222], teammates: [89, 99, 157, 238]),
            Champions = Champions,
            Goals = [new Goal("Spellslinger", "Mage")],
        });

        Assert.Contains(result.Candidates.Single(c => c.ChampionId == 63).Reasons, r => r.Text == "Counts for Spellslinger" && r.Tone > 0);
        Assert.DoesNotContain(result.Candidates.Single(c => c.ChampionId == 222).Reasons, r => r.Text.StartsWith("Counts for", StringComparison.Ordinal));
    }

    [Fact]
    public void A_class_weekend_tips_a_close_call_more_than_a_quest_does()
    {
        AdviceKind With(params Goal[] goals) => SuggestionEngine.Suggest(new SuggestionInput
        {
            Session = Session(222, bench: [63], teammates: [89, 99]),
            Champions = Champions,
            Goals = goals,
            Expected = new Dictionary<int, int> { [222] = 60, [63] = 62, [89] = 40, [99] = 40 },
        }).Advice.Kind;

        Assert.Equal(AdviceKind.Swap, With(new Goal("Mage Weekend", "Mage", SuggestionEngine.EventWeight)));
        Assert.NotEqual(AdviceKind.Swap, With(new Goal("Marksman Weekend", "Marksman", SuggestionEngine.EventWeight)));
    }

    [Fact]
    public void Reads_the_lobby_and_who_the_player_is_in_it()
    {
        using var document = JsonDocument.Parse("""{"partyId":"x","members":[{"puuid":"me","summonerIconId":12,"summonerName":""},{"puuid":"friend","summonerIconId":34,"gameName":"Poro Rider","tagLine":"EUW"},{"summonerIconId":1}]}""");
        var lobby = GameReaders.ReadLobby(document.RootElement, "me");

        Assert.Equal([new LobbyMember("me", null, null, 12, true), new LobbyMember("friend", "Poro Rider", "EUW", 34, false)], lobby);
        Assert.Empty(GameReaders.ReadLobby(null, "me"));
    }

    [Fact]
    public void A_champion_without_a_win_grows_the_collection_of_a_player_who_has_one()
    {
        var personal = new Dictionary<int, PlayRecord> { [81] = new(40, 22), [222] = new(3, 0) };

        var result = SuggestionEngine.Suggest(new SuggestionInput
        {
            Session = Session(81, bench: [222, 63], teammates: [89, 99, 157, 238]),
            Champions = Champions,
            Personal = personal,
        });

        Assert.Contains(result.Candidates.Single(c => c.ChampionId == 222).Reasons, r => r.Text == "A win adds it to your collection");
        Assert.Contains(result.Candidates.Single(c => c.ChampionId == 63).Reasons, r => r.Text == "A win adds it to your collection");
        Assert.DoesNotContain(result.Candidates.Single(c => c.ChampionId == 81).Reasons, r => r.Text == "A win adds it to your collection");
    }

    [Fact]
    public void The_build_style_follows_what_the_team_lacks()
    {
        List<(string, double)> styles = [("ad", 55), ("tank", 30), ("ap", 15)];

        Assert.Equal(("tank", "You're the only frontline"), SuggestionEngine.Style(styles, [Champions[99], Champions[51], Champions[222]]));
        Assert.Equal(("ap", "Your team has no magic damage"), SuggestionEngine.Style(styles, [Champions[89], Champions[51], Champions[222], Champions[238]]));
        Assert.Null(SuggestionEngine.Style(styles, [Champions[89], Champions[99], Champions[51]]));
        Assert.Null(SuggestionEngine.Style([("ad", 95), ("ap", 5)], [Champions[89], Champions[51], Champions[222]]));
    }

    [Fact]
    public void With_the_websites_points_the_pick_that_scores_most_wins_and_a_small_difference_is_kept()
    {
        var session = Session(81, bench: [222, 63], teammates: [89, 99]);

        var clear = SuggestionEngine.Suggest(new SuggestionInput { Session = session, Champions = Champions, Expected = new Dictionary<int, int> { [81] = 50, [222] = 66, [63] = 52, [89] = 40, [99] = 40 } });
        Assert.Equal((AdviceKind.Swap, 222), (clear.Advice.Kind, clear.Advice.ChampionId));

        var close = SuggestionEngine.Suggest(new SuggestionInput { Session = session, Champions = Champions, Expected = new Dictionary<int, int> { [81] = 60, [222] = 62, [63] = 50, [89] = 40, [99] = 40 } });
        Assert.Equal(AdviceKind.Keep, close.Advice.Kind);
    }

    [Fact]
    public void A_counted_game_is_told_in_three_lines_at_most()
    {
        var earned = new AramTrackerCompanion.Api.GameEarnedResponse(
            "EUW1_1", true, 780,
            Achievements: [new("Double Kill Collector", "Silver", null, null)],
            Quests: [new("Into the fray", "weekly"), new("Jack of all trades", "daily")],
            Missions: [new("Wreckage", "Augment Week", true), new("Chaos reigns", "Augment Week", true), new("Soak it up", "The Wall", false)]);

        Assert.Equal("Double Kill Collector Silver\nAugment Week finished\n3 quests and missions done", AramTrackerCompanion.Ui.TrayApplication.GameNews(earned));
    }

    [Fact]
    public void Mastery_stands_in_when_the_website_has_no_games()
    {
        Assert.Equal(1.0, SuggestionEngine.Comfort(null, 186_000));
        Assert.Equal(0, SuggestionEngine.Comfort(null, 2_000));
        Assert.True(SuggestionEngine.Comfort(new PlayRecord(12, 7), null) > SuggestionEngine.Comfort(new PlayRecord(3, 2), null));
    }

    [Fact]
    public void Reads_champion_select_and_never_names_a_hidden_player()
    {
        var session = JsonDocument.Parse("""
            {
              "localPlayerCellId": 2,
              "benchEnabled": true,
              "allowRerolling": true,
              "rerollsRemaining": 1,
              "benchChampions": [{"championId": 89, "isPriority": false}, {"championId": 222}],
              "myTeam": [
                {"cellId": 2, "puuid": "me", "gameName": "Me", "tagLine": "EUW", "championId": 81, "selectedSkinId": 81005, "nameVisibilityType": "VISIBLE"},
                {"cellId": 3, "puuid": "them", "gameName": "", "tagLine": "", "championId": 99, "selectedSkinId": 99000, "nameVisibilityType": "HIDDEN"}
              ],
              "trades": [{"id": 7, "cellId": 3, "state": "AVAILABLE"}],
              "timer": {"phase": "FINALIZATION", "adjustedTimeLeftInPhase": 30000, "internalNowInEpoch": 1000000}
            }
            """).RootElement;

        var info = GameReaders.ReadChampSelect(session)!;

        Assert.Equal(81, info.Me!.ChampionId);
        Assert.Equal(5, info.Me.SkinId % 1000);
        Assert.Equal([89, 222], info.Bench);
        Assert.Equal(1, info.RerollsRemaining);
        Assert.Equal(1_030_000, info.TimerEndsAt);
        Assert.True(info.CanTradeWith(3));
        Assert.True(info.MyTeam.Single(m => m.CellId == 3).NameHidden);
        Assert.Null(info.MyTeam.Single(m => m.CellId == 3).GameName);
    }

    [Fact]
    public void Reads_the_game_in_progress_and_finds_the_player()
    {
        var data = JsonDocument.Parse("""
            {
              "activePlayer": {"riotId": "Me#EUW", "currentGold": 1234.5},
              "allPlayers": [
                {"riotId": "Me#EUW", "riotIdGameName": "Me", "riotIdTagLine": "EUW", "championName": "Wukong", "rawChampionName": "game_character_displayname_MonkeyKing",
                 "skinID": 3, "team": "ORDER", "level": 9, "isDead": false, "respawnTimer": 0, "scores": {"kills": 4, "deaths": 1, "assists": 7, "creepScore": 30},
                 "items": [{"itemID": 3078, "displayName": "Trinity Force", "slot": 1}, {"itemID": 3047, "displayName": "Plated Steelcaps", "slot": 0}]},
                {"riotId": "Them#KR1", "championName": "Lux", "rawChampionName": "game_character_displayname_Lux", "team": "CHAOS", "scores": {}}
              ],
              "gameData": {"gameMode": "KIWI", "gameTime": 512.4}
            }
            """).RootElement;

        var live = GameReaders.ReadLiveGame(data, null)!;

        Assert.Equal(512.4, live.GameTime);
        Assert.Equal(1234.5, live.MyGold);
        Assert.Equal("MonkeyKing", live.Me!.ChampionAlias);
        Assert.Equal([3047, 3078], live.Me.Items.Select(i => i.Id));
        Assert.Equal("KR1", live.Players.Single(p => !p.IsMe).TagLine);
    }

    [Fact]
    public void Reads_any_event_from_the_clients_socket()
    {
        var frame = Encoding.UTF8.GetBytes("""[8,"OnJsonApiEvent_lol-champ-select_v1_session",{"data":{"localPlayerCellId":1},"eventType":"Update","uri":"/lol-champ-select/v1/session"}]""");

        var e = LeagueClientService.ReadEvent(frame)!;

        Assert.Equal("OnJsonApiEvent_lol-champ-select_v1_session", e.Name);
        Assert.Equal("Update", e.EventType);
        Assert.Equal(1, e.Data.GetProperty("localPlayerCellId").GetInt32());
    }

    [Fact]
    public void Reads_a_finished_game_and_says_what_stood_out()
    {
        var game = GameReaders.ReadPostGame(Fixtures.MayhemGame(), "00000000-0000-4000-8000-000000000001")!;
        var players = game.Players.Select(p => new PlayerLine(p.GameName, p.TeamId, new ChampRef(p.ChampionId, "", ""), p.Win, p.Kills, p.Deaths, p.Assists, p.Damage, p.DamageTaken, p.Healing, p.Gold, p.Level, p.Items, p.IsMe)).ToList();

        Assert.Equal(10, game.Players.Count);
        Assert.NotNull(game.Me);
        Assert.NotEmpty(game.Me!.Augments);

        var lines = AppStateBuilder.Highlights(players, players.Single(p => p.IsMe));

        Assert.Contains(lines, line => line.EndsWith("of your team's damage", StringComparison.Ordinal));
    }

    [Fact]
    public void The_enemy_team_is_told_apart_by_its_champions_for_situational_items()
    {
        Assert.Equal(["magic"], AppStateBuilder.Facing([99, 63, 99, 51], Champions));
        Assert.Equal(["physical", "tanky"], AppStateBuilder.Facing([157, 238, 51, 89, 89], Champions));
        Assert.Equal(["tanky"], AppStateBuilder.Facing([89, 89, 99, 0], Champions));
        Assert.Empty(AppStateBuilder.Facing([99, 157, 0], Champions));
    }
}
