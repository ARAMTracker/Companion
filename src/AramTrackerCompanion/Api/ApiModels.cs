using System.Text.Json;

namespace AramTrackerCompanion.Api;

internal sealed record PairRequest(string Code, string Name, string AppVersion);

internal sealed record PairResponse(string Token, InstallationInfo Installation, List<LinkedPlayer>? Players);

internal sealed record MeResponse(InstallationInfo Installation, List<LinkedPlayer>? Players);

internal sealed record InstallationInfo(long Id, string Name);

internal sealed record LinkedPlayer(string? GameName, string? TagLine, string? Region)
{
    public string RiotId => string.IsNullOrEmpty(TagLine) ? GameName ?? "" : $"{GameName}#{TagLine}";
}

// Covering is the Riot ID signed in to the client while the companion sends every game it plays, ARAM included: the
// website then stops checking Riot for that player. Paused says uploads are off, so it starts again.
internal sealed record HeartbeatRequest(string AppVersion, bool ClientConnected, int Outbox, int Waiting, string? LastError, string? Covering = null, bool? Paused = null);

// A game started or ended, for "in a game now" on the website (only shown to people the player lets see it).
internal sealed record PresenceRequest(string RiotId, bool Playing, int? QueueId, int? ChampionId);

// Channel is "beta" for a beta tester's installation, which the app shows. Accepts lists the queues the website takes.
// Older websites leave both out, and only take Mayhem.
internal sealed record HeartbeatResponse(InstallationInfo? Installation, ReleaseInfo? Release, string? Channel = null, List<int>? Accepts = null);

internal sealed record ReleaseResponse(ReleaseInfo? Release);

// What the website offers to update to. Nothing in it is trusted until UpdateVerifier has checked the file.
internal sealed record ReleaseInfo(string Version, string Url, string Sha256, string Signature, string? Notes = null, bool Rollback = false);

internal sealed record SubmitRequest(IReadOnlyList<MatchSubmission> Matches);

internal sealed record SubmitResponse(List<MatchResult>? Results);

internal sealed record MatchResult(string? MatchId, string? Status, string? Message, JsonElement? Errors, string? Code = null)
{
    public const string Accepted = "accepted";
    public const string Duplicate = "duplicate";
    public const string Rejected = "rejected";
    public const string Retry = "retry";

    public const string NotYourGame = "not_your_game";
}

internal sealed class MatchSubmission
{
    public required string MatchId { get; init; }
    public int QueueId { get; init; }
    public string? GameVersion { get; init; }
    public long GameStart { get; init; }
    public int GameDuration { get; init; }
    public int? WinningTeam { get; init; }
    public required List<ParticipantSubmission> Participants { get; init; }
}

internal sealed class ParticipantSubmission
{
    public required string Puuid { get; init; }
    public required string GameName { get; init; }
    public string? TagLine { get; init; }
    public int TeamId { get; init; }
    public int ChampionId { get; init; }
    public bool Win { get; init; }
    public int Kills { get; init; }
    public int Deaths { get; init; }
    public int Assists { get; init; }
    public int? ChampionLevel { get; init; }
    public long? GoldEarned { get; init; }
    public long? DamageToChampions { get; init; }
    public long? DamageTaken { get; init; }
    public List<long>? Items { get; init; }
    public int? Spell1Id { get; init; }
    public int? Spell2Id { get; init; }
    public List<long>? Augments { get; init; }
    // Numbers by the website's names for them. In Mayhem, snowballs and skillshots are added from the client's
    // challenges when it has them (ClientChallenges).
    public Dictionary<string, long>? Stats { get; set; }

    // The rune page, from the client's match history (no shards there). None in Mayhem, which has no rune pages.
    public RuneSubmission? Runes { get; init; }

    // The ability each level's point went to, like "QWEQQRQEQ": only the player's own, followed in the game.
    public string? Skills { get; set; }

