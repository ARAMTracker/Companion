using AramTrackerCompanion.Api;
using AramTrackerCompanion.Game;

namespace AramTrackerCompanion.App;

// The whole state of the window, sent to the page as JSON on every change. The page only draws it.
//
// Stage is what the evening is at: "ready" between games, "pick" in champion select, "playing", and "result" once a
// game has ended. Last is that same game while the next one is already going on, so a score that came late is still
// seen. Mode is the one the window shows: the game's, or the one the player picked. Names are the champions the website
// only gives an id for, such as the ones the players in the race are drawn with.
internal sealed record ViewState(
    string Stage,
    ModePart Mode,
    AppPart App,
    AccountPart Account,
    SendingPart Sending,
    SettingsPart Settings,
    LeaguePart League,
    NowResponse? Now,
    ProgressResponse? Progress,
    EveningPart Evening,
    FriendsPart? Friends,
    LobbyPart? Lobby,
    EventResponse? Event,
    IReadOnlyList<HopeTile> Hopes,
    PickPart? Pick,
    PlayingPart? Playing,
    ResultPart? Result,
    ResultPart? Last,
    ResultPart? Opened,
    RaceResponse? Race,
    IReadOnlyList<GamePart>? Games,
    ChampionsPart? Champions,
    IReadOnlyList<ChampRef> Names);

internal sealed record ModePart(int QueueId, string Key, string Label);

// Demo is a made-up client, and Practice the one the player goes through by themselves.
internal sealed record AppPart(
    string Version,
    bool Demo,
    PracticePart? Practice,
    bool Beta,
    WhatsNewPart? WhatsNew,
    string? UpdateReady,
    bool CanInstallUpdate,
    bool FirstRun,
    string? Ddragon,
    string? Notice,
    bool PairingBusy,
    string? PairingError,
    bool Docked,
    bool Maximized,
    string? Seen,
    bool Over = false,
    bool Connecting = false,
    bool Minimal = false,
    // The parts of the window that aren't in every build, each a module of the page by that name.
    IReadOnlyList<string>? Extras = null);

// What's set in the practice client: the event that's on, and how many friends are in the lobby.
internal sealed record PracticePart(string? Event, string? EventName, int Party);

// What the update just installed brought, from the release's notes, until the player has read it.
internal sealed record WhatsNewPart(string Version, string Notes);

// MonthOffered is false while the website is older than the app and has no month to show in it. CanReport is whether a
// problem can be sent: it needs a real account, also in the demo.
// Accounts are the Riot IDs the companion is connected for, and Tiles the same with how each is doing in the mode.
// Unlinked is the Riot account League is signed in to when it isn't on the owner's profile, to offer adding it.
internal sealed record AccountPart(
    bool Linked, IReadOnlyList<string> Accounts, IReadOnlyList<AccountTile> Tiles, string Server, bool MonthOffered, bool CanReport, string Website, string SettingsUrl,
    string? Unlinked = null);

// One of the player's Riot accounts. Viewed is the one the window shows, which is the one signed in to League unless
// the player picked another.
internal sealed record AccountTile(
    string RiotId, bool Main, bool SignedIn, bool Viewed, int? IconId, int? Level, string? Metal, double Points, int Games, int? Rank);

// What happens to finished games. Aram is whether the website takes ARAM games from the companion.
internal sealed record SendingPart(bool On, bool Aram, int Waiting, int Held, DateTimeOffset? LastSentAt, string? Problem);

internal sealed record SettingsPart(
    bool StartWithWindows,
    bool CloseToTray,
    bool AutoUpdate,
    bool OpenOnChampSelect,
    bool DockBesideClient,
    bool HideInGame,
    bool NotifyGames,
    bool NotifyNews,
    bool Motion,
    bool OverGame = true,
    string OverKeys = OverKeys.Usual,
    bool DiscordStatus = false,
    // The in-game panels the player turned off in the window (InGamePanels.All names them).
    IReadOnlyList<string>? HiddenPanels = null,
    // The ones split out of the column, each in a window of its own over the game.
    IReadOnlyList<string>? LoosePanels = null,
    // The ones turned off over the game, which has its own.
    IReadOnlyList<string>? HiddenOverPanels = null,
    // How see-through the panels are over the game, in percent, and whether they go solid while they're being used.
    int OverOpacity = 100,
    bool OverSolidWhenUsed = true,
    // Augment ratings over the game, which the player turns on.
    bool AugmentRatings = false,
    // What the Discord status may show (Discord.DiscordShows), and how it is with Discord.
    bool DiscordChampion = true,
    bool DiscordScore = true,
    bool DiscordPlace = true,
    bool DiscordEvening = true,
    bool DiscordParty = true,
    bool DiscordButton = true,
    DiscordPart? Discord = null);

// How it is with Discord: "off", "waiting" for the Discord app, or "connected". Preview is what the status says now, or
// would say if it were on, and null when there's nothing to say.
internal sealed record DiscordPart(string Connection, Discord.DiscordActivity? Preview);

