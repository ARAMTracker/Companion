using System.Collections.Concurrent;
using AramTrackerCompanion.Api;
using AramTrackerCompanion.Game;

namespace AramTrackerCompanion.Insights;

// ARAM Tracker's side of a made-up evening: a month with players to catch, goals nearly done, and every game played
// counted towards them. Champion numbers and builds are the website's own when the companion is connected.
internal sealed class DemoSite(ISiteNumbers website, DemoEvening evening) : ISiteNumbers
{
    // Where the month was before the games that count for it here.
    private const double MonthBefore = 1148;
    private const int GamesBefore = 23;

    // The second account, which hasn't played tonight.
    private const string Second = "Demo Smurf#DEMO";
    private const double SecondMonth = 212;

    // The games the made-up evening began with are in the month already.
    private const long FirstNew = DemoEvening.FirstGameId;

    private readonly ConcurrentDictionary<string, DateTimeOffset> _asked = new();

    // Only the website's numbers come by themselves, and whoever made this listens to those too.
    public event Action? Changed
    {
        add => website.Changed += value;
        remove => website.Changed -= value;
    }

    public bool Offered => true;

    public bool MonthOffered => true;

    public ChampionTableResponse? Champions(int queueId) => website.Champions(queueId);

    // Without the website every champion gets one of three builds, by what kind it is.
    public ChampionGuideResponse? Guide(int queueId, int championId) => website.Guide(queueId, championId) ?? championId switch
    {
        89 => Leona(queueId),
        81 => Ezreal(queueId),
        _ when evening.Tags?.Invoke(championId) is { Count: > 0 } tags => (tags[0] switch
        {
            "Tank" or "Fighter" => Leona(queueId),
            "Marksman" or "Assassin" => Ezreal(queueId),
            _ => Mage(queueId),
        }) with { ChampionId = championId },
        _ => null,
    };

    // Without the website, a few of the mode's augments with what they do.
    public AugmentsResponse? Augments(int queueId) => website.Augments(queueId) ?? (queueId != Queues.Mayhem ? null : new AugmentsResponse(queueId,
    [
        new AugmentEntry(1062, "Omni Soul", Icon("cherry/augments/icons/omnisoul"), "prismatic", "Gain three random Dragon Souls.", 5),
        new AugmentEntry(2132, "Warlock Juicebox", Icon("kiwi/augments/icons/warlockjuicebox"), "gold", "Your abilities heal you for part of the damage they deal.", 4),
        new AugmentEntry(3129, "Sap Magic", Icon("kiwi/augments/icons/mercysstrike"), "gold", "Hitting champions with abilities takes some of their health.", 3),
        new AugmentEntry(1181, "Heavy Hitter", Icon("cherry/augments/icons/heavyhitter"), "silver", "Your attacks deal more damage the more health you have.", 3),
        new AugmentEntry(1004, "Nightstalking", Icon("cherry/augments/icons/nightstalking"), "gold", "Takedowns against enemy champions within 3 seconds of damaging them render you invisible.", 4),
        new AugmentEntry(1305, "Armor Shard", Icon("kiwi/augments/icons/armorshard"), "silver", "12 Armor.", 2),
        new AugmentEntry(1129, "Spiritual Purification", Icon("cherry/augments/icons/spiritualpurification"), "gold", "On takedown, an explosion slows other enemies nearby by 60% and deals damage based on their current health.", 3),
        new AugmentEntry(1210, "Tank Engine", Icon("cherry/augments/icons/tankengine"), "prismatic", "Takedowns give you more health, and you grow larger.", 4),
    ]));

    private static string Icon(string path) => $"https://raw.communitydragon.org/latest/plugins/rcp-be-lol-game-data/global/default/assets/ux/{path}_small.png";

    // Without the website, the items the made-up builds use and the ones that answer what's in a game.
    public ItemCatalogResponse? Items(int queueId) => website.Items(queueId) ?? new ItemCatalogResponse(queueId, "16.24", "26.24",
    [
        Catalog(3020, "Sorcerer's Shoes", 1100, "Magic Penetration, Movement Speed.", "Boots", "MagicPenetration"),
        Catalog(3111, "Mercury's Treads", 1250, "Magic Resist, Tenacity, Movement Speed.", "Boots", "SpellBlock", "Tenacity"),
        Catalog(3047, "Plated Steelcaps", 1200, "Armor, Movement Speed. Less damage from basic attacks.", "Boots", "Armor"),
        Catalog(3158, "Ionian Boots of Lucidity", 900, "Ability Haste, Summoner Spell Haste, Movement Speed.", "Boots", "AbilityHaste"),
        Catalog(6653, "Liandry's Torment", 3000, "Ability Power, Health. Abilities burn for a share of the target's health.", "SpellDamage", "Health"),
        Catalog(6655, "Luden's Companion", 2850, "Ability Power, Mana, Ability Haste. Abilities fire extra shots.", "SpellDamage", "Mana"),
        Catalog(4645, "Shadowflame", 3200, "Ability Power, Magic Penetration. More damage to low-health targets.", "SpellDamage", "MagicPenetration"),
        Catalog(3157, "Zhonya's Hourglass", 3250, "Ability Power, Armor. Turn untargetable for a moment.", "SpellDamage", "Armor", "Active"),
        Catalog(3089, "Rabadon's Deathcap", 3500, "A lot of Ability Power, and more on top.", "SpellDamage"),
        Catalog(3135, "Void Staff", 3000, "Ability Power, Magic Penetration against magic resist.", "SpellDamage", "MagicPenetration"),
        Catalog(3116, "Rylai's Crystal Scepter", 2600, "Ability Power, Health. Abilities slow.", "SpellDamage", "Health", "Slow"),
        Catalog(3165, "Morellonomicon", 2850, "Ability Power, Health. Magic damage applies Grievous Wounds, cutting healing.", "SpellDamage", "Health"),
        Catalog(3102, "Banshee's Veil", 3000, "Ability Power, Magic Resist. A shield that blocks one ability.", "SpellDamage", "SpellBlock"),
        Catalog(3100, "Lich Bane", 2900, "Ability Power, Movement Speed. Attacks after an ability deal extra magic damage.", "SpellDamage", "OnHit"),
        Catalog(3068, "Sunfire Aegis", 2700, "Health, Armor. Burns enemies nearby.", "Health", "Armor"),
        Catalog(3075, "Thornmail", 2450, "Health, Armor. Attackers take damage and get Grievous Wounds.", "Health", "Armor"),
        Catalog(3065, "Spirit Visage", 2700, "Health, Magic Resist, Ability Haste. More healing and shielding received.", "Health", "SpellBlock"),
        Catalog(3001, "Abyssal Mask", 2650, "Health, Magic Resist. Enemies nearby take more magic damage.", "Health", "SpellBlock"),
        Catalog(3143, "Randuin's Omen", 2700, "Health, Armor. Less damage from critical strikes, and a slow.", "Health", "Armor", "Active"),
        Catalog(3109, "Knight's Vow", 2300, "Health, Armor. Take part of a bound ally's damage.", "Health", "Armor"),
        Catalog(3190, "Locket of the Iron Solari", 2200, "Health, Armor, Magic Resist. Shields nearby allies.", "Health", "Armor", "SpellBlock", "Active"),
        Catalog(3110, "Frozen Heart", 2500, "Armor, Mana, Ability Haste. Slows attacks of enemies nearby.", "Armor", "Mana"),
        Catalog(3042, "Muramana", 2900, "Attack Damage, Mana, Ability Haste. Abilities and attacks deal extra damage.", "Damage", "Mana"),
        Catalog(3078, "Trinity Force", 3333, "Attack Damage, Attack Speed, Health. Attacks after an ability hit harder.", "Damage", "AttackSpeed", "Health"),
        Catalog(6694, "Serylda's Grudge", 3000, "Attack Damage, Armor Penetration. Abilities slow.", "Damage", "ArmorPenetration"),
        Catalog(3156, "Maw of Malmortius", 2800, "Attack Damage, Magic Resist. A shield against magic damage.", "Damage", "SpellBlock"),
        Catalog(3033, "Mortal Reminder", 3000, "Attack Damage, Armor Penetration. Attacks apply Grievous Wounds.", "Damage", "ArmorPenetration"),
        Catalog(3026, "Guardian Angel", 3200, "Attack Damage, Armor. Come back to life once.", "Damage", "Armor"),
    ]);

