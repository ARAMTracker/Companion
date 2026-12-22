using AramTrackerCompanion.Api;

namespace AramTrackerCompanion.Insights;

// What the window shows from ARAM Tracker: the website's own numbers, or the demo's. Every getter answers at once with
// what it has, and Changed says when there's more.
internal interface ISiteNumbers
{
    event Action? Changed;

    bool Offered { get; }

    // False when the website is older than the app and doesn't have the month for it yet.
    bool MonthOffered { get; }

    ChampionTableResponse? Champions(int queueId);

    ChampionGuideResponse? Guide(int queueId, int championId);

    // The finished items players build in the mode.
    ItemCatalogResponse? Items(int queueId);

    // Every augment of the mode with what it does.
    AugmentsResponse? Augments(int queueId);

    MyChampionsResponse? Mine(int queueId);

    IReadOnlyList<ScoutPlayer>? Scout(int queueId, IReadOnlyList<ScoutAsk> players);

    ProgressResponse? Progress(int queueId, string? riotId);

    // The one-game achievements the game in progress can show the way to.
    LiveAchievementsResponse? LiveAchievements(int queueId, string? riotId);

    NowResponse? Now(int queueId, string? riotId);

    SiteGamesResponse? Games(int queueId, string? riotId);

    // The player's latest few games on one champion, however long ago, for "last time on" in champion select. A website
    // from before it answers with the latest games, so whoever reads it keeps the champion's own.
    SiteGamesResponse? ChampionGames(int queueId, string? riotId, int championId);

    // The augments the player has taken in a mode, for their collection.
    MyAugmentsResponse? MyAugments(int queueId, string? riotId);

    PicksResponse? Picks(int queueId, string? riotId);

    // From which game of an evening the player's games tend to score less, if they do.
    EveningsResponse? Evenings(int queueId, string? riotId);

    RaceResponse? Race(int queueId, string scope, string? riotId);

    FriendsResponse? Friends(int queueId);

    AccountsResponse? Accounts(int queueId);

    EventResponse? Event(int queueId, string? riotId);

    LobbyResponse? Lobby(int queueId, IReadOnlyList<ScoutAsk> players);

    GameEarnedResponse? GameEarned(string matchId, string? riotId);

    void RefreshMine();
}