internal sealed record LeaguePart(string Status, string Phase, int? QueueId, SummonerPart? Summoner);

internal sealed record SummonerPart(string Name, string Tag, int IconId);

internal sealed record ChampRef(int Id, string Alias, string Name);

// The games played this evening, oldest first, in one mode. Live is false between evenings: then it's the last few.
internal sealed record EveningPart(bool Live, IReadOnlyList<GamePart> Games, int Wins, int Losses, double? Points, int Uncounted, EveningFadePart? Fade = null);

// From which game the player's evenings tend to score less, and how much, when tonight has just lost two in a row at
// or past it: what their own games say, never advice.
internal sealed record EveningFadePart(int FromGame, double Before, double After, int Evenings);

// One of the player's games: what the client knows at once, and what it scored once the website has counted it.
internal sealed record GamePart(
    string MatchId,
    ChampRef Champion,
    bool Win,
    bool Remake,
    int Kills,
    int Deaths,
    int Assists,
    long Damage,
    int Duration,
    long At,
    double? Points,
    IReadOnlyList<long> Items,
    IReadOnlyList<SiteAugment> Augments,
    string? Multikill,
    string? Url,
    // Its highlights, for a game the app watched being played.
    IReadOnlyList<Moment>? Moments = null);

// The players the owner follows who played lately, best evening first, and the League friends who are in ARAM or Mayhem
// right now that aren't among them (Playing).
internal sealed record FriendsPart(int Following, IReadOnlyList<FriendPart> Friends, IReadOnlyList<FriendNowPart>? Playing = null);

// Now is what the League client says they're doing, when they're one of its friends and in ARAM or Mayhem right now.
internal sealed record FriendPart(
    long Id, string Name, int? IconId, int? Level, string? Metal, bool OnNow, DateTimeOffset LastPlayedAt, int Wins, double Points, IReadOnlyList<FriendGamePart> Games, string? Url,
    FriendNowPart? Now = null);

// A League friend in ARAM or Mayhem right now: Status is "inGame", "championSelect", "inQueue" or "lobby", and Since
// when the game began, in Unix milliseconds.
internal sealed record FriendNowPart(string Key, string Name, int? IconId, string Status, string Mode, ChampRef? Champion, long? Since);

internal sealed record FriendGamePart(string MatchId, ChampRef Champion, bool Win, double? Points);

// The friends the player is queueing with, and how it goes together in the mode. Usual is the player's own record, to
// hold it against. Loaded is false until ARAM Tracker has answered.
internal sealed record LobbyPart(bool Loaded, DuoRecord? Usual, LobbyRecord? Party, IReadOnlyList<LobbyMate> Mates);

// Champion is the one to draw them with: the one it goes best with together, or their most played. Known is whether
// ARAM Tracker follows them.
internal sealed record LobbyMate(
    string Name,
    bool Known,
    int? IconId,
    int? Level,
    string? Metal,
    int? Rank,
    ChampRef? Champion,
    LobbyRecord? Together,
    DuoRecord? Elsewhere,
    IReadOnlyList<PairPart> Pairs,
    LobbyTarget? Partners,
    string? Url);

internal sealed record PairPart(ChampRef Mine, ChampRef Theirs, int Games, int Wins);

// A champion to hope for in the next champion select. Counts is whether it's one of the few that count for the event.
internal sealed record HopeTile(ChampRef Champion, int Expected, int Games, int Wins, bool New, bool Counts);

// Guide and Style are the Shown champion's: the player's own, or another they're looking at.
internal sealed record PickPart(
    string TimerPhase,
    long EndsAt,
    int? Rerolls,
    bool BenchEnabled,
    ChampRef? Me,
    int MySkin,
    AdvicePart Advice,
    IReadOnlyList<CandidatePart> Candidates,
    IReadOnlyList<MemberPart> Team,
    ShapePart Shape,
    ChampRef? Shown,
    ChampionGuideResponse? Guide,
    StylePart? Style,
    bool InPoints,
    string? PatchNames,
    IReadOnlyList<string> Moves,
    string? EventName,
    ChampionHistoryPart? History = null);

// The player's own latest games on the champion whose build is shown, however long ago, so they can see what they built
// last time and how it went. Games and Wins are all of theirs on it in the mode; Loaded is false until ARAM Tracker
// has answered.
internal sealed record ChampionHistoryPart(ChampRef Champion, bool Loaded, int Games, int Wins, IReadOnlyList<GamePart> Recent);

// The build style that suits the team, and why: the build opens on it.
internal sealed record StylePart(string Key, string Reason);

internal sealed record AdvicePart(string Kind, ChampRef? Champion, string Headline, string Detail);

internal sealed record ReasonPart(string Text, int Tone);

// Expected is the points the champion should give, or null without the website's numbers. Score ranks them.
internal sealed record CandidatePart(
    ChampRef Champion,
    string Source,
    string? Owner,
    bool Available,
    double Score,
    int? Expected,
    IReadOnlyList<ReasonPart> Reasons,
    double? WinRate,
    int MyGames,
    int MyWins,
    bool Best);