    private static CatalogItem Catalog(long id, string name, int gold, string text, params string[] tags) => new(id, name, gold, [.. tags], text, 50);

    public MyChampionsResponse? Mine(int queueId) => new(queueId, 88, 47, 30, "gold",
    [
        new MyChampionRow(89, 14, 9, 61, 82, 301, 1010, null),
        new MyChampionRow(81, 9, 4, 98, 81, 160, 520, null),
        new MyChampionRow(63, 7, 4, 102, 61, 150, 498, null),
        new MyChampionRow(222, 6, 2, 71, 62, 70, 240, null),
        new MyChampionRow(267, 3, 2, 8, 12, 88, 160, null),
    ]);

    public IReadOnlyList<ScoutPlayer>? Scout(int queueId, IReadOnlyList<ScoutAsk> players) => [.. players.Select(p => p.GameName switch
    {
        "Demo Player" => new ScoutPlayer(p.GameName, p.TagLine, true, "Demo Player", null, null, 30, "gold", 88, 47, 4),
        "Poro Rider" => new ScoutPlayer(p.GameName, p.TagLine, true, "Poro Rider#EUW", null, null, 54, "verdigris", 412, 219, 2, WithYou: new DuoRecord(11, 8)),
        "Windwall Wanda" => new ScoutPlayer(p.GameName, p.TagLine, true, "Windwall Wanda#0001", null, null, 12, "silver", 63, 28, 41),
        "Piltover Pat" => new ScoutPlayer(p.GameName, p.TagLine, true, "Piltover Pat#EUW", null, null, 8, "bronze", 19, 11, null, WithYou: new DuoRecord(3, 1)),
        _ => new ScoutPlayer(p.GameName, p.TagLine, false),
    })];

    public ProgressResponse? Progress(int queueId, string? riotId)
    {
        var day = DateTimeOffset.UtcNow.Date.AddDays(1);
        var played = Counted(queueId).Count > 0;

        return new ProgressResponse(
            queueId,
            new ProgressQuests(
                [
                    new QuestInfo(1, "daily", "Specialist", "Play 2 games as a tank", "easy", 2, played ? 2 : 1, played, 40, "Tank", true, "games"),
                    new QuestInfo(2, "daily", "Helping hand", "Get 60 assists", "medium", 60, played ? 60 : 38, played, 60, null, true, "total", "assists"),
                    new QuestInfo(3, "daily", "In the thick of it", "Be in on 60% of your team's kills and win", "hard", 1, played ? 1 : 0, played, 90, null, true, "games", null, [new GoalCondition("kill_participation", ">=", 0.6), new GoalCondition("win", ">=", 1)]),
                ],
                [
                    new QuestInfo(4, "weekly", "Winning week", "Win 8 games", "medium", 8, 5, false, 200, null, true, "games", null, [new GoalCondition("win", ">=", 1)]),
                    new QuestInfo(5, "weekly", "Seven for seven", "Play on 6 different days", "easy", 6, 4, false, 130, null, true, "days"),
                ],
                day,
                day.AddDays(3)),
            [],
            new LevelInfo(30, 1290, 1650),
            null,
            null,
            [],
            null,
            new CommunityGoal("The long haul", "Everyone together: 40,000 assists", 72, 28_800, 40_000, false, 312, day.AddDays(3), null));
    }

    // Three to follow in a made-up game: assists, kills, and a deathless one the first death ends.
    public LiveAchievementsResponse? LiveAchievements(int queueId, string? riotId) => new(queueId,
    [
        new LiveAchievement("Guardian Angel", "Silver", "Get 30 assists in a game", "#C0C0C0", new CoinInfo("silver", "heart", null), [new GoalCondition("assists", ">=", 30)]),
        new LiveAchievement("Rampage", "Bronze", "Get 15 kills in a game", "#CD7F32", new CoinInfo("bronze", "bolt", null), [new GoalCondition("kills", ">=", 15)]),
        new LiveAchievement("Untouchable", "Gold", "Win with 10 kills and no deaths", "#d9ad3f", new CoinInfo("gold", "shield-check", null),
            [new GoalCondition("kills", ">=", 10), new GoalCondition("deaths", "<=", 0), new GoalCondition("win", ">=", 1)]),
    ]);

    public NowResponse? Now(int queueId, string? riotId)
    {
        var second = riotId == Second;
        var counted = second ? [] : Counted(queueId);
        var points = second ? SecondMonth : MonthBefore + counted.Sum(g => g.Points);
        var evening = Tonight(counted);
        var now = DateTimeOffset.UtcNow;
        var month = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);
        var rows = Rows(points, second);

