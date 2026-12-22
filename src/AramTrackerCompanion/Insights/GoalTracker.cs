using AramTrackerCompanion.Api;
using AramTrackerCompanion.Game;

namespace AramTrackerCompanion.Insights;

// One open quest or mission, whichever it is.
internal sealed record GoalItem(
    string Name,
    string? Description,
    string Kind,
    string? Set,
    string Mode,
    string? Metric,
    IReadOnlyList<GoalCondition> Conditions,
    int Target,
    int Progress,
    string? ChampionTag);

// A goal the game in progress moves, as far as the game's own numbers show it. Have and Need are in the goal's unit,
// which is "%" for a share like kill participation.
internal sealed record LiveGoal(string Name, string? Description, string Kind, double Have, double Need, string Note, string? Unit = null);

// Which of the player's open quests and missions a pick or a game moves. The game's live data has kills, deaths,
// assists, CS and the team's kills, so goals on those and on kill participation can be followed while it's played;
// the rest can only be named.
internal static class GoalTracker
{
    private const string AnyRole = "*";

    public static List<GoalItem> Open(ProgressResponse? progress)
    {
        if (progress is null)
        {
            return [];
        }

        var quests = (progress.Quests?.Daily ?? []).Concat(progress.Quests?.Weekly ?? [])
            .Where(q => !q.Completed && q.CountsHere)
            .Select(q => new GoalItem(q.Name, q.Description, "quest", null, q.Mode ?? "games", q.Metric, q.Conditions ?? [], q.Target, q.Progress, q.ChampionTag));

        var missions = (progress.Missions ?? []).SelectMany(set => (set.Missions ?? [])
            .Where(m => !m.Completed)
            .Select(m => new GoalItem(m.Name, m.Description, "mission", set.Name, m.Mode ?? "games", m.Metric, m.Conditions ?? [], m.Target, m.Progress, m.ChampionTag)));

        return [.. quests.Concat(missions)];
    }

    // The next level of each one-game achievement within reach, as a goal of one game: its name with the level.
    public static List<GoalItem> Achievements(LiveAchievementsResponse? achievements) =>
        [.. (achievements?.Achievements ?? []).Where(a => a.Conditions is { Count: > 0 }).Select(a =>
            new GoalItem(a.Level is { Length: > 0 } level ? $"{a.Name} {level}" : a.Name, a.Description, "achievement", null, "games", null, a.Conditions!, 1, 0, null))];

    // Whether a game on this champion can count for the goal at all.
    public static bool Fits(GoalItem goal, ChampionInfo? champion) =>
        goal.ChampionTag is null or "" or AnyRole
        || (champion is not null && champion.Tags.Contains(goal.ChampionTag, StringComparer.OrdinalIgnoreCase));

    // The goals a game on this champion can move: the ones about its class first, then the nearest to done.
    public static List<GoalItem> MovedBy(ProgressResponse? progress, ChampionInfo? champion, int take = 4) =>
        [.. Open(progress)
            .Where(goal => Fits(goal, champion))
            .OrderByDescending(goal => goal.ChampionTag is { Length: > 0 } tag && tag != AnyRole)
            .ThenBy(goal => goal.Target - goal.Progress)
            .Take(take)];

    // The goals the game in progress is moving, with how far, for the ones its live numbers can show.
    // Achievements are the one-game ones the website says the live data can follow, as goals of one game.
    public static List<LiveGoal> Live(ProgressResponse? progress, ChampionInfo? champion, LivePlayer? me, int teamKills = 0, int take = 3, IEnumerable<GoalItem>? achievements = null)
    {
        if (me is null)
        {
            return [];
        }

        var live = new List<LiveGoal>();

        foreach (var goal in Open(progress).Where(goal => Fits(goal, champion)).Concat(achievements ?? []))
        {
            if (goal.Mode == "total" && goal.Metric != KillParticipation && Read(goal.Metric, me, teamKills) is { } added)
            {
                live.Add(new LiveGoal(goal.Name, goal.Description, goal.Kind, Math.Min(goal.Target, goal.Progress + added), goal.Target, added > 0 ? $"+{added:0} this game" : "this game counts"));
                continue;
            }

            if (goal.Mode == "games" && OneGame(goal, me, teamKills) is { } inGame)
            {
                live.Add(inGame);
            }
        }

        return [.. live.OrderByDescending(goal => goal.Have / Math.Max(1, goal.Need)).Take(take)];
    }

    // A goal of games that each pass some conditions: the one number this game still has to reach, when the
    // conditions are all ones the live data has (or a win, which only the end tells). Null otherwise.
    private static LiveGoal? OneGame(GoalItem goal, LivePlayer me, int teamKills)
    {
        if (goal.Conditions.Count == 0)
        {
            return null;
        }

        GoalCondition? main = null;
        var needsWin = false;

        foreach (var condition in goal.Conditions)
        {
            if (condition.Metric == "win")
            {
                needsWin = condition.Value >= 1;
                continue;
            }

            if (Read(condition.Metric, me, teamKills) is not { } value)
            {
                return null;
            }

            var limit = condition.Value * Scale(condition.Metric);

            switch (condition.Operator)
            {
                case ">=" or ">":
                    main ??= condition;
                    break;
                case "<=" when value > limit:
                case "<" when value >= limit:
                    // Already past an upper limit, like dying too often: this game can't count.
                    return null;
            }
        }

        if (main is null)
        {
            return null;
        }

        var need = main.Value * Scale(main.Metric);
        var have = Read(main.Metric, me, teamKills) ?? 0;
        var games = goal.Target > 1 ? $" · game {goal.Progress + 1} of {goal.Target}" : "";
        var unit = main.Metric == KillParticipation ? "%" : null;

        return new LiveGoal(goal.Name, goal.Description, goal.Kind, Math.Min(have, need), need, (needsWin ? "and win" : "in this game") + games, unit);
    }

    private const string KillParticipation = "kill_participation";

    // Shares are stored as fractions and shown as percents.
    private static double Scale(string metric) => metric == KillParticipation ? 100 : 1;

    private static double? Read(string? metric, LivePlayer me, int teamKills) => metric switch
    {
        "kills" => me.Kills,
        "deaths" => me.Deaths,
        "assists" => me.Assists,
        "cs" => me.CreepScore,
        KillParticipation => teamKills > 0 ? Math.Round(100.0 * (me.Kills + me.Assists) / teamKills) : 0,
        _ => null,
    };
}
