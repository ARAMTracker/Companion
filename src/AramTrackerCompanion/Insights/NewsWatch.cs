using System.Globalization;
using AramTrackerCompanion.Api;

namespace AramTrackerCompanion.Insights;

// Url is the page it's about, such as a recap, which clicking the notification opens.
internal sealed record NewsNote(string Title, string Text, string? Url = null);

// Decides what's worth a notification between games: someone passing the owner on the month's board, or news from
// their inbox that a result screen doesn't show. It compares what it's handed with what it saw last, and says each
// thing once.
internal sealed class NewsWatch
{
    // Passing back and forth all evening is one story, not ten notifications.
    private static readonly TimeSpan PassedAgainAfter = TimeSpan.FromHours(2);

    // Quests, missions, levels and achievements show with the game that earned them.
    private static readonly HashSet<string> Telling =
    [
        "champion_top_lost", "leaderboard_top_lost", "event_started", "event_award", "week_award", "season_award", "recap", "goal_reached", "group_event", "community_thanks",
    ];

    // By mode and account: switching to another one isn't losing places.
    private readonly Dictionary<(int QueueId, string? Player), (int Rank, int Games)> _places = [];
    private DateTimeOffset _passedAt;

    // LastNewsId is the newest inbox item told about, 0 for a companion that never has: it starts from here rather
    // than reading out old news. Newest is what to remember for next time.
    public NewsNote? Look(NowResponse? now, long lastNewsId, DateTimeOffset at, out long newest)
    {
        newest = lastNewsId;

        if (now is null)
        {
            return null;
        }

        var passed = Passed(now, at);
        var items = now.News?.Items ?? [];

        if (items.Count > 0)
        {
            newest = Math.Max(lastNewsId, items.Max(i => i.Id));
        }

        var item = lastNewsId == 0 ? null : items.Where(i => i.Id > lastNewsId && Telling.Contains(i.Kind)).MaxBy(i => i.Id);

        return item is not null ? new NewsNote(item.Title, item.Detail ?? "", item.Url) : passed;
    }

    private NewsNote? Passed(NowResponse now, DateTimeOffset at)
    {
        if (now.Month is not { Rank: { } rank } month)
        {
            return null;
        }

        var key = (now.QueueId, now.Player?.Name);
        var known = _places.TryGetValue(key, out var before);
        _places[key] = (rank, month.Games);

        // A place lost by playing shows on the result screen.
        if (!known || rank <= before.Rank || month.Games != before.Games || at - _passedAt < PassedAgainAfter)
        {
            return null;
        }

        var rows = month.Rows ?? [];
        var me = rows.FindIndex(r => r.You);

        if (me < 1)
        {
            return null;
        }

        _passedAt = at;
        var above = rows[me - 1];
        var gap = Math.Max(1, Math.Ceiling(above.Points - month.Points));
        return new NewsNote($"{Name(above.Name)} passed you", string.Create(CultureInfo.InvariantCulture, $"You're #{rank} now, {gap:N0} points behind."));
    }

    private static string Name(string riotId) => riotId.Split('#')[0];
}