        return new NowResponse(
            queueId,
            new SeasonInfo(month.ToString("MMMM", System.Globalization.CultureInfo.InvariantCulture), month.AddMonths(1), month),
            second
                ? new NowPlayer("Demo Smurf", "Demo Smurf", 1455, null, 8, 210, 600, "bronze", 222, null)
                : new NowPlayer("Demo Player", "Demo Player", 6012, "Frontliner", 30, Math.Min(1640, 1290 + (counted.Count * 65)), 1650, "gold", 89, null),
            second ? new NowMonth(points, 6, 3, 0, rows.Find(r => r.You)!.Rank, 214, rows, null, 35.3) : new NowMonth(points, GamesBefore + counted.Count, 13 + counted.Count(g => g.Win), counted.TakeWhile(g => g.Win).Count(), rows.Find(r => r.You)!.Rank, 214, rows, new NowChance(21, 50), 57.5, evening),
            [
                new NextGoal("quest", "quest-1", "Specialist", "Play 2 games as a tank", "Today", 1, 2, 0.5, "+40 XP", now.Date.AddDays(1), null, null, null),
                new NextGoal("achievement", "achievement-1", "Augment Collector", "Take 100 different augments", "Achievement", 97, 100, 0.97, "Legendary", null, new CoinInfo("verdigris", "squares-plus", null), null, null),
                new NextGoal("achievement", "achievement-2", "Partners in Crime", "Win 10 games with the same teammate", "Achievement", 8, 10, 0.8, "Bronze", null, new CoinInfo("bronze", "users", null), null, null),
                new NextGoal("mission", "mission-1", "Hold the line", "Take 400,000 damage", "The Bulwark, 3 of 5", 291_000, 400_000, 0.73, "+120 XP", null, null, "https://ddragon.leagueoflegends.com/cdn/img/champion/splash/Braum_3.jpg", null),
                new NextGoal("quest", "quest-2", "Helping hand", "Get 60 assists", "Today", 38, 60, 0.63, "+60 XP", now.Date.AddDays(1), null, null, null),
                new NextGoal("quest", "quest-4", "Winning week", "Win 8 games", "This week", 5, 8, 0.63, "+200 XP", now.Date.AddDays(4), null, null, null),
            ],
            new NewsInfo(2,
            [
                new NewsItem(12, "champion_top_lost", "arrow-trending-down", "Poro Rider took your #1 on Leona in Mayhem", "There's still time to win it back this month.", null, now.AddHours(-3)),
                new NewsItem(11, "goal_reached", "user-group", "We did it: The whole roster", "Everyone reached 98 different champions won with, and you added 11.", null, now.AddDays(-2)),
            ], null));
    }

    public SiteGamesResponse? Games(int queueId, string? riotId)
    {
        if (riotId == Second)
        {
            SiteGame Played(int id, int champion, bool win, int k, int d, int a, long damage, double points) => new(
                $"EUW1_{id}", champion, DateTimeOffset.UtcNow.AddDays(-2).AddMinutes(-25 * id), 1080, win, false, k, d, a, damage, points, [], [], null, null, null, null);

            return new SiteGamesResponse(queueId, [Played(1, 222, true, 15, 7, 12, 61_000, 79), Played(2, 51, false, 8, 11, 9, 38_000, -6), Played(3, 81, true, 12, 8, 17, 47_000, 70)]);
        }

        // The client has the games. All there's to add is what each scored.
        return new SiteGamesResponse(queueId, [.. evening.Played.Where(g => g.QueueId == queueId && (g.Id < FirstNew || IsCounted(g))).Select(g => new SiteGame(
            g.MatchId, g.ChampionId, g.StartedAt, g.Seconds, g.Win, false, g.Kills, g.Deaths, g.Assists, g.Damage, g.Points, [], [], null, null, null, null))]);
    }

    // Tonight's games on the champion, then three from before tonight on the ones the player has played. None on the
    // others, so champion select can say it's the first time.
    public SiteGamesResponse? ChampionGames(int queueId, string? riotId, int championId)
    {
        if (riotId == Second || Mine(queueId)?.Champions?.Find(c => c.Id == championId) is null)
        {
            return new SiteGamesResponse(queueId, []);
        }

        List<long> build = evening.Build?.Invoke(championId) is { Count: > 0 } usual ? [.. usual.Select(id => (long)id)] : [3068, 3111, 3190, 3109, 3075, 3065];
        List<SiteAugment> augments = queueId == Queues.Mayhem
            ? [new("Warlock Juicebox", Icon("kiwi/augments/icons/warlockjuicebox"), "gold"), new("Heavy Hitter", Icon("cherry/augments/icons/heavyhitter"), "silver"), new("Armor Shard", Icon("kiwi/augments/icons/armorshard"), "silver")]
            : [];

        SiteGame Before(int i, bool win, int k, int d, int a, double points, int days) => new(
            $"EUW1_{7_380_000_000 + (championId * 10) + i}", championId, DateTimeOffset.UtcNow.Date.AddDays(-days).AddHours(20 + i), 1140 + (i * 95), win, false, k, d, a,
            28_000 + (k * 2_100), points, [.. build.Take(6 - i)], augments, null, null, null, null);

        var tonight = evening.Played.Where(g => g.QueueId == queueId && g.ChampionId == championId && g.Id >= FirstNew && IsCounted(g)).OrderByDescending(g => g.EndedAt).Select(g => new SiteGame(
            g.MatchId, g.ChampionId, g.StartedAt, g.Seconds, g.Win, false, g.Kills, g.Deaths, g.Assists, g.Damage, g.Points, build, [], null, null, null, null));

        return new SiteGamesResponse(queueId, [.. tonight, Before(0, true, 11, 4, 24, 84, 2), Before(1, false, 6, 9, 17, 12, 5), Before(2, true, 9, 6, 21, 71, 9)]);
    }

    // Five augments from before tonight, and Omni Soul, which every made-up Mayhem game takes, once one is counted.
    public MyAugmentsResponse? MyAugments(int queueId, string? riotId)
    {
        if (queueId != Queues.Mayhem)
        {
            return new MyAugmentsResponse(queueId, []);
        }

        var tonight = Counted(queueId);
        var before = DateTimeOffset.UtcNow.Date.AddDays(-3);
        List<MyAugmentRow> rows =
        [
            new(2132, 6 + tonight.Count, tonight.Count > 0 ? DateTimeOffset.UtcNow : before),
            new(1181, 3 + tonight.Count, tonight.Count > 0 ? DateTimeOffset.UtcNow : before),
            new(3129, 2 + tonight.Count, tonight.Count > 0 ? DateTimeOffset.UtcNow : before.AddDays(-2)),
            new(1305, 4, before.AddDays(-1)),
            new(1004, 1, before.AddDays(-6)),
        ];

        return new MyAugmentsResponse(queueId, tonight.Count > 0 ? [.. rows, new(1062, tonight.Count, DateTimeOffset.UtcNow)] : rows);
    }

    // Evenings that dip from the fourth game, so the practice client shows the line after two losses.
    public EveningsResponse? Evenings(int queueId, string? riotId) => new(queueId, 23, new EveningFade(4, 64.2, 44.8, 17, 41));

    public PicksResponse? Picks(int queueId, string? riotId) => website.Picks(queueId, null) ?? new PicksResponse(queueId,
    [
        new PickRow(89, 72, 14, 9, 72, 64, true, ["Specialist"]),
        new PickRow(14, 70, 0, 0, null, 71, false, ["Specialist"]),
        new PickRow(63, 69, 7, 4, 71, 66, true, []),
        new PickRow(54, 68, 0, 0, null, 70, false, ["Specialist"]),
        new PickRow(99, 66, 4, 3, 70, 62, true, []),
        new PickRow(161, 65, 0, 0, null, 66, false, []),
        new PickRow(81, 58, 9, 4, 57, 59, true, []),
        new PickRow(222, 52, 6, 2, 40, 55, true, []),
        new PickRow(267, 51, 3, 2, 53, 48, true, []),
        new PickRow(51, 55, 0, 0, null, 55, false, []),
        new PickRow(238, 49, 0, 0, null, 49, false, []),
        new PickRow(157, 47, 0, 0, null, 46, false, []),
        new PickRow(7, 50, 0, 0, null, 50, false, []),
    ]);

    public RaceResponse? Race(int queueId, string scope, string? riotId)
    {
        var rows = riotId == Second ? Rows(SecondMonth, true) : Rows(MonthBefore + Counted(queueId).Sum(g => g.Points));
        var now = DateTimeOffset.UtcNow;

        return new RaceResponse(
            new SeasonInfo(now.ToString("MMMM", System.Globalization.CultureInfo.InvariantCulture), new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero).AddMonths(1)),
            scope,
            214,
            scope == "friends" ? [.. rows.Where(r => r.You || r.Id is 2 or 6).Select((r, i) => r with { Rank = i + 1 })] : rows);
    }

    public GameEarnedResponse? GameEarned(string matchId, string? riotId)
    {
        if (evening.Played.FirstOrDefault(g => g.MatchId == matchId) is not { } game)
        {
            return null;
        }

        if (!IsCounted(game))
        {
            return new GameEarnedResponse(matchId, false);
        }

        var counted = Counted(game.QueueId);
        var since = counted.Where(g => g.EndedAt > game.EndedAt).Sum(g => g.Points);
        var after = MonthBefore + counted.Sum(g => g.Points) - since;
        var latest = game.Id >= FirstNew && counted.FirstOrDefault() == game;
        var first = game.Id >= FirstNew && counted.LastOrDefault() == game;

        return new GameEarnedResponse(
            matchId,
            true,
            first ? 245 : game.Win ? 65 : 20,
            new LevelInfo(30, Math.Min(1640, 1290 + (counted.Count * 65)), 1650),
            false,
            first && game.Win ? [new EarnedAchievement("Unkillable", "Gold", "Take 80,000 damage in a game and win", "#d9ad3f", new CoinInfo("gold", "shield-check", null))] : [],
            first ? [new EarnedQuest("Specialist", "daily"), new EarnedQuest("Helping hand", "daily")] : [],
            first ? [new EarnedMission("Hold the line", "The Bulwark", false)] : [],
            [new NearAchievement("Guardian Angel", "Silver", "Get 30 assists in a game", "#bcc3cc", Math.Min(29, game.Assists), 30, null, new CoinInfo("silver", "heart", null))],
            game.Points,
            game.Lines,
            new MonthStanding(after, GamesBefore + counted.Count, null, null),
            evening.Event is { } live ? Standing(live, game.QueueId) with { Counted = game.Event == live } : null,
            new GameCompare(
                game.ChampionId,
                14,
                [
                    Line("damage", game.Damage, 24_900, true),
                    Line("kills", game.Kills, 7.4, true),
                    Line("deaths", game.Deaths, 7.9, false),
                    Line("assists", game.Assists, 21.5, true),
                    Line("gold", 14_000, 13_600, true),
                ],
                game.Assists >= 27 ? ["assists"] : [],
                false),
            latest ? new RaceMove(Place(after - game.Points), Place(after), Rows(after)) : null,
            // Every made-up Mayhem game takes Omni Soul, for the first time in the first one.
            game.QueueId == Queues.Mayhem ? new AugmentCollection(6, first ? [1062] : []) : null);
    }

    // The event picked in the practice client. Between events, Winter Brawl is a few days away.
    public EventResponse? Event(int queueId, string? riotId) => evening.Event is { } live
        ? new EventResponse(queueId, riotId == Second ? Standing(live, queueId, []) : Standing(live, queueId), null)
        : new EventResponse(queueId, null, About(DemoEvents.All[0], DateTimeOffset.UtcNow.Date.AddDays(4).AddHours(18)));

    private EventStanding Standing(DemoEvent live, int queueId, List<DemoGame>? played = null)
    {
        var games = played ?? Counted(queueId).Where(g => g.Event == live).ToList();
        var points = games.Sum(g => g.Points);
        var rows = new List<RaceRow>
        {
            new(21, false, 0, "Long Range Lee#EUW", 412, 6, 66.7, 0, 4568, 101, null, "Archmage", null),
            new(22, false, 0, "Cow Tipping#MOO", 371, 5, 60, 0, 3587, 12, null, null, null),
            new(23, false, 0, "Get Excited#BOOM", 296, 5, 40, 0, 5212, 222, null, null, null),
            new(24, false, 0, "Poro Rider#EUW", 214, 3, 66.7, 0, 4895, 99, "https://ddragon.leagueoflegends.com/cdn/img/champion/splash/Lux_18.jpg", "December regular", null),
            new(25, false, 0, "Binding Betty#EUW", 121, 2, 50, 0, 4025, 25, null, null, null),
            new(26, false, 0, "Spin To Win#DMC", 64, 1, 100, 0, 1455, 86, null, null, null),
        };

        if (games.Count > 0)
        {
            rows.Add(new RaceRow(4, true, 0, "Demo Player", points, games.Count, Math.Round(games.Count(g => g.Win) * 100.0 / games.Count, 1), 0, 6012, games[0].ChampionId, null, "Frontliner", null));
        }

        rows = [.. rows.OrderByDescending(r => r.Points).Select((r, i) => r with { Rank = i + 1 })];
        var me = rows.FindIndex(r => r.You);

        return About(live, DateTimeOffset.UtcNow.AddHours(-20)) with
        {
            Joined = !live.Join || games.Count > 0,
            Rank = me < 0 ? null : me + 1,
            Points = points,
            Games = games.Count,
            GamesLeft = Math.Max(0, live.MinGames - games.Count),
            Above = me < 1 ? null : new EventAbove(rows[me - 1].Points, me),
            Players = 84 + (me < 0 ? 0 : 1),
            Rows = rows,
            Around = me < 0 ? [] : [.. rows.Skip(Math.Max(0, me - 2)).Take(5)],
        };
    }

    private static EventStanding About(DemoEvent live, DateTimeOffset starts) => new(
        live.Key == "class" || live.Key == "cup" ? live.Name : $"{live.Name} {starts.Year}",
        null,
        starts.AddDays(live.Days),
        live.Class is null ? [] : [live.Class],
        [],
        live.Multiplier,
        false,
        null,
        0,
        0,
        live.MinGames,
        null,
        live.Description,
        live.Theme,
        live.ArtUrl,
        live.OwnBoard,
        starts,
        live.MinGames,
        live.Rules,
        1500,
        live.Key is "class" or "cup" ? null : $"{live.Name} {starts.Year} champion");

    // The friends in the practice lobby. One is new to the owner, and one ARAM Tracker doesn't follow.
    public LobbyResponse? Lobby(int queueId, IReadOnlyList<ScoutAsk> players)
    {
        var now = DateTimeOffset.UtcNow;
        var mates = players.Select(p => p.GameName switch
        {
            "Poro Rider" => new LobbyPlayer(p.GameName, p.TagLine, true, "Poro Rider#EUW", null, 4895, 54, "verdigris", 2, [new ScoutTop(99, 88, 47)],
                new LobbyRecord(31, 20, 78.4, [true, false, true, true, true], now.AddDays(-1)), new DuoRecord(11, 8), [new LobbyPair(89, 99, 5, 5), new LobbyPair(14, 25, 4, 3), new LobbyPair(81, 99, 3, 2)], new LobbyTarget("Partners in Crime Silver", 47, 50)),
            "Windwall Wanda" => new LobbyPlayer(p.GameName, p.TagLine, true, "Windwall Wanda#0001", null, 4901, 12, "silver", 41, [new ScoutTop(157, 22, 9)],
                new LobbyRecord(9, 4, 49.2, [false, true, false, false, true], now.AddDays(-6)), null, [new LobbyPair(89, 157, 3, 2)], new LobbyTarget("Partners in Crime Bronze", 4, 10)),
            "Shadow Clone" => new LobbyPlayer(p.GameName, p.TagLine, false, Together: new LobbyRecord(3, 2, 61, [true, true, false], now.AddDays(-20)), Pairs: []),
            "Piltover Pat" => new LobbyPlayer(p.GameName, p.TagLine, true, "Piltover Pat#EUW", null, 4903, 8, "bronze", null, [new ScoutTop(51, 11, 6)], Pairs: []),
            _ => null,
        }).OfType<LobbyPlayer>().ToList();

        return new LobbyResponse(queueId, new DuoRecord(88, 47), mates.Count switch
        {
            2 => new LobbyRecord(6, 4, 71.5, [true, false, true, true, true], now.AddDays(-6)),
            3 => new LobbyRecord(2, 1, 58, [false, true], now.AddDays(-20)),
            _ => null,
        }, mates);
    }

    // Who the owner follows, with an evening each. One of them played Leona better.
    public FriendsResponse? Friends(int queueId) => new(queueId, 14,
    [
        new FriendEvening(2, "Poro Rider#EUW", 4895, 54, "verdigris", true, DateTimeOffset.UtcNow.AddMinutes(-9), 3, 248,
            [new FriendGame("a", 99, true, 91), new FriendGame("b", 25, false, 12), new FriendGame("c", 99, true, 78), new FriendGame("d", 89, true, 67)], null),
        new FriendEvening(6, "Binding Betty#EUW", 4025, 21, "silver", true, DateTimeOffset.UtcNow.AddMinutes(-31), 1, 74,
            [new FriendGame("e", 25, true, 83), new FriendGame("f", 267, false, -9)], null),
        new FriendEvening(9, "Cow Tipping#MOO", 3587, 33, "gold", false, DateTimeOffset.UtcNow.AddHours(-2), 2, 131,
            [new FriendGame("g", 12, true, 72), new FriendGame("h", 54, true, 88), new FriendGame("i", 14, false, -29)], null),
    ]);

    public AccountsResponse? Accounts(int queueId)
    {
        var counted = Counted(queueId);
        var points = MonthBefore + counted.Sum(g => g.Points);

        return new AccountsResponse(queueId,
        [
            new AccountRow("Demo Player#DEMO", true, 6012, 30, "gold", points, GamesBefore + counted.Count, Place(points).Rank),
            new AccountRow(Second, false, 1455, 8, "bronze", SecondMonth, 6, Place(SecondMonth).Rank),
        ]);
    }

    public void RefreshMine()
    {
    }

    // This evening's games in a mode that ARAM Tracker has counted, newest first.
    private List<DemoGame> Counted(int queueId) => [.. evening.Played.Where(g => g.Id >= FirstNew && g.QueueId == queueId && IsCounted(g))];

    // A game is counted a little after it's first asked about.
    private bool IsCounted(DemoGame game) =>
        game.Id < FirstNew || DateTimeOffset.UtcNow - _asked.GetOrAdd(game.MatchId, _ => DateTimeOffset.UtcNow) >= evening.CountingTakes;

    private static EveningStart? Tonight(List<DemoGame> counted)
    {
        var points = counted.Sum(g => g.Points);
        return counted.Count == 0 ? null : new EveningStart(counted.Count, points, Place(MonthBefore).Rank);
    }

    private static RacePlace Place(double points) => new(points, Rows(points).Find(r => r.You)!.Rank);

    // Better or worse only when it's far enough from the usual to mean something, as on the website.
    private static CompareLine Line(string key, double value, double usual, bool higherIsBetter) =>
        new(key, value, usual, Math.Abs(value - usual) <= Math.Max(1, usual * 0.1) ? null : value > usual == higherIsBetter);

    // The players around the demo's own, best first, with theirs among them.
    private static List<RaceRow> Rows(double mine, bool second = false)
    {
        var rows = new List<RaceRow>
        {
            new(1, false, 0, "Long Range Lee#EUW", 1391, 31, 58.1, 4, 4568, 101, null, "Archmage", null),
            new(2, false, 0, "Poro Rider#EUW", 1228, 27, 55.6, 0, 4895, 99, "https://ddragon.leagueoflegends.com/cdn/img/champion/splash/Lux_18.jpg", "December regular", null),
            new(3, false, 0, "Get Excited#BOOM", 1193, 33, 51.5, 1, 5212, 222, null, null, null),
            second ? new(8, true, 0, "Demo Smurf", mine, 6, 50, 0, 1455, 222, null, null, null) : new(4, true, 0, "Demo Player", mine, 24, 58.3, 3, 6012, 89, null, "Frontliner", null),
            new(5, false, 0, "Cow Tipping#MOO", 1096, 22, 59.1, 2, 3587, 12, null, null, null),
            new(6, false, 0, "Binding Betty#EUW", 934, 25, 48, 0, 4025, 25, null, null, null),
            new(7, false, 0, "Spin To Win#DMC", 871, 19, 52.6, 0, 1455, 86, null, null, null),
        };

        return [.. rows.OrderByDescending(r => r.Points).Select((r, i) => r with { Rank = i + 1 })];
    }

    private static GuideItem Item(long id, string name) => new(id, name, null);

    // A demo build guide: places in order (the first three the core), each option an item and its share of the place.
    private static GuidePlace Place(int place, int games, params (long Id, string Name, double Share)[] options) =>
        new(place, place <= 3, games, [.. options.Select(o => new GuideOption(o.Id, o.Name, null, (int)Math.Round(games * o.Share / 100), o.Share, null))]);

    private static GuideSet Set(string key, string label, int games, double share, double? winRate, int coreGames, double? coreWinRate, params GuidePlace[] places) =>
        new(key, label, games, share, winRate, new GuideCore(coreGames, Math.Round(coreGames * 100.0 / games, 1), coreWinRate), [.. places], [.. places.Select(p => new GuideItem(p.Options![0].Id, p.Options[0].Name, null))]);

    private static GuideOption Boots(long id, string name, int games, double share) => new(id, name, null, games, share, null);

    // Every other pair of boots, so the demo's boots place is done with any of them.
    private static readonly long[] AllBoots = [3006, 3009, 3020, 3047, 3111, 3117, 3158];

    // The demo's places keep their kind, the boots go in at their place, and a full inventory is six.
    private static GuideSet WithBoots(GuideSet set, int at, int games, params (long Id, string Name, double Share)[] options)
    {
        var boots = new GuidePlace(0, false, games, [.. options.Select(o => new GuideOption(o.Id, o.Name, null, (int)Math.Round(games * o.Share / 100), o.Share, null))], "boots", [.. AllBoots.Where(id => options.All(o => o.Id != id))]);
        var places = set.Places!.Select(p => p with { Kind = p.Core ? "core" : "then" }).ToList();
        places.Insert(at, boots);
        places = [.. places.Take(6).Select((p, i) => p with { Place = i + 1 })];

        return set with { Places = places, Items = [.. places.Select(p => new GuideItem(p.Options![0].Id, p.Options[0].Name, null))] };
    }

    private static GuideRune Rune(long id, string name, string path) => new(id, name, $"https://ddragon.leagueoflegends.com/cdn/img/perk-images/{path}.png");

    private static GuideRune Shard(long id, string name, string file) => new(id, name, $"https://raw.communitydragon.org/latest/plugins/rcp-be-lol-game-data/global/default/v1/perk-images/statmods/{file}.png");

    private static List<GuideRune> Shards() => [Shard(5008, "Adaptive Force", "statmodsadaptiveforceicon"), Shard(5008, "Adaptive Force", "statmodsadaptiveforceicon"), Shard(5011, "Health", "statmodshealthplusicon")];

    private static GuideRunePage MagePage() => new(
        Rune(8200, "Sorcery", "Styles/7202_Sorcery"),
        [Rune(8229, "Arcane Comet", "Styles/Sorcery/ArcaneComet/ArcaneComet"), Rune(8226, "Manaflow Band", "Styles/Sorcery/ManaflowBand/ManaflowBand"), Rune(8210, "Transcendence", "Styles/Sorcery/Transcendence/Transcendence"), Rune(8237, "Scorch", "Styles/Sorcery/Scorch/Scorch")],
        Rune(8300, "Inspiration", "Styles/7203_Whimsy"),
        [Rune(8345, "Biscuit Delivery", "Styles/Inspiration/BiscuitDelivery/BiscuitDelivery"), Rune(8347, "Cosmic Insight", "Styles/Inspiration/CosmicInsight/CosmicInsight")],
        Shards(),
        88,
        61.5,
        53.4);

    private static GuideRunePage TankPage() => new(
        Rune(8400, "Resolve", "Styles/7204_Resolve"),
        [Rune(8439, "Aftershock", "Styles/Resolve/VeteranAftershock/VeteranAftershock"), Rune(8463, "Font of Life", "Styles/Resolve/FontOfLife/FontOfLife"), Rune(8473, "Bone Plating", "Styles/Resolve/BonePlating/BonePlating"), Rune(8242, "Unflinching", "Styles/Sorcery/Unflinching/Unflinching")],
        Rune(8300, "Inspiration", "Styles/7203_Whimsy"),
        [Rune(8345, "Biscuit Delivery", "Styles/Inspiration/BiscuitDelivery/BiscuitDelivery"), Rune(8347, "Cosmic Insight", "Styles/Inspiration/CosmicInsight/CosmicInsight")],
        Shards(),
        101,
        72.1,
        57.4);

    private static GuideMore More(long id, string name, int games, double share, double usual) => new(id, name, null, games, share, usual);

    private static GuideAugment Augment(int id, string name, string rarity, string icon, int games, int rating, string text) =>
        new(id, name, $"https://raw.communitydragon.org/latest/plugins/rcp-be-lol-game-data/global/default/assets/ux/{icon}_small.png", rarity, text, games, rating);

    private static GuideIcon Perk(string name, string path) => new(name, $"https://ddragon.leagueoflegends.com/cdn/img/perk-images/Styles/{path}.png");

    private static GuideIcon Spell(string name, string key) => new(name, $"https://ddragon.leagueoflegends.com/cdn/16.24.1/img/spell/Summoner{key}.png");

    private static List<GuideSpells> Spells() => [new GuideSpells([Spell("Mark", "Snowball"), Spell("Flash", "Flash")], 118, 52.5)];

    // A demo start: the items with how many of each, and its share of the style's starts.
    private static GuideStart Start(int games, double share, params (long Id, string Name, int Count)[] items) =>
        new([.. items.Select(i => new GuideStartItem(i.Id, i.Name, null, i.Count))], games, share, null);

    // A demo skill order: the abilities in the order they're maxed, and the one taken at each level.
    private static GuideSkills Skills(string order, string path, int games, double share, double? winRate) =>
        new([.. order.Select(c => c.ToString())], [.. path.Select(c => c.ToString())], games, share, winRate);

    // A champion's Q, W, E and R with their icons.
    private static Dictionary<string, GuideAbility> Abilities(params (string Name, string Image)[] abilities) =>
        abilities.Select((a, i) => new GuideAbility("QWER"[i].ToString(), a.Name, $"https://ddragon.leagueoflegends.com/cdn/16.24.1/img/spell/{a.Image}")).ToDictionary(a => a.Slot);

    private static ChampionGuideResponse Mage(int queueId)
    {
        var ap = new GuideBuild([Item(6653, "Liandry's Torment"), Item(3020, "Sorcerer's Shoes"), Item(6655, "Luden's Companion"), Item(4645, "Shadowflame"), Item(3157, "Zhonya's Hourglass"), Item(3089, "Rabadon's Deathcap")], 48, 53.1, "ap");
        var burn = new GuideBuild([Item(6653, "Liandry's Torment"), Item(3020, "Sorcerer's Shoes"), Item(3116, "Rylai's Crystal Scepter"), Item(4645, "Shadowflame"), Item(3157, "Zhonya's Hourglass"), Item(3135, "Void Staff")], 21, 49.6, "ap");

        return new ChampionGuideResponse(99, queueId, "16.24", "26.24", 203, 52.2, [ap, burn], [], Spells(),
            [new GuideRunes(Perk("Arcane Comet", "Sorcery/ArcaneComet/ArcaneComet"), Perk("Inspiration", "7203_Whimsy"), 96, 53.1)],
            queueId != Queues.Mayhem ? [] : MageAugments(), null,
            Patches: ["16.24", "16.23"],
            PatchNames: ["26.24", "26.23"],
            Sets:
            [
                WithBoots(Set("ap", "AP", 180, 100, 52.2, 112, 53.6,
                    Place(1, 150, (6653, "Liandry's Torment", 74.7), (6655, "Luden's Companion", 18), (3116, "Rylai's Crystal Scepter", 7.3)),
                    Place(2, 141, (6655, "Luden's Companion", 79.4), (3116, "Rylai's Crystal Scepter", 14.2)),
                    Place(3, 130, (4645, "Shadowflame", 86.2), (3135, "Void Staff", 13.8)),
                    Place(4, 96, (3157, "Zhonya's Hourglass", 52.1), (3089, "Rabadon's Deathcap", 31.3), (3135, "Void Staff", 16.6)),
                    Place(5, 61, (3089, "Rabadon's Deathcap", 57.4), (3135, "Void Staff", 29.5)),
                    Place(6, 30, (3135, "Void Staff", 63.3), (3102, "Banshee's Veil", 36.7))),
                    1, 160, (3020, "Sorcerer's Shoes", 74.4), (3158, "Ionian Boots of Lucidity", 13.8), (3111, "Mercury's Treads", 11.8)) with
                {
                    Runes = MagePage(),
                    Augments = queueId != Queues.Mayhem ? null : [new GuideAugmentMore(2132, "Warlock Juicebox", null, "gold", 64, [More(3116, "Rylai's Crystal Scepter", 31, 48.4, 14.2), More(3165, "Morellonomicon", 22, 34.4, 17.9)])],
                    Skills = Skills("EQW", "EQWEEREQEQRQQWWRWW", 131, 78.4, 53.4),
                    Start = Start(88, 61.2, (1082, "Dark Seal", 1), (2003, "Health Potion", 2)),
                },
            ],
            Boots: [Boots(3020, "Sorcerer's Shoes", 131, 64.5), Boots(3158, "Ionian Boots of Lucidity", 24, 11.8), Boots(3111, "Mercury's Treads", 18, 8.9)],
            Situations:
            [
                new GuideSituation("magic", "Mostly magic damage", 52, [More(3102, "Banshee's Veil", 18, 34.6, 9.1)]),
                new GuideSituation("healing", "Lots of healing", 47, [More(3165, "Morellonomicon", 29, 61.7, 21.4)]),
            ],
            Abilities: Abilities(("Light Binding", "LuxLightBinding.png"), ("Prismatic Barrier", "LuxPrismaticWave.png"), ("Lucent Singularity", "LuxLightStrikeKugel.png"), ("Final Spark", "LuxR.png")));
    }

    private static List<GuideAugment> MageAugments() =>
    [
        Augment(1062, "Omni Soul", "prismatic", "cherry/augments/icons/omnisoul", 17, 5, "Gain three random Dragon Souls."),
        Augment(2132, "Warlock Juicebox", "gold", "kiwi/augments/icons/warlockjuicebox", 29, 4, "Your abilities heal you for part of the damage they deal."),
        Augment(3129, "Sap Magic", "gold", "kiwi/augments/icons/mercysstrike", 24, 3, "Hitting champions with abilities takes some of their health."),
        Augment(1181, "Heavy Hitter", "silver", "cherry/augments/icons/heavyhitter", 11, 2, "Your attacks deal more damage the more health you have."),
    ];

    private static ChampionGuideResponse Ezreal(int queueId)
    {
        var ad = new GuideBuild([Item(3078, "Trinity Force"), Item(3158, "Ionian Boots of Lucidity"), Item(3042, "Muramana"), Item(6694, "Serylda's Grudge"), Item(3156, "Maw of Malmortius")], 34, 47.1, "ad");
        var ap = new GuideBuild([Item(3100, "Lich Bane"), Item(3020, "Sorcerer's Shoes"), Item(6655, "Luden's Companion"), Item(4645, "Shadowflame"), Item(3089, "Rabadon's Deathcap")], 27, 51.9, "ap");

        return new ChampionGuideResponse(81, queueId, "16.24", "26.24", 151, 48.3, [ad, ap], [], Spells(),
            [new GuideRunes(Perk("Press the Attack", "Precision/PressTheAttack/PressTheAttack"), Perk("Inspiration", "7203_Whimsy"), 71, 48.9)],
            queueId != Queues.Mayhem ? [] :
            [
                Augment(2132, "Warlock Juicebox", "gold", "kiwi/augments/icons/warlockjuicebox", 19, 4, "Your abilities heal you for part of the damage they deal."),
                Augment(1181, "Heavy Hitter", "silver", "cherry/augments/icons/heavyhitter", 12, 2, "Your attacks deal more damage the more health you have."),
            ],
            null,
            [
                new GuideStyle("ad", "AD", 88, 47.7, 58.3, [ad]),
                new GuideStyle("ap", "AP", 63, 49.2, 41.7, [ap]),
            ],
            ["16.24"],
            ["26.24"],
            [
                WithBoots(Set("ad", "AD", 88, 58.3, 47.7, 51, 49.0,
                    Place(1, 80, (3078, "Trinity Force", 81.3), (3508, "Essence Reaver", 18.7)),
                    Place(2, 70, (3042, "Muramana", 88.6), (6692, "Eclipse", 11.4)),
                    Place(3, 62, (6694, "Serylda's Grudge", 71), (3156, "Maw of Malmortius", 29)),
                    Place(4, 40, (3156, "Maw of Malmortius", 47.5), (3071, "Black Cleaver", 32.5), (3026, "Guardian Angel", 20)),
                    Place(5, 21, (3026, "Guardian Angel", 61.9), (3071, "Black Cleaver", 38.1))),
                    1, 82, (3158, "Ionian Boots of Lucidity", 78), (3006, "Berserker's Greaves", 22)) with { Skills = Skills("QEW", "QEWQQRQEQEREEWWRWW", 64, 81.0, 48.4), Start = Start(52, 59.1, (3070, "Tear of the Goddess", 1), (1036, "Long Sword", 1), (2003, "Health Potion", 1)) },
                Set("ap", "AP", 63, 41.7, 49.2, 33, 51.5,
                    Place(1, 58, (3100, "Lich Bane", 75.9), (6655, "Luden's Companion", 24.1)),
                    Place(2, 50, (6655, "Luden's Companion", 80)),
                    Place(3, 44, (4645, "Shadowflame", 75), (3089, "Rabadon's Deathcap", 25)),
                    Place(4, 25, (3089, "Rabadon's Deathcap", 68), (3135, "Void Staff", 32))) with { Skills = Skills("QWE", "QWEQQRQWQWRWWEEREE", 41, 70.7, 51.2), Start = Start(37, 58.7, (3070, "Tear of the Goddess", 1), (1052, "Amplifying Tome", 1)) },
            ],
            [Boots(3158, "Ionian Boots of Lucidity", 102, 67.5), Boots(3020, "Sorcerer's Shoes", 30, 19.9)],
            Abilities: Abilities(("Mystic Shot", "EzrealQ.png"), ("Essence Flux", "EzrealW.png"), ("Arcane Shift", "EzrealE.png"), ("Trueshot Barrage", "EzrealR.png")));
    }

    private static ChampionGuideResponse Leona(int queueId)
    {
        var tank = new GuideBuild([Item(3068, "Sunfire Aegis"), Item(3111, "Mercury's Treads"), Item(3190, "Locket of the Iron Solari"), Item(3109, "Knight's Vow"), Item(3075, "Thornmail"), Item(3065, "Spirit Visage")], 61, 57.4, "tank");
        var ap = new GuideBuild([Item(6653, "Liandry's Torment"), Item(3020, "Sorcerer's Shoes"), Item(3157, "Zhonya's Hourglass"), Item(4645, "Shadowflame"), Item(3089, "Rabadon's Deathcap")], 18, 44.4, "ap");

        return new ChampionGuideResponse(
            89,
            queueId,
            "16.24",
            "26.24",
            214,
            54.7,
            [tank, ap],
            [],
            Spells(),
            [new GuideRunes(Perk("Aftershock", "Resolve/VeteranAftershock/VeteranAftershock"), Perk("Inspiration", "7203_Whimsy"), 133, 56.4)],
            queueId != Queues.Mayhem ? [] :
            [
                Augment(1062, "Omni Soul", "prismatic", "cherry/augments/icons/omnisoul", 22, 5, "Gain three random Dragon Souls."),
                Augment(2132, "Warlock Juicebox", "gold", "kiwi/augments/icons/warlockjuicebox", 41, 4, "Your abilities heal you for part of the damage they deal."),
                Augment(3129, "Sap Magic", "gold", "kiwi/augments/icons/mercysstrike", 33, 3, "Hitting champions with abilities takes some of their health."),
                Augment(1181, "Heavy Hitter", "silver", "cherry/augments/icons/heavyhitter", 46, 3, "Your attacks deal more damage the more health you have."),
            ],
            null,
            [
                new GuideStyle("tank", "Tank", 171, 56.1, 79.9, [tank]),
                new GuideStyle("ap", "AP", 43, 46.5, 20.1, [ap]),
            ],
            ["16.24"],
            ["26.24"],
            [
                WithBoots(Set("tank", "Tank", 171, 79.9, 56.1, 98, 57.1,
                    Place(1, 160, (3068, "Sunfire Aegis", 70.6), (6665, "Jak'Sho, The Protean", 17.5), (3084, "Heartsteel", 11.9)),
                    Place(2, 141, (3190, "Locket of the Iron Solari", 69.5), (3109, "Knight's Vow", 30.5)),
                    Place(3, 120, (3109, "Knight's Vow", 81.7), (3075, "Thornmail", 18.3)),
                    Place(4, 84, (3075, "Thornmail", 45.2), (3065, "Spirit Visage", 33.3), (3143, "Randuin's Omen", 21.5)),
                    Place(5, 55, (3065, "Spirit Visage", 54.5), (3143, "Randuin's Omen", 45.5)),
                    Place(6, 29, (3143, "Randuin's Omen", 58.6), (3742, "Dead Man's Plate", 41.4))),
                    1, 166, (3111, "Mercury's Treads", 62), (3047, "Plated Steelcaps", 34.3)) with { Runes = TankPage(), Skills = Skills("WQE", "QWEWWRWQWQRQQEEREE", 118, 72.4, 57.6), Start = Start(102, 63.8, (1001, "Boots", 1), (1029, "Cloth Armor", 1), (2003, "Health Potion", 2)) },
                Set("ap", "AP", 43, 20.1, 46.5, 21, null,
                    Place(1, 40, (6653, "Liandry's Torment", 80), (3116, "Rylai's Crystal Scepter", 20)),
                    Place(2, 33, (3157, "Zhonya's Hourglass", 72.7), (3165, "Morellonomicon", 27.3)),
                    Place(3, 27, (4645, "Shadowflame", 77.8), (3089, "Rabadon's Deathcap", 22.2)),
                    Place(4, 12, (3089, "Rabadon's Deathcap", 66.7), (3135, "Void Staff", 33.3))),
            ],
            [Boots(3111, "Mercury's Treads", 124, 57.9), Boots(3047, "Plated Steelcaps", 66, 30.8), Boots(3020, "Sorcerer's Shoes", 12, 5.6)],
            [
                new GuideSituation("magic", "Mostly magic damage", 61, [More(3065, "Spirit Visage", 43, 70.5, 33.1), More(4401, "Force of Nature", 17, 27.9, 6.2)]),
                new GuideSituation("physical", "Mostly physical damage", 44, [More(3075, "Thornmail", 28, 63.6, 38.2), More(3143, "Randuin's Omen", 18, 40.9, 19.4)]),
            ],
            Abilities(("Shield of Daybreak", "LeonaShieldOfDaybreak.png"), ("Eclipse", "LeonaSolarBarrier.png"), ("Zenith Blade", "LeonaZenithBlade.png"), ("Solar Flare", "LeonaSolarFlare.png")));
    }
}
