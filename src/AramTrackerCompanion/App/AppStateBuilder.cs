using System.Globalization;
using AramTrackerCompanion.Account;
using AramTrackerCompanion.Api;
using AramTrackerCompanion.Game;
using AramTrackerCompanion.Insights;
using AramTrackerCompanion.Settings;
using AramTrackerCompanion.Tracking;
using AramTrackerCompanion.Updates;

namespace AramTrackerCompanion.App;

// Puts together what the window shows from every service. Called on each change. The website's numbers come through
// ISiteNumbers, which answers at once with what it has, and the pages that need more are only built while they're open.
// What a made-up client says only ever meets made-up numbers, so nothing from it reaches the website.
internal sealed class AppStateBuilder(
    SettingsService settings,
    AuthenticationService authentication,
    MatchTrackingService tracking,
    Outbox outbox,
    UploadService uploads,
    StartupService startup,
    UpdateService updates,
    GameSessionService game,
    ChampionCatalog catalog,
    ISiteNumbers numbers,
    Uri website,
    Func<bool> canInstallHere)
{
    // Games further apart than this aren't the same evening.
    private static readonly TimeSpan EveningGap = TimeSpan.FromHours(3);

    private const int LastGames = 12;

    // The player's own games on a champion that champion select shows.
    private const int RecentOnChampion = 3;

    private const int Hopes = 6;

    // A champion's win rate across the site is shown from this many games.
    private const int WinRateMinimumGames = 20;

    // Whether the client is a made-up one, for the build that's going on.
    private bool _demo;

    // The numbers that go with the made-up client, while one is in use.
    public ISiteNumbers? MadeUp { get; set; }


    // The page's modules this build has (AppPart.Extras).
    private static readonly IReadOnlyList<string> Extras = [];

    // The Discord status, for the settings: how it is with Discord, and what it says.
    public Discord.DiscordStatus? Discord { get; set; }


    // The highlights of the games the app watched.
    public MomentStore? Moments { get; set; }

    // Data Dragon's items: what's left to pay for the next item, and what the other team's items give them.
    public ItemCatalog? Items { get; set; }

    // Whether the player is looking through every augment for one they took.
    public bool AugmentPicker { get; set; }

    // The tier list of every augment is open.
    public bool AugmentTiers { get; set; }

    public PracticePart? Practice { get; set; }

    private ISiteNumbers Site => _demo && MadeUp is { } madeUp ? madeUp : numbers;

    public string? Notice { get; set; }

    public bool PairingBusy { get; set; }

    // Waiting for the player to confirm the connection on the website.
    public bool Connecting { get; set; }

    public string? PairingError { get; set; }

    public bool Docked { get; set; }

    // Over the game, on top of it.
    public bool Over { get; set; }

    public bool Maximized { get; set; }

    // Whether anyone sees the window. What's only there to look at isn't asked for while it's in the tray.
    public bool Shown { get; set; } = true;

    // The page that's open: "now", "race", "champions", "games", "game" or "settings".
    public string Page { get; set; } = "now";

    // The mode picked in the window. A game sets its own.
    public int? PickedQueue { get; set; }

    // The Riot account picked in the window, when it's another one than League is signed in to.
    public string? PickedAccount { get; set; }

    public int? ChampionId { get; set; }

    // The champion whose build is open in champion select, when it isn't the player's own.
    public int? ShownChampion { get; set; }

    private int _shownWith;

    public string RaceScope { get; set; } = "all";

    public string? OpenMatchId { get; set; }

    // The finished game the player has continued from, for a window that's built again.
    public string? SeenMatchId { get; set; }

    public ViewState Build()
    {
        var snapshot = game.Snapshot;
        _demo = snapshot.MadeUp;

        var context = new Context(snapshot, catalog.With(snapshot));
        var queueId = Queue(snapshot);
        var signedIn = RiotId(snapshot);
        var accounts = Site.Accounts(queueId)?.Accounts ?? [];
        var riotId = Viewed(snapshot, accounts);

        // The client's own games are the signed-in account's.
        var own = Same(riotId, signedIn);
        var games = Games(context, queueId, riotId, own);

        var pick = snapshot.InChampSelect ? Pick(context) : null;
        var playing = snapshot.InGame ? Playing(context) : null;
        var ended = Result(context, signedIn);
        var result = pick is null && playing is null && (own || riotId is null) ? ended : null;
        var now = Site.Now(queueId, riotId);
        var live = Site.Event(queueId, riotId);
        var opened = Page == "game" && OpenMatchId is { } matchId ? Opened(context, games, queueId, matchId, riotId) : null;
        var race = Page == "race" ? Site.Race(queueId, RaceScope, riotId) : null;

        // The minimal app shows how the sending goes and nothing more, so it doesn't ask ARAM Tracker about anyone else.
        var minimal = !_demo && settings.Read(s => s.Minimal);

        return new ViewState(
            pick is not null ? "pick" : playing is not null ? "playing" : result is not null ? "result" : "ready",
            new ModePart(queueId, Queues.Mode(queueId) ?? "aram", ShortMode(queueId)),
            new AppPart(
                AppInfo.Version,
                _demo,
                _demo ? Practice : null,
                settings.Read(s => s.BetaTester),
                settings.Read(s => s.WhatsNewVersion == AppInfo.Version && !s.WhatsNewSeen && !string.IsNullOrWhiteSpace(s.WhatsNewNotes)
                    ? new WhatsNewPart(AppInfo.Version, s.WhatsNewNotes!)
                    : null),
                updates.Ready?.Version,
                canInstallHere(),
                !_demo && !settings.Read(s => s.SetupCompleted),
                catalog.Version,
                Notice,
                PairingBusy,
                PairingError,
                Docked,
                Maximized,
                SeenMatchId,
                Over,
                Connecting,
                minimal,
                Extras),
            new AccountPart(
                authentication.IsLinked || _demo,
                settings.Read(s => s.LinkedAccounts.ToList()),
                Tiles(accounts, riotId, signedIn),
                authentication.ServerStatus switch
                {
                    ServerStatus.Online => "online",
                    ServerStatus.Unreachable => "unreachable",
                    _ => "unknown",
                },
                Site.MonthOffered,
                authentication.IsLinked,
                website.AbsoluteUri,
                new Uri(website, "/settings?tab=companion").AbsoluteUri,
                _demo || !authentication.IsLinked ? null : Unlinked(signedIn, settings.Read(s => s.LinkedAccounts.ToList()))),
            new SendingPart(
                tracking.IsRunning || _demo,
                _demo || settings.Read(s => s.AcceptedQueues.Contains(Queues.Aram)),
                outbox.Count,
                uploads.WaitingCount,
                settings.Read(s => s.LastUploadAt),
                settings.Read(s => s.LastUploadProblem)),
            new SettingsPart(
                startup.IsEnabled,
                settings.Read(s => s.CloseToTray),
                settings.Read(s => s.InstallUpdatesAutomatically),
                settings.Read(s => s.OpenOnChampSelect),
                settings.Read(s => s.DockBesideClient),
                settings.Read(s => s.HideInGame),
                settings.Read(s => s.NotifyGames),
                settings.Read(s => s.NotifyNews),
                settings.Read(s => s.Motion),
                settings.Read(s => s.OverGame),
                settings.Read(s => s.OverGameKeys),
                settings.Read(s => s.DiscordStatus),
                settings.Read(s => s.HiddenPanels.ToList()),
                settings.Read(s => s.LoosePanels.ToList()),
                settings.Read(s => s.HiddenOverPanels.ToList()),
                settings.Read(s => s.OverOpacity),
                settings.Read(s => s.OverSolidWhenUsed),
                settings.Read(s => s.AugmentRatings),
                settings.Read(s => s.DiscordChampion),
                settings.Read(s => s.DiscordScore),
                settings.Read(s => s.DiscordPlace),
                settings.Read(s => s.DiscordEvening),
                settings.Read(s => s.DiscordParty),
                settings.Read(s => s.DiscordButton),
                Discord is { } discord ? new DiscordPart(discord.Connection.ToString().ToLowerInvariant(), discord.Preview) : null),
            new LeaguePart(
                snapshot.Status switch
                {
                    LeagueStatus.Connected => "connected",
                    LeagueStatus.Connecting => "connecting",
                    _ => "notRunning",
                },
                snapshot.Phase,
                snapshot.QueueId,
                snapshot.Summoner is { } summoner ? new SummonerPart(summoner.GameName, summoner.TagLine, summoner.ProfileIconId) : null),
            now,
            Site.Progress(queueId, riotId),
            WithFade(Evening(games), queueId, riotId),
            !minimal && Shown && Page == "now" && pick is null && playing is null ? Friends(context, queueId) : null,
            !minimal && Page == "now" && snapshot.InLobby ? Lobby(context, queueId) : null,
            live,
            Hope(context, queueId, riotId, live?.Live),
            pick,
            playing,
            result,
            result is null && ended is { Pending: false, Mode: not "other" } ? ended with { Players = [], Augments = [], Highlights = [] } : null,
            opened,
            race,
            Page is "games" or "game" ? games : null,
            Page == "champions" ? Champions(context, queueId, riotId) : null,
            Names(context, now?.Player?.ChampionId, now?.Month?.Rows, race?.Rows, live?.Live?.Rows, live?.Live?.Around, result?.Earned?.Race?.Rows, opened?.Earned?.Race?.Rows));
    }

    private static List<ChampRef> Names(Context context, int? mine, params List<RaceRow>?[] rows) =>
        [.. rows.SelectMany(list => list ?? []).Select(row => row.ChampionId).Append(mine).OfType<int>().Distinct().Select(context.Ref)];

    // Whose numbers the window shows: the account signed in to League, or the one picked between games. An account ARAM
    // Tracker doesn't know gets the owner's main one, which is what null asks for.
    private string? Viewed(GameSnapshot snapshot, List<AccountRow> accounts)
    {
        var signedIn = RiotId(snapshot);

        if (PickedAccount is { } picked && !snapshot.InChampSelect && !snapshot.InGame && accounts.Find(a => Same(a.RiotId, picked)) is { } row)
        {
            return row.RiotId;
        }

        // With one account there's nothing to mix up, so it counts as that one even right after a new Riot ID.
        return accounts.Count < 2 || accounts.Exists(a => Same(a.RiotId, signedIn)) ? signedIn : null;
    }

    private static List<AccountTile> Tiles(List<AccountRow> accounts, string? viewed, string? signedIn)
    {
        var shown = accounts.Find(a => Same(a.RiotId, viewed)) ?? accounts.Find(a => a.Main) ?? accounts.FirstOrDefault();
        return [.. accounts.Select(a => new AccountTile(a.RiotId, a.Main, Same(a.RiotId, signedIn), a == shown, a.IconId, a.Level, a.Metal, a.Points, a.Games, a.Rank))];
    }

    // The friends in the lobby. Those whose name the client hasn't given yet join a moment later.
    private LobbyPart? Lobby(Context context, int queueId)
    {
        var snapshot = context.Snapshot;
        var people = snapshot.Lobby
            .Select(m => (Member: m, Name: m.IsMe && snapshot.Summoner is { } me ? (me.GameName, me.TagLine) : m.GameName is { } name ? (name, m.TagLine ?? "") : snapshot.Names.GetValueOrDefault(m.Puuid)))
            .Where(p => p.Name.Item1 is { Length: > 0 })
            .ToList();
        var mates = people.Where(p => !p.Member.IsMe).ToList();

        if (mates.Count == 0 || people.Count == mates.Count)
        {
            return null;
        }

        var answer = Site.Lobby(queueId, [.. people.Select(p => new ScoutAsk(p.Name.Item1, p.Name.Item2, null))]);
        var known = (answer?.Players ?? []).DistinctBy(p => Key(p.GameName ?? "", p.TagLine ?? "")).ToDictionary(p => Key(p.GameName ?? "", p.TagLine ?? ""));

        return new LobbyPart(answer is not null, answer?.Usual, answer?.Party, [.. mates.Select(p =>
        {
            var mate = known.GetValueOrDefault(Key(p.Name.Item1, p.Name.Item2));
            var pairs = (mate?.Pairs ?? []).Select(pair => new PairPart(context.Ref(pair.Mine), context.Ref(pair.Theirs), pair.Games, pair.Wins)).ToList();
            var champion = pairs.FirstOrDefault()?.Theirs ?? (mate?.Top is [var top, ..] ? context.Ref(top.Id) : null);

            return new LobbyMate(p.Name.Item1, mate?.Found ?? false, mate?.ProfileIconId ?? p.Member.IconId, mate?.Level, mate?.Metal, mate?.Rank, champion, mate?.Together, mate?.Elsewhere, pairs, mate?.Partners, mate?.Url);
        })]);
    }

    private static bool Same(string? one, string? other) => string.Equals(Plain(one), Plain(other), StringComparison.Ordinal);

    private static string? Plain(string? riotId) => riotId?.Replace(" ", "", StringComparison.Ordinal).ToLowerInvariant();

    // The players the owner follows who played lately, each with what the League client says they're doing when they're
    // one of its friends, and the client's other friends who are in ARAM or Mayhem right now. Who's playing is only ever
    // the client's, which shows it anyway: the website doesn't tell followers that.
    private FriendsPart? Friends(Context context, int queueId)
    {
        var site = Site.Friends(queueId);
        var league = context.Snapshot.FriendsPlaying;

        if (site is null && league.Count == 0)
        {
            return null;
        }

        var matched = new HashSet<string>();

        // The website names a player who hides their tag without it.
        FriendNowPart? NowOf(string name)
        {
            var friend = league.FirstOrDefault(f => name.Contains('#', StringComparison.Ordinal) ? Same($"{f.GameName}#{f.TagLine}", name) : Same(f.GameName, name));

            if (friend is null)
            {
                return null;
            }

            matched.Add(friend.Key);
            return FriendNow(context, friend);
        }

        var friends = (site?.Friends ?? []).Select(f => new FriendPart(
            f.Id,
            f.Name,
            f.IconId,
            f.Level,
            f.Metal,
            f.OnNow,
            f.LastPlayedAt,
            f.Wins,
            f.Points,
            [.. (f.Games ?? []).Select(g => new FriendGamePart(g.MatchId, context.Ref(g.ChampionId), g.Win, g.Points))],
            f.Url,
            NowOf(f.Name))).ToList();

        return new FriendsPart(site?.Following ?? 0, friends, [.. league.Where(f => !matched.Contains(f.Key)).Select(f => FriendNow(context, f))]);
    }

    private static FriendNowPart FriendNow(Context context, LeagueFriend friend) => new(
        friend.Key,
        friend.GameName,
        friend.IconId,
        friend.Status,
        Queues.Mode(friend.QueueId) ?? "aram",
        friend.ChampionId is { } championId ? context.Ref(championId) : null,
        friend.Since);

    // The games in a mode, newest first: the client's own list, which has a game the moment it ends, with what each
    // scored from the website, and the website's older ones after them.
    private List<GamePart> Games(Context context, int queueId, string? riotId, bool own)
    {
        var counted = (Site.Games(queueId, riotId)?.Games ?? []).DistinctBy(g => g.MatchId).ToDictionary(g => g.MatchId);
        var games = new List<GamePart>();

        foreach (var recent in own ? context.Snapshot.RecentGames.Where(g => g.QueueId == queueId) : [])
        {
            counted.Remove(recent.MatchId, out var known);
            games.Add(new GamePart(
                recent.MatchId,
                context.Ref(recent.ChampionId),
                recent.Win,
                recent.Remake,
                recent.Kills,
                recent.Deaths,
                recent.Assists,
                recent.Damage,
                recent.DurationSeconds,
                recent.StartedAt,
                known?.Points,
                known?.Items ?? [],
                known?.Augments ?? [],
                known?.Multikill,
                known?.Url,
                MomentsOf(recent.MatchId)));
        }

        games.AddRange(counted.Values.Select(g => FromSite(context, g)));

        return [.. games.OrderByDescending(g => g.At)];
    }

    // One of the player's games as the website has it.
    private GamePart FromSite(Context context, SiteGame game) => new(
        game.MatchId,
        context.Ref(game.ChampionId),
        game.Win,
        game.Remake,
        game.Kills,
        game.Deaths,
        game.Assists,
        game.Damage,
        game.Duration,
        game.PlayedAt.ToUnixTimeMilliseconds(),
        game.Points,
        game.Items ?? [],
        game.Augments ?? [],
        game.Multikill,
        game.Url,
        MomentsOf(game.MatchId));

    private IReadOnlyList<Moment>? MomentsOf(string matchId) => Moments?.For(matchId) is { Count: > 0 } moments ? moments : null;

    // The evening with the line about how evenings tend to go, when it's the moment for one.
    private EveningPart WithFade(EveningPart evening, int queueId, string? riotId) =>
        Fade(evening, () => Site.Evenings(queueId, riotId)?.Fade) is { } fade ? evening with { Fade = fade } : evening;

    // Only during an evening, after two games lost in a row, with the next game at or past where the player's evenings
    // tend to dip. The website is only asked then.
    internal static EveningFadePart? Fade(EveningPart evening, Func<EveningFade?> fade)
    {
        var played = evening.Games.Where(g => !g.Remake).ToList();

        if (!evening.Live || played.Count < 2 || played[^1].Win || played[^2].Win || fade() is not { } dip || played.Count < dip.FromGame - 1)
        {
            return null;
        }

        return new EveningFadePart(dip.FromGame, dip.Before, dip.After, dip.Evenings);
    }

    // The run of games going on, without a long break in it, oldest first. When none is, the last few whenever they were.
    internal static EveningPart Evening(IReadOnlyList<GamePart> newestFirst)
    {
        var latest = newestFirst.FirstOrDefault(g => !g.Remake);
        var live = latest is not null && DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - Ended(latest) < EveningGap.TotalMilliseconds;
        var evening = new List<GamePart>();

        foreach (var played in newestFirst.Where(g => !g.Remake))
        {
            if (live ? evening.Count > 0 && evening[^1].At - Ended(played) > EveningGap.TotalMilliseconds : evening.Count == LastGames)
            {
                break;
            }

            evening.Add(played);
        }

        evening.Reverse();
        var counted = evening.Where(g => g.Points is not null).ToList();

        return new EveningPart(
            live,
            evening,
            evening.Count(g => g.Win),
            evening.Count(g => !g.Win),
            counted.Count == 0 ? null : counted.Sum(g => g.Points),
            evening.Count - counted.Count);
    }

    private static long Ended(GamePart game) => game.At + (game.Duration * 1000L);

    // The champions worth hoping for: the most points, of the ones the player can be given.
    // While an event only counts some champions, those come first.
    private List<HopeTile> Hope(Context context, int queueId, string? riotId, EventStanding? live)
    {
        var pool = context.Snapshot.Pool;

        return [.. (Site.Picks(queueId, riotId)?.Picks ?? [])
            .Where(p => (pool is null || pool.Contains(p.Id)) && context.Champions.ContainsKey(p.Id))
            .Select(p => new HopeTile(context.Ref(p.Id), p.Expected, p.Games, p.Wins, !p.Won, IsPicky(live) && EventCounts(live, context.Champions[p.Id])))
            .OrderByDescending(h => h.Counts)
            .Take(Hopes)];
    }

    private ChampionsPart Champions(Context context, int queueId, string? riotId)
    {
        var table = Site.Champions(queueId);
        var live = Site.Event(queueId, riotId)?.Live;
        var rows = (table?.Champions ?? []).DistinctBy(row => row.Id).ToDictionary(row => row.Id);
        var picks = (Site.Picks(queueId, riotId)?.Picks ?? []).DistinctBy(p => p.Id).ToDictionary(p => p.Id);
        var selected = ChampionId is { } id && context.Champions.ContainsKey(id) ? context.Ref(id) : null;

        return new ChampionsPart(
            PatchNames(table),
            [.. context.Champions.Values.OrderBy(champion => champion.Name, StringComparer.OrdinalIgnoreCase).Select(champion =>
            {
                var row = rows.GetValueOrDefault(champion.Id);
                var mine = picks.GetValueOrDefault(champion.Id);

                return new ChampionListRow(
                    context.Ref(champion.Id),
                    champion.Tags,
                    row?.Games ?? 0,
                    row is { Games: > 0 } ? Math.Round(row.Wins * 100.0 / row.Games, 1) : null,
                    mine?.Expected,
                    mine?.Games ?? 0,
                    mine?.Wins ?? 0,
                    mine?.Average,
                    mine?.Won ?? false,
                    IsPicky(live) && EventCounts(live, champion) ? [live!.Name, .. mine?.Quests ?? []] : mine?.Quests ?? []);
            })],
            selected,
            selected is null ? null : Site.Guide(queueId, selected.Id),
            _demo || (Site.Offered && authentication.IsLinked),
            Collection(context.Snapshot, queueId, riotId));
    }

    // Every augment of the mode with how many games the player took each in. Not while a game is played: a list of the
    // ones they've never taken could steer a pick, and the app never says which to take.
    private CollectionPart? Collection(GameSnapshot snapshot, int queueId, string? riotId)
    {
        if (queueId != Queues.Mayhem)
        {
            return null;
        }

        if (snapshot.InGame)
        {
            return new CollectionPart(true, true, 0, 0, []);
        }

        var all = (Site.Augments(queueId)?.Augments ?? []).DistinctBy(a => a.Id).ToList();
        var mine = Site.MyAugments(queueId, riotId);
        var taken = (mine?.Augments ?? []).DistinctBy(a => a.Id).ToDictionary(a => a.Id);
        var list = all.Select(a => new CollectedAugment(a.Id, a.Name, a.Icon, a.Rarity, taken.GetValueOrDefault(a.Id)?.Games ?? 0, taken.GetValueOrDefault(a.Id)?.LastPlayedAt)).ToList();

        return new CollectionPart(mine is not null && all.Count > 0, false, list.Count(a => a.Games > 0), list.Count, list);
    }

    // The player's latest games on a champion, however long ago: what they built last time, and how it went.
    private ChampionHistoryPart History(Context context, int queueId, string? riotId, int championId, MyChampionsResponse? mine)
    {
        var answer = Site.ChampionGames(queueId, riotId, championId);
        var all = mine?.Champions?.FirstOrDefault(c => c.Id == championId);
        // A website from before "champion" answers with the latest games: only this champion's are kept.
        var recent = (answer?.Games ?? []).Where(g => g.ChampionId == championId && !g.Remake).Take(RecentOnChampion).Select(g => FromSite(context, g)).ToList();

        return new ChampionHistoryPart(context.Ref(championId), answer is not null, all?.Games ?? recent.Count, all?.Wins ?? recent.Count(g => g.Win), recent);
    }

    private PickPart Pick(Context context)
    {
        var snapshot = context.Snapshot;
        var session = snapshot.ChampSelect!;
        var queueId = snapshot.QueueId ?? Queues.Aram;
        var tracked = Queues.IsTracked(queueId);
        var riotId = RiotId(snapshot);
        var table = tracked ? Site.Champions(queueId) : null;
        var mine = tracked ? Site.Mine(queueId) : null;
        var progress = tracked ? Site.Progress(queueId, riotId) : null;
        var live = LiveEvent(queueId, riotId, progress);
        var expected = (tracked ? Site.Picks(queueId, riotId)?.Picks : null)?.DistinctBy(p => p.Id).ToDictionary(p => p.Id, p => p.Expected);

        var suggestions = SuggestionEngine.Suggest(new SuggestionInput
        {
            Session = session,
            Goals = [.. IsPicky(live) && live!.Joined ? (live.Classes ?? []).Select(tag => new Goal(live.Name, tag, SuggestionEngine.EventWeight)) : [], .. Goals(progress)],
            Champions = context.Champions,
            ModeLabel = ShortMode(queueId),
            Expected = expected,
            Population = table?.Champions?.DistinctBy(row => row.Id).ToDictionary(row => row.Id, row => new PlayRecord(row.Games, row.Wins)),
            // No games in the mode on the website: mastery says more than an empty record.
            Personal = mine?.Champions is { Count: > 0 } rows ? rows.DistinctBy(row => row.Id).ToDictionary(row => row.Id, row => new PlayRecord(row.Games, row.Wins)) : null,
            Mastery = snapshot.Mastery,
            Pickable = snapshot.Pickable,
            Offered = snapshot.Offered,
            Pool = snapshot.Pool,
        });

        var advised = suggestions.Advice.Kind is AdviceKind.Swap or AdviceKind.Trade or AdviceKind.Choose ? suggestions.Advice.ChampionId : null;
        var team = session.MyTeam.OrderBy(m => m.CellId).ToList();

        var candidates = suggestions.Candidates.Select(c => new CandidatePart(
            context.Ref(c.ChampionId),
            c.Source switch
            {
                CandidateSource.Current => "current",
                CandidateSource.Bench => "bench",
                CandidateSource.Offer => "offer",
                _ => "teammate",
            },
            c.OwnerCellId is { } cell && team.FirstOrDefault(m => m.CellId == cell) is { } owner ? Name(context, owner)?.GameName : null,
            c.Available,
            c.Score,
            expected is not null && expected.TryGetValue(c.ChampionId, out var points) ? points : null,
            [.. c.Reasons.Select(reason => new ReasonPart(reason.Text, reason.Tone))],
            c.PopulationGames >= WinRateMinimumGames ? c.PopulationWinRate : null,
            c.MyGames,
            (int)Math.Round(c.MyGames * (c.MyWinRate ?? 0) / 100),
            c.ChampionId == advised || (advised is null && c.Source == CandidateSource.Current))).ToList();

        // By name only: champions change with every swap, and each change would be another question to the website.
        var asks = new List<ScoutAsk>();

        foreach (var member in team)
        {
            if (Name(context, member) is { } name)
            {
                asks.Add(new ScoutAsk(name.GameName, name.TagLine, null));
            }
        }

        var scouted = tracked ? Scouted(queueId, asks) : [];
        var me = session.Me;
        var mineId = me?.ChampionId ?? 0;

        // Back to the player's own build once they have another champion, or the one they looked at is gone.
        if (_shownWith != mineId || !candidates.Exists(c => c.Champion.Id == ShownChampion))
        {
            _shownWith = mineId;
            ShownChampion = null;
        }

        // Without a champion yet, the one offered that stands out, or the first offered (Mayhem): its build is the one to read.
        var offered = suggestions.Candidates.Where(c => c.Source == CandidateSource.Offer).Select(c => c.ChampionId).ToList();
        var shownId = ShownChampion ?? (mineId > 0 ? mineId : advised is { } pick && offered.Contains(pick) ? pick : offered.FirstOrDefault());
        var guide = tracked && shownId > 0 ? Site.Guide(queueId, shownId) : null;
        var others = session.MyTeam.Where(m => !m.IsMe && m.ChampionId != shownId).Select(m => m.ChampionId)
            .Concat(session.MyTeam.Any(m => !m.IsMe && m.ChampionId == shownId) ? [mineId] : []);
        var myInfo = me is { ChampionId: > 0 } ? context.Champions.GetValueOrDefault(me.ChampionId) : null;

        return new PickPart(
            session.TimerPhase,
            session.TimerEndsAt,
            session.RerollsRemaining,
            session.BenchEnabled,
            me is { ChampionId: > 0 } ? context.Ref(me.ChampionId) : null,
            me is null ? 0 : me.SkinId % 1000,
            new AdvicePart(
                suggestions.Advice.Kind.ToString().ToLowerInvariant(),
                suggestions.Advice.ChampionId is { } adviceId ? context.Ref(adviceId) : null,
                suggestions.Advice.Headline,
                suggestions.Advice.Detail),
            candidates,
            [.. team.Select(member =>
            {
                var name = Name(context, member);
                return new MemberPart(
                    member.CellId,
                    member.IsMe,
                    name?.GameName,
                    member.ChampionId > 0 ? context.Ref(member.ChampionId) : null,
                    member.SkinId % 1000,
                    context.Champions.GetValueOrDefault(member.ChampionId) is { } info ? Kind(info) : null,
                    name is { } n ? scouted.GetValueOrDefault(Key(n.GameName, n.TagLine)) : null);
            })],
            new ShapePart(suggestions.Team.Frontline, suggestions.Team.Magic, suggestions.Team.Physical, suggestions.Team.Ranged, suggestions.Team.Notes),
            shownId > 0 ? context.Ref(shownId) : null,
            guide,
            StyleFor(guide, others, context),
            expected is { Count: > 0 },
            PatchNames(table),
            [.. GoalTracker.MovedBy(progress, myInfo).Select(g => g.Kind == "mission" && g.Set is not null ? $"{g.Set}: {g.Name}" : g.Name)],
            EventCounts(live, myInfo) ? live!.Name : null,
            tracked && shownId > 0 ? History(context, queueId, riotId, shownId, mine) : null);
    }

    private static string Kind(ChampionInfo champion) => champion.IsFrontline ? "front" : champion.Damage switch
    {
        DamageKind.Magic => "magic",
        DamageKind.Physical => "physical",
        _ => "mixed",
    };

    private PlayingPart Playing(Context context)
    {
        var snapshot = context.Snapshot;
        var queueId = snapshot.QueueId ?? Queues.Aram;
        var tracked = Queues.IsTracked(queueId);
        var live = snapshot.Live?.Me;
        var loading = snapshot.GamePlayers.FirstOrDefault(p => p.IsMe);
        var me = live is not null ? context.RefByAlias(live.ChampionAlias, live.ChampionName)
            : loading is { ChampionId: > 0 } ? context.Ref(loading.ChampionId)
            : null;

        // A champion the game names that the app doesn't know yet still has its id from the client.
        if (me is { Id: 0 } && loading is { ChampionId: > 0 })
        {
            me = me with { Id = loading.ChampionId };
        }
        var info = me is null ? null : context.Champions.GetValueOrDefault(me.Id);
        var guide = tracked && me is { Id: > 0 } ? Site.Guide(queueId, me.Id) : null;
        var progress = tracked ? Site.Progress(queueId, RiotId(snapshot)) : null;
        var current = LiveEvent(queueId, RiotId(snapshot), progress);

        var allies = live is not null
            ? snapshot.Live!.Players.Where(p => !p.IsMe && p.Team == live.Team).Select(p => context.RefByAlias(p.ChampionAlias, p.ChampionName)?.Id ?? 0)
            : snapshot.GamePlayers.Where(p => !p.IsMe && p.TeamId == loading?.TeamId).Select(p => p.ChampionId);
        var enemies = live is not null
            ? snapshot.Live!.Players.Where(p => p.Team != live.Team).Select(p => context.RefByAlias(p.ChampionAlias, p.ChampionName)?.Id ?? 0)
            : snapshot.GamePlayers.Where(p => loading is not null && p.TeamId != loading.TeamId).Select(p => p.ChampionId);
        var teamKills = live is null ? 0 : snapshot.Live!.Players.Where(p => p.Team == live.Team).Sum(p => p.Kills);
        var owned = live?.Items.Select(i => i.Id).ToList() ?? [];
        var theirs = live is not null && Items is { Items.Count: > 0 } items
            ? Theirs(snapshot.Live!.Players.Where(p => p.Team != live.Team).Select(p => (context.RefByAlias(p.ChampionAlias, p.ChampionName) ?? new ChampRef(0, p.ChampionAlias ?? "", p.ChampionName), p.Items)), items.Find)
            : null;

        return new PlayingPart(
            snapshot.Live is not null,
            snapshot.Live?.GameTime ?? 0,
            me,
            live?.SkinId ?? loading?.SkinIndex ?? 0,
            owned,
            snapshot.Live?.MyGold,
            guide,
            StyleFor(guide, allies, context),
            [.. GoalTracker.Live(progress, info, live, teamKills, achievements: GoalTracker.Achievements(tracked ? Site.LiveAchievements(queueId, RiotId(snapshot)) : null)).Select(g => new LiveGoalPart(g.Name, g.Description, g.Kind, g.Have, g.Need, g.Note, g.Unit))],
            EventCounts(current, info) ? current!.Name : null,
            AugmentTiers && queueId == Queues.Mayhem && settings.Read(s => s.AugmentRatings) ? Tiers(queueId, guide) : null,
            Facing([.. enemies], context.Champions),
            snapshot.Live?.MyAbilities is { } points && live is not null ? new SkillsNowPart(live.Level, points.Q, points.W, points.E, points.R) : null,
            Recipes(guide, Items),
            theirs);
    }

    // Every item the build guide names, with every item it's built from, from Data Dragon. Empty without either.
    internal static List<RecipePart> Recipes(ChampionGuideResponse? guide, ItemCatalog? items)
    {
        if (guide is null || items is null)
        {
            return [];
        }

        var named = (guide.Sets ?? []).SelectMany(set => set.Places ?? []).SelectMany(place => place.Options ?? []).Select(option => option.Id)
            .Concat((guide.Styles ?? []).SelectMany(style => style.Builds ?? []).Concat(guide.Builds ?? []).SelectMany(build => build.Items ?? []).Select(item => item.Id))
            .Where(id => id is > 0 and < int.MaxValue)
            .Select(id => (int)id);

        return [.. items.WithParts(named).Select(item => new RecipePart(item.Id, item.Name, item.Gold, item.From))];
    }

    // What the other team's items give each of them against physical and magic damage, and all together. An item
    // Data Dragon doesn't know gives nothing.
    internal static TheirItemsPart? Theirs(IEnumerable<(ChampRef Champion, IReadOnlyList<LiveItem> Items)> enemies, Func<int, ItemInfo?> find)
    {
        var players = enemies
            .Select(enemy => new TheirPlayerPart(
                enemy.Champion,
                enemy.Items.Sum(item => find(item.Id)?.Armor ?? 0),
                enemy.Items.Sum(item => find(item.Id)?.MagicResist ?? 0)))
            .ToList();

        return players.Count == 0 ? null : new TheirItemsPart(players.Sum(p => p.Armor), players.Sum(p => p.MagicResist), players);
    }

    // The kinds of team the enemies look like from their champions, as the website's situations name them: three or
    // more dealing magic or physical damage, two or more tanks.
    internal static IReadOnlyList<string> Facing(IReadOnlyList<int> enemies, IReadOnlyDictionary<int, ChampionInfo> champions)
    {
        var known = enemies.Select(id => champions.GetValueOrDefault(id)).OfType<ChampionInfo>().ToList();
        var kinds = new List<string>();

        if (known.Count(c => c.Damage == DamageKind.Magic) >= 3)
        {
            kinds.Add("magic");
        }

        if (known.Count(c => c.Damage == DamageKind.Physical) >= 3)
        {
            kinds.Add("physical");
        }

        if (known.Count(c => c.Tags.Contains("Tank")) >= 2)
        {
            kinds.Add("tanky");
        }

        return kinds;
    }

    // Every augment of the mode with its rating, while the tier list is open. The ones this champion's players take
    // most are marked, from the champion's guide. Empty, not null, while the website hasn't given them (yet): the list
    // still opens, to say so, instead of the button doing nothing.
    private List<TierAugment> Tiers(int queueId, ChampionGuideResponse? guide)
    {
        var all = Site.Augments(queueId)?.Augments ?? [];
        var yours = (guide?.Augments ?? []).Select(a => a.Id).ToHashSet();

        return [.. all.Select(a => new TierAugment(a.Id, a.Name, a.Icon, a.Rarity, a.Rating, yours.Contains(a.Id), a.Text))];
    }


    // The game that just ended.
    private ResultPart? Result(Context context, string? riotId)
    {
        var snapshot = context.Snapshot;

        if (snapshot.PostGame is { } ended && (snapshot.PendingGameId is null || snapshot.PendingGameId == ended.GameId))
        {
            return Whole(context, ended, null, riotId);
        }

        if (snapshot.PendingGameId is not { } pendingId)
        {
            return null;
        }

        var played = snapshot.Live?.Me;
        var champion = played is null ? null : context.RefByAlias(played.ChampionAlias, played.ChampionName);

        return new ResultPart(
            new GamePart(
                $"pending-{pendingId}",
                champion ?? new ChampRef(0, "", ""),
                false,
                false,
                played?.Kills ?? 0,
                played?.Deaths ?? 0,
                played?.Assists ?? 0,
                0,
                (int)(snapshot.Live?.GameTime ?? 0),
                DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                null,
                [],
                [],
                null,
                null,
                snapshot.Live?.Moments is { Count: > 0 } moments ? moments : null),
            Queues.Mode(snapshot.QueueId) ?? "other",
            ShortMode(snapshot.QueueId),
            true,
            "reading",
            null,
            [],
            [],
            [],
            null);
    }

    // A game opened from the list. The client has all ten players of a recent one; an older one is what the website knows.
    private ResultPart? Opened(Context context, List<GamePart> games, int queueId, string matchId, string? riotId)
    {
        var known = games.FirstOrDefault(g => g.MatchId == matchId);
        var full = new[] { context.Snapshot.PostGame, context.Snapshot.Opened }.FirstOrDefault(g => g?.MatchId == matchId);

        if (full is not null)
        {
            return Whole(context, full, known, riotId);
        }

        return known is null ? null : new ResultPart(
            known,
            Queues.Mode(queueId) ?? "other",
            ShortMode(queueId),
            false,
            known.Points is null ? "counting" : "counted",
            null,
            [],
            [.. known.Augments.Select(a => new AugmentPart(a.Name, a.Icon, a.Rarity, 0, null))],
            [],
            Site.GameEarned(matchId, riotId));
    }

    private ResultPart Whole(Context context, PostGameInfo ended, GamePart? known, string? riotId)
    {
        var tracked = Queues.IsTracked(ended.QueueId);
        var players = ended.Players.Select(p => new PlayerLine(
            p.GameName,
            p.TeamId,
            context.Ref(p.ChampionId),
            p.Win,
            p.Kills,
            p.Deaths,
            p.Assists,
            p.Damage,
            p.DamageTaken,
            p.Healing,
            p.Gold,
            p.Level,
            p.Items,
            p.IsMe)).ToList();
        var me = players.FirstOrDefault(p => p.IsMe);
        var earned = tracked ? Site.GameEarned(ended.MatchId, riotId) : null;
        var guide = me is not null && tracked ? Site.Guide(ended.QueueId, me.Champion.Id) : null;

        var firsts = earned?.Augments?.New ?? [];
        var augments = ended.Me?.Augments.Select(id =>
        {
            var info = context.Snapshot.Augments.GetValueOrDefault(id);
            var stats = guide?.Augments?.FirstOrDefault(a => a.Id == id);

            return new AugmentPart(
                info?.Name is { Length: > 0 } name ? name : stats?.Name ?? $"Augment {id}",
                info?.Icon ?? stats?.Icon,
                info?.Rarity ?? stats?.Rarity,
                stats?.Games ?? 0,
                stats?.Rating,
                firsts.Contains(id));
        }).ToList() ?? [];
        var total = earned?.Augments is null ? 0 : Site.Augments(ended.QueueId)?.Augments?.Count ?? 0;

        return new ResultPart(
            new GamePart(
                ended.MatchId,
                me?.Champion ?? new ChampRef(0, "", ""),
                me?.Win ?? false,
                ended.Remake || ended.DurationSeconds is > 0 and < 240,
                me?.Kills ?? 0,
                me?.Deaths ?? 0,
                me?.Assists ?? 0,
                me?.Damage ?? 0,
                ended.DurationSeconds,
                ended.StartedAt,
                earned?.Points ?? known?.Points,
                [.. (me?.Items ?? []).Select(id => (long)id)],
                known?.Augments ?? [],
                known?.Multikill,
                tracked && !_demo ? MatchUrl(ended.QueueId, ended.MatchId) : null,
                MomentsOf(ended.MatchId)),
            Queues.Mode(ended.QueueId) ?? "other",
            ShortMode(ended.QueueId),
            false,
            Status(ended, earned),
            me,
            players,
            augments,
            Highlights(players, me),
            earned,
            earned?.Augments is { } collection && total > 0 ? new CollectionCount(collection.New?.Count ?? 0, collection.Taken, Math.Max(total, collection.Taken)) : null);
    }

    // Where a finished game is on its way to the website.
    private string Status(PostGameInfo ended, GameEarnedResponse? earned)
    {
        // Nothing is counted from a remake, so there's nothing to wait for.
        if (Queues.IsTracked(ended.QueueId) && (ended.Remake || ended.DurationSeconds is > 0 and < 240))
        {
            return "remake";
        }

        if (earned is { Counted: true })
        {
            return "counted";
        }

        if (_demo)
        {
            return "counting";
        }

        if (!Queues.IsTracked(ended.QueueId))
        {
            return "untracked";
        }

        if (!authentication.IsLinked)
        {
            return "notLinked";
        }

        if (outbox.Contains(ended.MatchId))
        {
            return "sending";
        }

        if (uploads.IsHeld(ended.MatchId))
        {
            return "otherAccount";
        }

        // Riot has ARAM games, so the website finds them by itself when the companion doesn't tell it.
        if (ended.QueueId == Queues.Aram && (!tracking.IsRunning || !settings.Read(s => s.AcceptedQueues.Contains(Queues.Aram))))
        {
            return "riot";
        }

        return settings.IsProcessed(ended.MatchId) ? "counting" : tracking.IsRunning ? "reading" : "paused";
    }

    private static StylePart? StyleFor(ChampionGuideResponse? guide, IEnumerable<int> teammates, Context context)
    {
        if (guide?.Styles is not { Count: > 1 } styles)
        {
            return null;
        }

        var others = teammates.Where(id => id > 0).Select(id => context.Champions.GetValueOrDefault(id)).OfType<ChampionInfo>().ToList();
        return SuggestionEngine.Style([.. styles.Select(style => (style.Key, style.Share))], others) is { } pick ? new StylePart(pick.Key, pick.Reason) : null;
    }

    // Whether a game on this champion counts for the live event: its classes and champions, when it names any.
    private static bool EventCounts(EventStanding? live, ChampionInfo? champion) =>
        live is not null
        && (live.Classes is not { Count: > 0 } classes || (champion is not null && champion.Tags.Any(tag => classes.Contains(tag, StringComparer.OrdinalIgnoreCase))))
        && (live.ChampionIds is not { Count: > 0 } ids || (champion is not null && ids.Contains(champion.Id)));

    // Whether only some champions count for the event, so it matters which one the player gets.
    private static bool IsPicky(EventStanding? live) => live is { Classes.Count: > 0 } or { ChampionIds.Count: > 0 };

    // A website older than the app has the event only with the quests, without its board.
    private EventStanding? LiveEvent(int queueId, string? riotId, ProgressResponse? progress) =>
        !Queues.IsTracked(queueId) ? null : Site.Event(queueId, riotId) is { } answer ? answer.Live : progress?.Event;

    // The open quests and missions about a class of champion, which champion select can point at.
    private static List<Goal> Goals(ProgressResponse? progress) =>
        [.. GoalTracker.Open(progress).Where(g => g.ChampionTag is { Length: > 0 } tag && tag != "*").Select(g => new Goal(g.Name, g.ChampionTag!))];

    // The account League is signed in to, when it isn't one of the profile's: its games wait here until it's added.
    internal static string? Unlinked(string? signedIn, IReadOnlyCollection<string> linked) =>
        signedIn is { Length: > 0 } && linked.Count > 0 && !linked.Contains(signedIn, StringComparer.OrdinalIgnoreCase) ? signedIn : null;

    // The account the client is signed in to, so the website answers for that one of the owner's accounts.
    internal static string? RiotId(GameSnapshot snapshot) =>
        snapshot.Summoner is { GameName.Length: > 0 } me ? $"{me.GameName}#{me.TagLine}" : null;

    // Plain lines about the player's game, from the ten players' numbers.
    internal static List<string> Highlights(IReadOnlyList<PlayerLine> players, PlayerLine? me)
    {
        var lines = new List<string>();

        if (me is null)
        {
            return lines;
        }

        var team = players.Where(p => p.TeamId == me.TeamId).ToList();
        var teamKills = team.Sum(p => p.Kills);
        var teamDamage = team.Sum(p => p.Damage);

        if (players.MaxBy(p => p.Damage) == me)
        {
            lines.Add("Most damage in the game");
        }
        else if (team.MaxBy(p => p.Damage) == me)
        {
            lines.Add("Most damage on your team");
        }

        if (teamDamage > 0)
        {
            lines.Add($"{Math.Round(me.Damage * 100.0 / teamDamage):0}% of your team's damage");
        }

        if (teamKills > 0)
        {
            lines.Add($"In on {Math.Round((me.Kills + me.Assists) * 100.0 / teamKills):0}% of your team's kills");
        }

        if (team.MaxBy(p => p.DamageTaken) == me)
        {
            lines.Add("Took the most damage on your team");
        }

        if (team.MaxBy(p => p.Healing) == me && me.Healing > 0)
        {
            lines.Add("Healed the most on your team");
        }

        if (team.Count > 1 && team.MinBy(p => p.Deaths) == me)
        {
            lines.Add("Died the least on your team");
        }

        return lines;
    }

    private Dictionary<string, ScoutPart> Scouted(int queueId, List<ScoutAsk> asks)
    {
        var found = new Dictionary<string, ScoutPart>();

        if (asks.Count == 0 || Site.Scout(queueId, asks) is not { } players)
        {
            return found;
        }

        foreach (var player in players)
        {
            if (player is { Found: true, GameName: { } gameName })
            {
                found[Key(gameName, player.TagLine ?? "")] = new ScoutPart(
                    player.Name,
                    player.Url,
                    player.Level,
                    player.Metal,
                    player.Games,
                    player.Games > 0 ? Math.Round(player.Wins * 100.0 / player.Games, 1) : null,
                    player.Rank,
                    player.WithYou?.Games ?? 0,
                    player.WithYou?.Wins ?? 0);
            }
        }

        return found;
    }

    private static (string GameName, string TagLine)? Name(Context context, ChampSelectMember member)
    {
        if (member.NameHidden)
        {
            return null;
        }

        if (member.IsMe && context.Snapshot.Summoner is { } me)
        {
            return (me.GameName, me.TagLine);
        }

        if (member.GameName is { } gameName)
        {
            return (gameName, member.TagLine ?? "");
        }

        return member.Puuid is { } puuid && context.Snapshot.Names.TryGetValue(puuid, out var name) ? name : null;
    }

    private static string Key(string gameName, string tagLine) => $"{gameName}#{tagLine}".Replace(" ", "", StringComparison.Ordinal).ToLowerInvariant();

    // A game in progress decides the mode, then the player's pick, then the lobby, then the mode they played last.
    private int Queue(GameSnapshot snapshot)
    {
        if (Queues.IsTracked(snapshot.QueueId) && (snapshot.InChampSelect || snapshot.InGame))
        {
            return snapshot.QueueId!.Value;
        }

        return PickedQueue
            ?? (Queues.IsTracked(snapshot.QueueId) ? snapshot.QueueId : null)
            ?? snapshot.RecentGames.FirstOrDefault(g => Queues.IsTracked(g.QueueId))?.QueueId
            ?? Queues.Mayhem;
    }

    private static string ShortMode(int? queueId) => queueId == Queues.Mayhem ? "Mayhem" : queueId == Queues.Aram ? "ARAM" : "this mode";

    private string MatchUrl(int queueId, string matchId) =>
        new Uri(website, "/match/" + Uri.EscapeDataString(matchId) + (queueId == Queues.Mayhem ? "?mode=mayhem" : "")).AbsoluteUri;

    private static string? PatchNames(ChampionTableResponse? table) => table?.PatchNames is { Count: > 0 } names
        ? names.Count == 1 ? $"patch {names[0]}" : $"patches {names[^1]} to {names[0]}"
        : null;

    private sealed class Context(GameSnapshot snapshot, IReadOnlyDictionary<int, ChampionInfo> champions)
    {
        private Dictionary<string, int>? _byAlias;

        public GameSnapshot Snapshot { get; } = snapshot;

        public IReadOnlyDictionary<int, ChampionInfo> Champions { get; } = champions;

        public ChampRef Ref(int id) =>
            Champions.TryGetValue(id, out var champion) ? new ChampRef(id, champion.Alias, champion.Name) : new ChampRef(id, "", $"Champion {id}");

        public ChampRef? RefByAlias(string? alias, string name)
        {
            _byAlias ??= Champions.Values
                .SelectMany(c => new[] { (Key: c.Alias, c.Id), (Key: c.Name, c.Id) })
                .GroupBy(c => c.Key, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Id, StringComparer.OrdinalIgnoreCase);

            if ((alias is not null && _byAlias.TryGetValue(alias, out var id)) || _byAlias.TryGetValue(name, out id))
            {
                return Ref(id);
            }

            return name.Length == 0 ? null : new ChampRef(0, alias ?? "", name);
        }
    }
}
