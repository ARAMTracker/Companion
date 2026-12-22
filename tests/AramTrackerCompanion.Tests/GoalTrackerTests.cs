using AramTrackerCompanion.Api;
using AramTrackerCompanion.Game;
using AramTrackerCompanion.Insights;

namespace AramTrackerCompanion.Tests;

public class GoalTrackerTests
{
    private static readonly ChampionInfo Leona = new(89, "Leona", "Leona", ["Tank", "Support"], 4, 8, 3, 125);
    private static readonly ChampionInfo Jinx = new(222, "Jinx", "Jinx", ["Marksman"], 9, 2, 4, 525);

    private static QuestInfo Quest(string name, string mode, int target, int progress, string? tag = null, string? metric = null, List<GoalCondition>? conditions = null) =>
        new(1, "daily", name, name, "easy", target, progress, false, 20, tag, true, mode, metric, conditions ?? []);

    private static ProgressResponse Progress(params QuestInfo[] quests) =>
        new(450, new ProgressQuests([.. quests], [], null, null), [], new LevelInfo(10, 0, 100), null, null);

    private static LivePlayer Me(int kills = 0, int deaths = 0, int assists = 0, int cs = 0) =>
        new("Me", "EUW", "Leona", "Leona", 0, "ORDER", 9, kills, deaths, assists, cs, [], false, 0, true);

    [Fact]
    public void A_pick_moves_its_class_goals_first_and_never_another_class()
    {
        var progress = Progress(Quest("Show up", "games", 3, 1), Quest("Frontline", "games", 2, 0, "Tank"), Quest("Sharpshooter", "games", 2, 0, "Marksman"));

        Assert.Equal(["Frontline", "Show up"], GoalTracker.MovedBy(progress, Leona).Select(g => g.Name));
        Assert.Equal(["Sharpshooter", "Show up"], GoalTracker.MovedBy(progress, Jinx).Select(g => g.Name));
    }

    [Fact]
    public void A_total_on_a_live_number_adds_the_game_in_progress()
    {
        var progress = Progress(Quest("Helping hand", "total", 60, 40, metric: "assists"), Quest("Heal up", "total", 20000, 5000, metric: "total_heal"));

        var live = Assert.Single(GoalTracker.Live(progress, Leona, Me(assists: 12)));

        Assert.Equal("Helping hand", live.Name);
        Assert.Equal(52, live.Have);
        Assert.Equal("+12 this game", live.Note);
    }

    [Fact]
    public void A_one_game_goal_shows_the_number_this_game_still_needs()
    {
        var win = new GoalCondition("win", "==", 1);
        var progress = Progress(
            Quest("Rampage", "games", 1, 0, conditions: [new("kills", ">=", 10), win]),
            Quest("Careful", "games", 1, 0, conditions: [new("assists", ">=", 20), new("deaths", "<=", 3)]));

        var live = Assert.Single(GoalTracker.Live(progress, Leona, Me(kills: 6, deaths: 5, assists: 14)));

        Assert.Equal("Rampage", live.Name);
        Assert.Equal((6, 10), (live.Have, live.Need));
        Assert.Equal("and win", live.Note);
    }

    [Fact]
    public void Kill_participation_is_followed_as_a_percent_of_the_team_kills()
    {
        var progress = Progress(Quest("Everywhere at once", "games", 1, 0, conditions: [new("win", "==", 1), new("kill_participation", ">=", 0.7)]));

        var live = Assert.Single(GoalTracker.Live(progress, Leona, Me(kills: 3, assists: 9), teamKills: 20));

        Assert.Equal((60, 70), (live.Have, live.Need));
        Assert.Equal("%", live.Unit);
        Assert.DoesNotContain(GoalTracker.Live(progress, Leona, Me(kills: 3, assists: 9)), g => g.Have > 0);
    }

    [Fact]
    public void One_game_achievements_within_reach_are_followed_like_quests_and_one_that_cant_happen_goes()
    {
        var within = GoalTracker.Achievements(new LiveAchievementsResponse(2400,
        [
            new LiveAchievement("Guardian Angel", "Silver", "Get 30 assists in a game", null, null, [new GoalCondition("assists", ">=", 30)]),
            new LiveAchievement("Untouchable", "Gold", "Win with 10 kills and no deaths", null, null,
                [new GoalCondition("kills", ">=", 10), new GoalCondition("deaths", "<=", 0), new GoalCondition("win", ">=", 1)]),
        ]));

        var clean = GoalTracker.Live(null, Leona, Me(kills: 4, assists: 18), achievements: within);
        Assert.Equal([("Guardian Angel Silver", 18.0, 30.0, "in this game"), ("Untouchable Gold", 4.0, 10.0, "and win")], clean.Select(g => (g.Name, g.Have, g.Need, g.Note)));
        Assert.All(clean, g => Assert.Equal("achievement", g.Kind));

        // One death and there's no deathless game left to follow.
        Assert.Equal(["Guardian Angel Silver"], GoalTracker.Live(null, Leona, Me(kills: 4, deaths: 1, assists: 18), achievements: within).Select(g => g.Name));
    }
}
