namespace AramTrackerCompanion.App;

// The panels the window shows while a game is played, over the game and in the window, each place with its own. Each
// can be turned off, and over the game each can be split out of the column into a window of its own, to put anywhere on
// the game. They stay as they are from one game to the next until the player changes them.
internal static class InGamePanels
{
    // In the order they show: the next item, the build, the skill order, the other team, the augments (Mayhem) and the
    // goals the game moves.
    public static readonly IReadOnlyList<string> All = ["next", "build", "skills", "them", "augments", "goals"];

    // Off over the game until the player turns them on: the next item, the skill point, their team and the augments are
    // what a glance in a fight is for, and a column of every panel is taller than the game.
    public static readonly IReadOnlyList<string> OverOffAtFirst = ["build", "goals"];

    // The hidden ones after turning one on or off, in the order they show. A key that isn't a panel changes nothing.
    public static List<string> Turn(IEnumerable<string> hidden, string? key, bool on) => Mark(hidden, key, !on);

    // The split ones after splitting one out of the column, or putting it back.
    public static List<string> Split(IEnumerable<string> loose, string? key, bool split) => Mark(loose, key, split);

    // Over the game: the panels in the column, and the ones in windows of their own, of the ones with something to show
    // in this game. One without is in neither, so a column of nothing but it doesn't come, nor an empty window.
    public static (List<string> Column, List<string> Loose) Over(IEnumerable<string> hidden, IEnumerable<string> loose, IReadOnlySet<string> drawable)
    {
        var off = hidden.ToHashSet(StringComparer.Ordinal);
        var split = loose.ToHashSet(StringComparer.Ordinal);
        var shown = All.Where(key => !off.Contains(key) && drawable.Contains(key)).ToList();

        return ([.. shown.Where(key => !split.Contains(key))], [.. shown.Where(split.Contains)]);
    }

    // The panels this game has something in, as the page draws them (Web/ingame.js): the next item and the other team
    // always, the build with a guide, the skills with a skill order, augments in ARAM Mayhem, and goals
    // when the game moves one or an event counts it.
    public static HashSet<string> Drawable(PlayingPart? playing, int queueId)
    {
        if (playing is null)
        {
            return [];
        }

        var guide = playing.Guide;
        var sets = guide?.Sets ?? [];
        var keys = new HashSet<string>(StringComparer.Ordinal) { "next", "them" };

        if (sets.Any(set => set.Places is { Count: > 0 }) || (guide?.Builds ?? []).Concat((guide?.Styles ?? []).SelectMany(style => style.Builds ?? [])).Any(build => build.Items is { Count: > 0 }))
        {
            keys.Add("build");
        }

        if (sets.Any(set => set.Skills?.Order is { Count: > 0 }))
        {
            keys.Add("skills");
        }

        if (queueId == Game.Queues.Mayhem)
        {
            keys.Add("augments");
        }


        if (playing.Goals.Count > 0 || playing.EventName is not null)
        {
            keys.Add("goals");
        }

        return keys;
    }

    private static List<string> Mark(IEnumerable<string> keys, string? key, bool marked)
    {
        var set = keys.Where(All.Contains).ToHashSet(StringComparer.Ordinal);

        if (key is not null && All.Contains(key))
        {
            if (marked)
            {
                set.Add(key);
            }
            else
            {
                set.Remove(key);
            }
        }

        return [.. All.Where(set.Contains)];
    }
}