// Kind is what they bring to the team: "front", "magic", "physical" or "mixed".
internal sealed record MemberPart(int CellId, bool IsMe, string? Name, ChampRef? Champion, int Skin, string? Kind, ScoutPart? Scout);

internal sealed record ShapePart(int Frontline, int Magic, int Physical, int Ranged, IReadOnlyList<string> Notes);

internal sealed record ScoutPart(
    string? Name, string? Url, int? Level, string? Metal, int Games, double? WinRate, int? Rank, int TogetherGames, int TogetherWins);

// While a game is played: the player's own build and goals. No scoreboard, the game has one.
internal sealed record PlayingPart(
    bool Started,
    double GameTime,
    ChampRef? Me,
    int MySkin,
    IReadOnlyList<int> Items,
    double? Gold,
    ChampionGuideResponse? Guide,
    StylePart? Style,
    IReadOnlyList<LiveGoalPart> Goals,
    string? EventName,
    IReadOnlyList<TierAugment>? Tiers = null,
    // The kinds of enemy team this one looks like from its champions (magic, physical, tanky), for the guide's
    // situational items. Healing and crowd control can't be told from champions, only from a game played.
    IReadOnlyList<string>? Facing = null,
    // The player's level and the points in each ability now, for the skill order's next point.
    SkillsNowPart? Skills = null,
    // The items the build guide names and every part they're built from, with their whole prices from Data Dragon: the
    // page works out what's left to pay for the next item, and what the gold the player has buys towards it.
    IReadOnlyList<RecipePart>? Recipes = null,
    // What the other team's items give them against physical and magic damage, once the game is under way.
    TheirItemsPart? Theirs = null);

internal sealed record SkillsNowPart(int Level, int Q, int W, int E, int R);

// An item's whole price and the items it's built from.
internal sealed record RecipePart(int Id, string Name, int Gold, IReadOnlyList<int> From);

// The armor and magic resist the other team's items add up to, all together and for each of them: what stands against
// physical and magic damage. From the items the game's scoreboard shows, added up, so nothing the game hides.
internal sealed record TheirItemsPart(int Armor, int MagicResist, IReadOnlyList<TheirPlayerPart> Players);

internal sealed record TheirPlayerPart(ChampRef Champion, int Armor, int MagicResist);

// One augment in the tier list of every augment of the mode, while it's open: its rating, and whether it's among the
// ones this champion's players take most.
internal sealed record TierAugment(int Id, string Name, string? Icon, string? Rarity, int? Rating, bool Yours, string? Text = null);

internal sealed record LiveGoalPart(string Name, string? Description, string Kind, double Have, double Need, string Note, string? Unit);

// Status is where the game is on its way to the website: reading, sending, counting, counted, riot (the website finds
// it by itself), otherAccount (played on one that isn't linked), notLinked, paused or untracked.
internal sealed record ResultPart(
    GamePart Game,
    string Mode,
    string ModeLabel,
    bool Pending,
    string Status,
    PlayerLine? Me,
    IReadOnlyList<PlayerLine> Players,
    IReadOnlyList<AugmentPart> Augments,
    IReadOnlyList<string> Highlights,
    GameEarnedResponse? Earned,
    CollectionCount? Collection = null);

// What a Mayhem game did for the augment collection: New taken for the first time, Taken of Total now.
internal sealed record CollectionCount(int New, int Taken, int Total);

internal sealed record PlayerLine(
    string? Name,
    int TeamId,
    ChampRef Champion,
    bool Win,
    int Kills,
    int Deaths,
    int Assists,
    long Damage,
    long DamageTaken,
    long Healing,
    long Gold,
    int Level,
    IReadOnlyList<int> Items,
    bool IsMe);

// New is an augment taken for the first time.
internal sealed record AugmentPart(string Name, string? Icon, string? Rarity, int Games, int? Rating, bool New = false);

// The champions page: every champion with the points to expect and its win rate in the mode, and the one opened. In a
// mode with augments, also the player's augment collection.
internal sealed record ChampionsPart(string? PatchNames, IReadOnlyList<ChampionListRow> Rows, ChampRef? Selected, ChampionGuideResponse? Guide, bool SiteOffered, CollectionPart? Collection = null);

// Every augment of the mode, and how many games the player has taken each in. While a game is played it isn't shown
// (InGame), so it can't steer a pick. Loaded is false until ARAM Tracker has answered.
internal sealed record CollectionPart(bool Loaded, bool InGame, int Taken, int Total, IReadOnlyList<CollectedAugment> Augments);

internal sealed record CollectedAugment(int Id, string Name, string? Icon, string? Rarity, int Games, DateTimeOffset? LastPlayedAt);

internal sealed record ChampionListRow(
    ChampRef Champion,
    IReadOnlyList<string> Tags,
    int Games,
    double? WinRate,
    int? Expected,
    int MyGames,
    int MyWins,
    int? MyAverage,
    bool Won,
    IReadOnlyList<string> Quests);
