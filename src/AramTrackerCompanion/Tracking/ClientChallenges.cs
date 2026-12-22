using System.Text.Json;
using AramTrackerCompanion.Api;

namespace AramTrackerCompanion.Tracking;

// Numbers the match history of a Mayhem game doesn't have, from the League client's challenges. Riot counts snowballs
// hit and skillshots in challenges for ARAM and Mayhem alike, and right after a game the client says how far it moved
// each of them: for the player (my-updated-challenges) and for some of the others (updated-challenges with their
// puuid). The difference is that game's.
//
// A player's numbers are only used when the game's takedowns there are its kills and assists, so they're this game's.
// Only differences are sent, never anyone's totals.
internal static class ClientChallenges
{
    // Challenge, and the website's name for its number.
    private static readonly (long Id, string Stat)[] Counted =
    [
        (101203, "snowballs_hit"),
        (101201, "skillshots_hit"),
        (101202, "skillshots_dodged"),
        (101105, "kills_near_enemy_turret"),
    ];

    private const long Takedowns = 101107;

    // More in one game is a mistake.
    private const long Most = 5000;

    private static readonly TimeSpan Every = TimeSpan.FromSeconds(2);

    // The client's answers, by puuid. The player's own is waited for, up to `wait`, as it comes a few seconds after
    // the game. The others are only asked for when it came: for an older game the client has none.
    public static async Task<Dictionary<string, JsonElement>> FetchAsync(
        Func<string, CancellationToken, Task<JsonElement?>> read,
        long gameId,
        string? myPuuid,
        IEnumerable<string> puuids,
        TimeSpan wait,
        CancellationToken cancellation,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        var answers = new Dictionary<string, JsonElement>(StringComparer.Ordinal);

        if (string.IsNullOrEmpty(myPuuid))
        {
            return answers;
        }

        delay ??= Task.Delay;
        var waited = TimeSpan.Zero;
        JsonElement? mine;

        while ((mine = await read($"lol-challenges/v1/my-updated-challenges/{gameId}", cancellation)) is null && waited < wait)
        {
            await delay(Every, cancellation);
            waited += Every;
        }

        if (mine is not { } own)
        {
            return answers;
        }

        answers[myPuuid] = own;

        foreach (var puuid in puuids.Where(p => p != myPuuid))
        {
            if (await read($"lol-challenges/v1/updated-challenges/{gameId}/{Uri.EscapeDataString(puuid)}", cancellation) is { } theirs)
            {
                answers[puuid] = theirs;
            }
        }

        return answers;
    }

    // Adds each player's numbers to their stats. Says for how many.
    public static int Apply(MatchSubmission match, IReadOnlyDictionary<string, JsonElement> answers)
    {
        var added = 0;

        foreach (var player in match.Participants)
        {
            if (answers.TryGetValue(player.Puuid, out var answer) && Numbers(answer, player.Kills, player.Assists) is { } numbers)
            {
                var stats = player.Stats is null ? [] : new Dictionary<string, long>(player.Stats);

                foreach (var (stat, value) in numbers)
                {
                    stats[stat] = value;
                }

                player.Stats = stats;
                added++;
            }
        }

        return added;
    }

    // What the game moved each counted challenge by, from one answer, or null when it can't be this game's. A
    // challenge that isn't listed didn't move.
    internal static Dictionary<string, long>? Numbers(JsonElement answer, int kills, int assists)
    {
        var moved = new Dictionary<long, long>();

        foreach (var challenge in Entries(answer))
        {
            if (Number(challenge, "id") is { } id && Number(challenge, "currentValue") is { } now && Number(challenge, "previousValue") is { } before)
            {
                moved[(long)id] = (long)Math.Round(now - before);
            }
        }

        if (moved.Count == 0 || moved.GetValueOrDefault(Takedowns) != kills + assists)
        {
            return null;
        }

        var numbers = new Dictionary<string, long>(StringComparer.Ordinal);

        foreach (var (id, stat) in Counted)
        {
            var value = moved.GetValueOrDefault(id);

            if (value is < 0 or > Most)
            {
                return null;
            }

            numbers[stat] = value;
        }

        return numbers;
    }

    // A list of challenges, or a map of them by id: the client has used both.
    private static IEnumerable<JsonElement> Entries(JsonElement answer) => answer.ValueKind switch
    {
        JsonValueKind.Array => answer.EnumerateArray().Where(c => c.ValueKind == JsonValueKind.Object),
        JsonValueKind.Object => answer.EnumerateObject().Select(p => p.Value).Where(c => c.ValueKind == JsonValueKind.Object),
        _ => [],
    };

    private static double? Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;
}
