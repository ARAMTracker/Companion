using System.Text.Json;

namespace AramTrackerCompanion.Game;

// The player's highlights in a game, from the list of what happened that the game's Live Client Data keeps ("events"):
// every kill, multikill, ace and first blood so far, with the time and the names of who did it. Worked out again from
// the whole list at every reading, so a missed reading loses nothing. Only the player's own are kept.
internal static class GameMoments
{
    // Kills without dying, from this many on.
    public const int Spree = 5;

    // A rival: the same enemy champion this many times or more.
    public const int Rival = 3;

    // The next step of a multikill comes within the game's ten seconds, and a moment more for the reading.
    private const double NextKill = 11;

    // Me is every name the game may give the player in its events: the Riot ID with and without the tag, and the
    // summoner name the game still has. Others is the champion of every other player by those names, for the rivals.
    public static List<Moment> Read(JsonElement data, IReadOnlySet<string> me, string? myTeam, IReadOnlyDictionary<string, (string Alias, string Name, string Team)>? others = null)
    {
        if (me.Count == 0 || !data.TryGetProperty("events", out var holder) || holder.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        var events = J.Arr(holder, "Events")
            .Where(e => e.ValueKind == JsonValueKind.Object)
            .Select(e => (Name: J.Str(e, "EventName") ?? "", Time: J.Dbl(e, "EventTime") ?? 0, Data: e))
            .OrderBy(e => e.Time)
            .ToList();

        bool Mine(JsonElement e, string field) => J.Str(e, field) is { Length: > 0 } name && me.Contains(name.Trim());

        var moments = new List<Moment>();

        // A pentakill is a double, a triple, a quadra and a penta in a row: only the last step counts.
        var multikills = events.Where(e => e.Name == "Multikill" && Mine(e.Data, "KillerName")).Select(e => (e.Time, Size: J.Int(e.Data, "KillStreak") ?? 0)).ToList();

        for (var i = 0; i < multikills.Count; i++)
        {
            var (time, size) = multikills[i];
            var goesOn = i + 1 < multikills.Count && multikills[i + 1].Size > size && multikills[i + 1].Time - time <= NextKill;

            if (size >= 3 && !goesOn)
            {
                moments.Add(new Moment(size >= 5 ? "penta" : size == 4 ? "quadra" : "triple", (int)time));
            }
        }

        var blood = events.Find(e => e.Name == "FirstBlood");

        if (blood.Name == "FirstBlood" && Mine(blood.Data, "Recipient"))
        {
            moments.Add(new Moment("firstBlood", (int)blood.Time));
        }

        // The last kill of an ace by the player's team.
        foreach (var ace in events.Where(e => e.Name == "Ace" && Mine(e.Data, "Acer")))
        {
            if (myTeam is null || J.Str(ace.Data, "AcingTeam") is not { } team || string.Equals(team, myTeam, StringComparison.OrdinalIgnoreCase))
            {
                moments.Add(new Moment("ace", (int)ace.Time));
            }
        }

        // The longest run of kills without dying, at the kill that made it longest.
        var run = 0;
        var longest = 0;
        var at = 0.0;

        foreach (var kill in events.Where(e => e.Name == "ChampionKill"))
        {
            if (Mine(kill.Data, "VictimName"))
            {
                run = 0;
            }
            else if (Mine(kill.Data, "KillerName") && ++run > longest)
            {
                longest = run;
                at = kill.Time;
            }
        }

        if (longest >= Spree)
        {
            moments.Add(new Moment("spree", (int)at, longest));
        }

        // The enemy champion that got the player most, and the one they got most.
        (string Alias, string Name, string Team)? Enemy(JsonElement e, string field) =>
            others is not null && J.Str(e, field) is { Length: > 0 } name && others.TryGetValue(name.Trim(), out var champion) && champion.Team != myTeam ? champion : null;

        var kills = events.Where(e => e.Name == "ChampionKill").ToList();
        AddRival("nemesis", kills.Where(e => Mine(e.Data, "VictimName")).Select(e => (e.Time, Who: Enemy(e.Data, "KillerName"))));
        AddRival("victim", kills.Where(e => Mine(e.Data, "KillerName")).Select(e => (e.Time, Who: Enemy(e.Data, "VictimName"))));

        void AddRival(string kind, IEnumerable<(double Time, (string Alias, string Name, string Team)? Who)> times)
        {
            var most = times.Where(t => t.Who is not null)
                .GroupBy(t => t.Who!.Value.Alias)
                .Select(g => (Champion: g.First().Who!.Value, Count: g.Count(), Last: g.Max(t => t.Time)))
                .Where(g => g.Count >= Rival)
                .OrderByDescending(g => g.Count)
                .ThenBy(g => g.Last)
                .FirstOrDefault();

            if (most.Count > 0)
            {
                moments.Add(new Moment(kind, (int)most.Last, most.Count, most.Champion.Alias, most.Champion.Name));
            }
        }

        return [.. moments.OrderBy(m => m.Seconds)];
    }
}