    // What they bought, in order, as [item id, seconds into the game] pairs: from the League client's timeline of the
    // game, or in Mayhem, whose timeline has none, from the game followed as it was played (PurchaseWatch).
    public List<long[]>? Purchases { get; set; }
}

internal sealed record RuneSubmission(int Primary, List<int> Perks, int Sub, List<int> SubPerks);

// What the app shows beside the client. See "Insights" in the website's docs/companion-api.md.
internal sealed record ChampionTableResponse(int QueueId, List<string>? Patches, List<string>? PatchNames, List<ChampionRow>? Champions);

internal sealed record ChampionRow(int Id, int Games, int Wins, long Kills, long Deaths, long Assists, long Damage);

internal sealed record ChampionGuideResponse(
    int ChampionId,
    int QueueId,
    string? Patch,
    string? PatchName,
    int Games,
    double? WinRate,
    List<GuideBuild>? Builds,
    List<GuideItem>? Items,
    List<GuideSpells>? Spells,
    List<GuideRunes>? Runes,
    List<GuideAugment>? Augments,
    string? Url,
    List<GuideStyle>? Styles = null,
    // The build guide, and the patches it's read from (the newest first): from 16 December 2026. See the website's
    // docs/builds.md.
    List<string>? Patches = null,
    List<string>? PatchNames = null,
    List<GuideSet>? Sets = null,
    List<GuideOption>? Boots = null,
    // What players finish more against some kinds of enemy team: situational items.
    List<GuideSituation>? Situations = null,
    // The champion's Q, W, E and R with their icons, for each set's skill order: from 16 December 2026.
    Dictionary<string, GuideAbility>? Abilities = null);

// One way the champion is built, as a guide: the core (the three items finished first most often) and the places after
// it, each with what players finish there instead. Items is the full build, each place's first option.
internal sealed record GuideSet(string Key, string Label, int Games, double Share, double? WinRate, GuideCore? Core, List<GuidePlace>? Places, List<GuideItem>? Items, GuideRunePage? Runes = null, List<GuideAugmentMore>? Augments = null, GuideSkills? Skills = null, GuideStart? Start = null);

// The usual skill order: the basic abilities in the order they're maxed, and the ability taken at each level, first level first.
internal sealed record GuideSkills(List<string>? Order, List<string>? Path, int Games, double Share, double? WinRate);

internal sealed record GuideAbility(string Slot, string Name, string? Icon);

// What the style's players buy at the start most often: each item once with how many.
internal sealed record GuideStart(List<GuideStartItem>? Items, int Games, double Share, double? WinRate);

internal sealed record GuideStartItem(long Id, string Name, string? Icon, int Count);

// A whole rune page: the keystone and the three runes after it, the secondary tree's two, and the shards when known.
internal sealed record GuideRunePage(GuideRune? Primary, List<GuideRune>? Perks, GuideRune? Sub, List<GuideRune>? SubPerks, List<GuideRune>? Shards, int Games, double Share, double? WinRate);

internal sealed record GuideRune(long Id, string? Name, string? Icon);

// An item finished more in some games than usual: its share of them, and of the champion's (or style's) games.
internal sealed record GuideMore(long Id, string? Name, string? Icon, int Games, double Share, double Usual);

// After an augment, what players of the style finish more, over every champion. Shares only: no augment win rates.
internal sealed record GuideAugmentMore(int Id, string? Name, string? Icon, string? Rarity, int Games, List<GuideMore>? Items);

// Against a kind of enemy team (mostly magic damage, lots of healing and so on), what the champion's players finish more.
internal sealed record GuideSituation(string Key, string Label, int Games, List<GuideMore>? Items);

internal sealed record GuideCore(int Games, double Share, double? WinRate);

