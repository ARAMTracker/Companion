namespace AramTrackerCompanion.Game;

// One of ARAM Tracker's events, for the practice client to have on: the same names, art and rules as the website's.
internal sealed record DemoEvent(string Key, string Name, string? Theme, string Art, string Description, double Multiplier, string? Class, bool Join, int Days, int MinGames)
{
    // Its points are its own, rather than a bonus on the month.
    public bool OwnBoard => Multiplier <= 1;

    public string ArtUrl => $"https://ddragon.leagueoflegends.com/cdn/img/champion/splash/{Art}.jpg";

    public List<string> Rules =>
    [
        .. Class is null ? Array.Empty<string>() : [$"{Class}s only"],
        .. OwnBoard ? Array.Empty<string>() : ["×1.5 points on the monthly leaderboard"],
        .. Join ? ["Join to take part"] : Array.Empty<string>(),
        "Top 3 win a placement award",
        $"Play {MinGames} games to earn an award",
    ];
}

internal static class DemoEvents
{
    public static readonly IReadOnlyList<DemoEvent> All =
    [
        new("winter", "Winter Brawl", "winter", "Braum_10", "Snow on the bridge and presents for the top three. Every ARAM and Mayhem game counts 1.5 times on the monthly leaderboard until the new year.", 1.5, null, false, 14, 3),
        new("class", "Tank Weekend", null, "Ornn_0", "Only tanks count this weekend, on a leaderboard of its own. The class changes every time.", 1, "Tank", false, 2, 3),
        new("cup", "Weekend Cup", null, "Garen_0", "Sign up on the event's page, then play. Only games after you join count.", 1, null, true, 2, 5),
        new("lunar", "Lunar Brawl", "lunar", "Caitlyn_10", "A new year on the bridge. Every ARAM and Mayhem game counts 1.5 times on the monthly leaderboard.", 1.5, null, false, 9, 3),
        new("spring", "Spring Bloom", "spring", "Lillia_0", "Ten days of spring with its own leaderboard.", 1, null, false, 10, 3),
        new("midseason", "Mid-Season Mayhem", "midseason", "Jinx_0", "The season is half over. Every ARAM and Mayhem game counts 1.5 times on the monthly leaderboard for ten days.", 1.5, null, false, 10, 3),
        new("summer", "Summer Splash", "summer", "Graves_5", "Two weeks of sun on the Abyss. Every ARAM and Mayhem game counts 1.5 times on the monthly leaderboard.", 1.5, null, false, 14, 3),
        new("harrowing", "Harrowing Howl", "harrowing", "Nidalee_5", "The spirits are restless. A week of ARAM and Mayhem, each with its own leaderboard, and awards for the top three.", 1, null, false, 8, 3),
    ];

    public static DemoEvent? Find(string? key) => All.FirstOrDefault(e => e.Key == key);
}
