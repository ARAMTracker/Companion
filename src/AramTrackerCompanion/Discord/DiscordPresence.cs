using System.Globalization;
using AramTrackerCompanion.Api;
using AramTrackerCompanion.Game;

namespace AramTrackerCompanion.Discord;

// What the player lets the status show, each on until they turn it off (Settings, Discord): their champion and its
// picture, their score in the game, their place this month, how the evening goes, how many are in their party, and the
// button to their profile.
internal sealed record DiscordShows(bool Champion = true, bool Score = true, bool Place = true, bool Evening = true, bool Party = true, bool Button = true)
{
    public static readonly DiscordShows All = new();
}

// What the Discord status says, from what the app knows: the champion in the game or champion select, the lobby or the
// evening, and the player's place this month in the mode. Only the player's own: nothing about anyone they play with,
// but how many there are in their party.
internal static class DiscordPresence
{
    public const string Logo = "https://aramtracker.com/apple-touch-icon.png";

    // A party in ARAM and Mayhem is up to five.
    public const int PartyMax = 5;

    // Champion is the champion's alias and name by id; Started is when the game began, kept for the game so the clock
    // in Discord doesn't jump. Party is how many are in the player's party, themselves too, and PartyId the party's own
    // name for Discord, which is nobody's.
    public static DiscordActivity? For(
        GameSnapshot snapshot,
        int queueId,
        NowResponse? now,
        Func<int, (string Alias, string Name)?> champion,
        string? ddragonVersion,
        DateTimeOffset? started,
        DiscordShows? shows = null,
        int party = 0,
        string? partyId = null)
    {
        if (snapshot.MadeUp || snapshot.Status != LeagueStatus.Connected)
        {
            return null;
        }

        shows ??= DiscordShows.All;
        var mode = queueId == Queues.Mayhem ? "ARAM Mayhem" : "ARAM";
        var month = now?.Month;
        var season = now?.Season?.Name;
        var place = !shows.Place ? null
            : month is { Rank: { } rank } && season is not null ? $"#{rank} in {season}"
            : month is { Points: > 0 } && season is not null ? $"{Number(month.Points)} points in {season}"
            : null;
        var evening = shows.Evening && month?.Evening is { Games: > 0 } run ? $"{Signed(run.Points)} tonight in {(run.Games == 1 ? "1 game" : $"{run.Games} games")}" : null;
        var playing = Queues.IsTracked(snapshot.QueueId);
        var button = shows.Button ? now?.Player?.Url : null;
        var (size, id) = shows.Party && party > 1 && partyId is { Length: > 0 } ? (Math.Min(party, PartyMax), partyId) : (0, null);

        if (snapshot.InGame && playing)
        {
            var mine = Picture(shows.Champion ? snapshot.GamePlayers.FirstOrDefault(p => p.IsMe)?.ChampionId ?? 0 : 0, champion, ddragonVersion);
            var score = shows.Score && snapshot.Live?.Players.FirstOrDefault(p => p.IsMe) is { } me ? $"{me.Kills} / {me.Deaths} / {me.Assists}" : null;

            return new DiscordActivity(
                mine is { } c ? $"{c.Name} in {mode}" : $"In an {mode} game",
                Join(score, place ?? evening) ?? (size > 0 ? "In a party" : null),
                started,
                mine?.Image ?? Logo,
                mine?.Name ?? mode,
                mine is null ? null : Logo,
                "ARAM Tracker",
                button is null ? null : "ARAM Tracker profile",
                button,
                size,
                size > 0 ? PartyMax : 0,
                id);
        }

        if (snapshot.InChampSelect && playing)
        {
            var mine = Picture(shows.Champion ? snapshot.ChampSelect?.Me?.ChampionId ?? 0 : 0, champion, ddragonVersion);

            return new DiscordActivity(
                mine is { } c ? $"Picking {c.Name} in {mode}" : $"Picking a champion in {mode}",
                place ?? evening ?? (size > 0 ? "In a party" : null),
                null,
                mine?.Image ?? Logo,
                mine?.Name ?? "ARAM Tracker",
                mine is null ? null : Logo,
                mine is null ? null : "ARAM Tracker",
                button is null ? null : "ARAM Tracker profile",
                button,
                size,
                size > 0 ? PartyMax : 0,
                id);
        }

        string? details = snapshot switch
        {
            { Phase: "Matchmaking" or "ReadyCheck" } when playing => $"Looking for an {mode} game",
            { InLobby: true } when playing => $"In an {mode} lobby",
            _ when evening is not null => $"{mode}, {evening}",
            _ when place is not null => $"{mode} on ARAM Tracker",
            _ => null,
        };

        if (details is null)
        {
            return null;
        }

        // A party is only in the lobby: after a game there's no telling who's still in it.
        var inLobby = snapshot.InLobby && playing && size > 0;

        return new DiscordActivity(
            details,
            (details.Contains(evening ?? "\0", StringComparison.Ordinal) ? place : place ?? evening) ?? (inLobby ? "In a party" : null),
            null,
            Logo,
            "ARAM Tracker",
            null,
            null,
            button is null ? null : "ARAM Tracker profile",
            button,
            inLobby ? size : 0,
            inLobby ? PartyMax : 0,
            inLobby ? id : null);
    }

    private static (string Name, string? Image)? Picture(int id, Func<int, (string Alias, string Name)?> champion, string? ddragonVersion) =>
        id > 0 && champion(id) is { } c
            ? (c.Name, ddragonVersion is null ? null : $"https://ddragon.leagueoflegends.com/cdn/{ddragonVersion}/img/champion/{c.Alias}.png")
            : null;

    private static string? Join(string? one, string? other) =>
        one is null ? other : other is null ? one : $"{one} · {other}";

    private static string Number(double value) => Math.Round(value).ToString("N0", CultureInfo.GetCultureInfo("en-US"));

    private static string Signed(double value) => $"{(value < 0 ? "−" : "+")}{Number(Math.Abs(value))}";
}