// A place in the build: the first option is the build's, the rest what's finished there instead. Share is of the games
// that filled the place.
// Kind is core, boots or then. For boots, Also is every other pair of boots, so having any counts as the place done.
internal sealed record GuidePlace(int Place, bool Core, int Games, List<GuideOption>? Options, string? Kind = null, List<long>? Also = null);

internal sealed record GuideOption(long Id, string? Name, string? Icon, int Games, double Share, double? WinRate);

internal sealed record GuideBuild(List<GuideItem>? Items, int Games, double? WinRate, string? Style = null);

// The champion's builds of one kind (tank, ap, crit and so on), as the champion page's style pills show them.
internal sealed record GuideStyle(string Key, string Label, int Games, double? WinRate, double Share, List<GuideBuild>? Builds);

internal sealed record GuideItem(long Id, string? Name, string? Icon, int Games = 0, double? WinRate = null);

internal sealed record GuideSpells(List<GuideIcon>? Spells, int Games, double? WinRate);

internal sealed record GuideIcon(string? Name, string? Icon);

internal sealed record GuideRunes(GuideIcon? Keystone, GuideIcon? Secondary, int Games, double? WinRate);

// No win rate: Riot doesn't allow them for augments. Rating is 1 to 5 by how often players take it next to the others
// of its rarity, or null before there are enough games.
internal sealed record GuideAugment(int Id, string? Name, string? Icon, string? Rarity, string? Text, int Games, int? Rating);

internal sealed record MyChampionsResponse(int QueueId, int Games, int Wins, int? Level, string? Metal, List<MyChampionRow>? Champions);

internal sealed record MyChampionRow(int Id, int Games, int Wins, int Kills, int Deaths, int Assists, double Points, DateTimeOffset? LastPlayedAt);

internal sealed record ScoutRequest(int QueueId, List<ScoutAsk> Players);

internal sealed record ScoutAsk(string GameName, string? TagLine, int? ChampionId);

internal sealed record ScoutResponse(List<ScoutPlayer>? Players);

internal sealed record ScoutPlayer(
    string? GameName,
    string? TagLine,
    bool Found,
    string? Name = null,
    string? Url = null,
    int? ProfileIconId = null,
    int? Level = null,
    string? Metal = null,
    int Games = 0,
    int Wins = 0,
    int? Rank = null,
    List<ScoutTop>? Top = null,
    ScoutChampion? Champion = null,
    DuoRecord? WithYou = null);

internal sealed record ScoutTop(int Id, int Games, int Wins);

// "POST /lobby": the people the owner queues with. Together is how it goes in the mode, Elsewhere in the other one, and
// Party everyone at once.
internal sealed record LobbyRequest(int QueueId, List<ScoutAsk> Players);

internal sealed record LobbyResponse(int QueueId, DuoRecord? Usual, LobbyRecord? Party, List<LobbyPlayer>? Players);

internal sealed record LobbyPlayer(
    string? GameName,
    string? TagLine,
    bool Found,
    string? Name = null,
    string? Url = null,
    int? ProfileIconId = null,
    int? Level = null,
    string? Metal = null,
    int? Rank = null,
    List<ScoutTop>? Top = null,
    LobbyRecord? Together = null,
    DuoRecord? Elsewhere = null,
    List<LobbyPair>? Pairs = null,
    LobbyTarget? Partners = null);

// Form is the latest few games together, oldest first.
internal sealed record LobbyRecord(int Games, int Wins, double PointsPerGame, List<bool>? Form, DateTimeOffset? LastPlayedAt);

internal sealed record LobbyPair(int Mine, int Theirs, int Games, int Wins);

// The next level of the achievement for winning with the same teammate.
internal sealed record LobbyTarget(string Name, int Have, int Need);

// "POST /problems". Picture is base64.
internal sealed record ProblemRequest(string Kind, string Message, string Version, string? Details, string? Picture, string? Log);

internal sealed record ProblemResponse(ProblemTicket? Ticket);

internal sealed record ProblemTicket(long Id, string? Url);

internal sealed record ScoutChampion(int Games, int Wins, double Kda);

// The owner's quests, missions and level, and what one game earned. See "GET /me/progress" and "GET /me/games/{id}".
internal sealed record ProgressResponse(
    int QueueId,
    ProgressQuests? Quests,
    List<ProgressSet>? Missions,
    LevelInfo? Level,
    string? QuestsUrl,
    string? MissionsUrl,
    List<FeaturedSet>? Featured = null,
    EventStanding? Event = null,
    CommunityGoal? Goal = null,
    List<NearAchievement>? Close = null);

// How a quest or mission counts: games that pass every condition, or a metric added up over games.
internal sealed record GoalCondition(string Metric, string Operator, double Value);

// This month's featured mission set, for a player with none going.
internal sealed record FeaturedSet(string Name, string? Difficulty, string? Url);

// An event in the mode, and the player's place in it. What comes after Above is from "GET /me/event": OwnBoard is an
// event whose points are its own rather than a bonus on the month, Rows its top ten, Around the players near the owner,
// and Counted (after a game) whether that game was for it.
internal sealed record EventStanding(
    string Name,
    string? Url,
    DateTimeOffset? EndsAt,
    List<string>? Classes,
    List<int>? ChampionIds,
    double Multiplier,
    bool Joined,
    int? Rank,
    double Points,
    int Games,
    int GamesLeft,
    EventAbove? Above,
    string? Description = null,
    string? Theme = null,
    string? Art = null,
    bool OwnBoard = false,
    DateTimeOffset? StartsAt = null,
    int MinGames = 1,
    List<string>? Rules = null,
    int FirstXp = 0,
    string? FirstTitle = null,
    int Players = 0,
    List<RaceRow>? Rows = null,
    List<RaceRow>? Around = null,
    bool? Counted = null);

// "GET /me/event": the event going on in the mode, and the next one while it's less than a week away.
internal sealed record EventResponse(int QueueId, EventStanding? Live, EventStanding? Next);

internal sealed record EventAbove(double Points, int? Rank);

// This week's community goal, and the player's own share.
internal sealed record CommunityGoal(string Name, string? Sentence, int Percent, int Progress, int Target, bool Reached, int? Yours, DateTimeOffset? EndsAt, string? Url);

// The owner's record together with a player.
internal sealed record DuoRecord(int Games, int Wins);

internal sealed record ProgressQuests(List<QuestInfo>? Daily, List<QuestInfo>? Weekly, DateTimeOffset? DailyEnds, DateTimeOffset? WeeklyEnds);

internal sealed record QuestInfo(
    long Id,
    string Period,
    string Name,
    string? Description,
    string? Difficulty,
    int Target,
    int Progress,
    bool Completed,
    int Xp,
    string? ChampionTag,
    bool CountsHere,
    string? Mode = null,
    string? Metric = null,
    List<GoalCondition>? Conditions = null);

internal sealed record ProgressSet(string Slug, string Name, string? Difficulty, int Done, int Total, string? Url, List<ProgressMission>? Missions);

internal sealed record ProgressMission(string Name, string? Description, int Target, int Progress, bool Completed, string? ChampionTag, string? Mode, string? Metric = null, List<GoalCondition>? Conditions = null);

internal sealed record LevelInfo(int Level, int Into, int Needed);

internal sealed record GameEarnedResponse(
    string MatchId,
    bool Counted,
    int Xp = 0,
    LevelInfo? Level = null,
    bool FirstWinWithChampion = false,
    List<EarnedAchievement>? Achievements = null,
    List<EarnedQuest>? Quests = null,
    List<EarnedMission>? Missions = null,
    List<NearAchievement>? Near = null,
    double? Points = null,
    List<PointsLine>? Breakdown = null,
    MonthStanding? Month = null,
    EventStanding? Event = null,
    GameCompare? Compare = null,
    RaceMove? Race = null,
    AugmentCollection? Augments = null);

// What a game did for the player's augment collection in a mode with augments: how many different ones they've taken
// there now, and the ones taken for the first time in it.
internal sealed record AugmentCollection(int Taken, List<int>? New);

// The game next to the player's earlier games on the champion: each usual is scaled to the game's length, and Better is
// null when the two are about the same. Records are the mode records it set (damage, kills, assists, gold, kda).
internal sealed record GameCompare(int ChampionId, int Games, List<CompareLine>? Lines, List<string>? Records, bool BestKdaOnChampion);

internal sealed record CompareLine(string Key, double Value, double Usual, bool? Better);

// Where a game's points came from: "Victory" +40, "Deaths" -72.
internal sealed record PointsLine(string Label, double Points);

// The player's points and place on this month's board in the game's mode.
internal sealed record MonthStanding(double Points, int Games, int? Rank, int? PreviousRank);

internal sealed record EarnedAchievement(string Name, string? Level, string? Description, string? Color, CoinInfo? Coin = null);

internal sealed record EarnedQuest(string Name, string? Period);

internal sealed record EarnedMission(string Name, string? Set, bool SetFinished);

internal sealed record NearAchievement(string Name, string? Level, string? Description, string? Color, double Have, double Need, int? GamesLeft, CoinInfo? Coin = null);

// An achievement's metal coin: its tone (bronze to amethyst), and a heroicon's name or an image of its own.
internal sealed record CoinInfo(string? Tone, string? Icon, string? Image);

// "GET /me/achievements": the next level of each one-game achievement the game in progress can show the way to, with its
// conditions on what the live data has (and maybe a win).
internal sealed record LiveAchievementsResponse(int QueueId, List<LiveAchievement>? Achievements);

internal sealed record LiveAchievement(string Name, string? Level, string? Description, string? Color, CoinInfo? Coin, List<GoalCondition>? Conditions);

// "GET /me/now": the month with the players around the owner, what the next game counts for and the newest of the inbox.
internal sealed record NowResponse(int QueueId, SeasonInfo? Season, NowPlayer? Player, NowMonth? Month, List<NextGoal>? Goals, NewsInfo? News);

internal sealed record SeasonInfo(string Name, DateTimeOffset? EndsAt, DateTimeOffset? StartsAt = null);

internal sealed record NowPlayer(string Name, string? GameName, int? IconId, string? Title, int Level, int Into, int Needed, string? Metal, int? ChampionId, string? Url);

internal sealed record NowMonth(
    double Points, int Games, int Wins, int Streak, int? Rank, int Total, List<RaceRow>? Rows, NowChance? Chance, double? Average, EveningStart? Evening = null);

// The evening going on, and the place it started from.
internal sealed record EveningStart(int Games, double Points, int FromRank);

// How many of the last games scored enough to pass the player above in one.
internal sealed record NowChance(int Enough, int Games);

internal sealed record RaceRow(
    long Id, bool You, int Rank, string Name, double Points, int Games, double? WinRate, int Streak, int? IconId, int? ChampionId, string? Banner, string? Title, string? Url);

internal sealed record NextGoal(
    string Kind, string Key, string Name, string? Detail, string? From, double Have, double Target, double Share, string? Reward, DateTimeOffset? EndsAt, CoinInfo? Coin, string? Art, string? Url);

internal sealed record NewsInfo(int Unread, List<NewsItem>? Items, string? Url);

internal sealed record NewsItem(long Id, string Kind, string? Icon, string Title, string? Detail, string? Url, DateTimeOffset HappenedAt);

// "GET /me/race": the month's top ten, or the players the owner follows.
internal sealed record RaceResponse(SeasonInfo? Season, string? Scope, int Total, List<RaceRow>? Rows);

// "GET /me/friends": the players the owner follows who played lately, with their evening. OnNow is a game that ended a
// short while ago: ARAM Tracker doesn't tell followers who's in a game.
internal sealed record FriendsResponse(int QueueId, int Following, List<FriendEvening>? Friends);

internal sealed record FriendEvening(
    long Id, string Name, int? IconId, int? Level, string? Metal, bool OnNow, DateTimeOffset LastPlayedAt, int Wins, double Points, List<FriendGame>? Games, string? Url);

internal sealed record FriendGame(string MatchId, int ChampionId, bool Win, double? Points);

// "GET /me/accounts": the owner's Riot accounts in a mode, their main one first.
internal sealed record AccountsResponse(int QueueId, List<AccountRow>? Accounts);

internal sealed record AccountRow(string RiotId, bool Main, int? IconId, int? Level, string? Metal, double Points, int Games, int? Rank);

// Where one game took the owner, with everyone near either place.
internal sealed record RaceMove(RacePlace Before, RacePlace After, List<RaceRow>? Rows);

internal sealed record RacePlace(double Points, int Rank);

// "GET /me/games": the latest games in a mode with what each scored, newest first.
internal sealed record SiteGamesResponse(int QueueId, List<SiteGame>? Games);

internal sealed record SiteGame(
    string MatchId, int ChampionId, DateTimeOffset PlayedAt, int Duration, bool Win, bool Remake, int Kills, int Deaths, int Assists, long Damage, double? Points,
    List<long>? Items, List<SiteAugment>? Augments, string? Multikill, double? KillParticipation, double? DamageShare, string? Url);

internal sealed record SiteAugment(string Name, string? Icon, string? Rarity);

// "GET /me/evenings": whether the player's evenings in a mode score less from some game on, from their own evenings.
// Fade is null when they hold up.
internal sealed record EveningsResponse(int QueueId, int Evenings, EveningFade? Fade);

internal sealed record EveningFade(int FromGame, double Before, double After, int Evenings, int Games);

// "GET /me/picks": the points to expect on each champion.
internal sealed record PicksResponse(int QueueId, List<PickRow>? Picks);

internal sealed record PickRow(int Id, int Expected, int Games, int Wins, int? Average, int? Everyone, bool Won, List<string>? Quests);

// "GET /me/augments": the augments the player has taken in a mode, for their collection: in how many games each, and
// when last. Never how they did with one.
internal sealed record MyAugmentsResponse(int QueueId, List<MyAugmentRow>? Augments);

internal sealed record MyAugmentRow(int Id, int Games, DateTimeOffset? LastPlayedAt);

// "GET /augments": every augment of a mode with what it does. Nothing on
// how often or how well: the companion never suggests which to take.
internal sealed record AugmentsResponse(int QueueId, List<AugmentEntry>? Augments);

// Rating is ARAM Tracker's 1 to 5 by how often it's taken next to the others of its rarity, or null until there are
// enough games. Never a win rate: Riot doesn't allow them for augments.
internal sealed record AugmentEntry(int Id, string Name, string? Icon, string? Rarity, string? Text, int? Rating = null);

// The finished items players build in a mode lately, with what each does.
internal sealed record ItemCatalogResponse(int QueueId, string? Patch, string? PatchName, List<CatalogItem>? Items);

internal sealed record CatalogItem(long Id, string Name, int Gold, List<string>? Tags, string? Text, int Games);

// Connecting without a code: the companion asks, the player confirms on the page it's given, and the companion asks
// every few seconds until it has a pairing code. Status is pending, approved (with the code, once), denied, failed (signing
// in on the page couldn't go on, with why: a reason code and a message to show) or expired.
internal sealed record ConnectRequest(string Name, string? RiotId);

internal sealed record ConnectStarted(string Url, string Secret, DateTimeOffset ExpiresAt, int PollSeconds);

internal sealed record ConnectPollRequest(string Secret);

internal sealed record ConnectAnswer(string Status, string? PairingCode, string? Reason = null, string? Message = null);
