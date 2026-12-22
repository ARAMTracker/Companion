using System.Text.Json;
using AramTrackerCompanion.Lcu;

namespace AramTrackerCompanion.Game;

// A made-up client, so the window can be seen without queueing: "--demo" plays an evening by itself, and the practice
// client lets the player go through one. Nothing from it is uploaded: match tracking only ever reads the real client.
internal sealed class DemoLeagueConnector(DemoEvening evening) : ILeagueConnector
{
    public bool MadeUp => true;

    public ILeagueSource? TryConnect() => new DemoLeagueSource(evening);
}

// Answers like the League client does, from a made-up evening.
internal sealed class DemoLeagueSource(DemoEvening evening) : ILeagueSource
{
    private const string PhaseEvent = "OnJsonApiEvent_lol-gameflow_v1_gameflow-phase";
    private const string ChampSelectEvent = "OnJsonApiEvent_lol-champ-select_v1_session";
    private const string GameflowEvent = "OnJsonApiEvent_lol-gameflow_v1_session";
    private const string LobbyEvent = "OnJsonApiEvent_lol-lobby_v2_lobby";
    private static readonly TimeSpan Pace = TimeSpan.FromMilliseconds(250);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string MyPuuid = Puuid(0);

    private static readonly string[] AllyNames = ["Poro Rider#EUW", "Windwall Wanda#0001", "Shadow Clone#ZZZ", "Piltover Pat#EUW"];

    private static readonly (int Champion, string Player)[] Enemies =
    [
        (12, "Cow Tipping#MOO"),
        (101, "Long Range Lee#EUW"),
        (222, "Get Excited#BOOM"),
        (86, "Spin To Win#DMC"),
        (25, "Binding Betty#EUW"),
    ];

    private static readonly int[] UsualBuild = [3068, 3111, 3190, 3109, 3075, 3065];

    public Task<JsonElement?> ReadAsync(string path, CancellationToken cancellation)
    {
        path = path.TrimStart('/');
        var questionMark = path.IndexOf('?', StringComparison.Ordinal);
        var bare = questionMark < 0 ? path : path[..questionMark];

        object? answer = bare switch
        {
            "lol-summoner/v1/current-summoner" => new { puuid = MyPuuid, gameName = "Demo Player", tagLine = "DEMO", summonerLevel = 214, profileIconId = 6012 },
            "lol-gameflow/v1/gameflow-phase" => evening.Phase,
            "lol-gameflow/v1/session" => Gameflow(),
            "lol-lobby/v2/lobby" => Lobby(),
            "lol-champ-select/v1/session" => evening.Phase == "ChampSelect" ? ChampSelect() : null,
            "lol-champ-select/v1/pickable-champion-ids" => DemoEvening.Owned,
            "lol-game-data/assets/v1/cherry-augments.json" => Augments,
            "lol-champions/v1/owned-champions-minimal" => DemoEvening.Owned.Select(id => new { id, ownership = new { owned = true } }).ToArray(),
            "lol-champion-mastery/v1/local-player/champion-mastery" => new object[]
            {
                new { championId = 89, championPoints = 186_000 },
                new { championId = 81, championPoints = 54_000 },
                new { championId = 63, championPoints = 32_000 },
                new { championId = 14, championPoints = 8_000 },
            },
            "lol-match-history/v1/products/lol/current-summoner/matches" => History(),
            "lol-chat/v1/friends" => Friends(),
            _ when bare.StartsWith("lol-match-history/v1/games/", StringComparison.Ordinal) && long.TryParse(bare[(bare.LastIndexOf('/') + 1)..], out var asked) =>
                evening.Played.FirstOrDefault(g => g.Id == asked) is { } game ? FinishedGame(game) : null,
            _ when bare.StartsWith("lol-summoner/v2/summoners/puuid/", StringComparison.Ordinal) => NameFor(Uri.UnescapeDataString(bare[(bare.LastIndexOf('/') + 1)..])),
            _ => null,
        };

        return Task.FromResult<JsonElement?>(answer is null ? null : JsonSerializer.SerializeToElement(answer, Json));
    }

    public async Task ListenAsync(IReadOnlyCollection<string> events, Func<LeagueEvent, Task> onEvent, CancellationToken cancellation)
    {
        string? phase = null;
        string? session = null;
        int? queue = null;
        int? party = null;
        long? game = null;

        while (!cancellation.IsCancellationRequested)
        {
            var current = evening.Phase;

            // Another game straight after this one: the client goes through the lobby in between, and so does this.
            if (current == phase && current == "ChampSelect" && evening.GameId != game)
            {
                phase = null;
            }

            if (current != phase)
            {
                if (session is not null)
                {
                    await onEvent(new LeagueEvent(ChampSelectEvent, "/lol-champ-select/v1/session", "Delete", default));
                    session = null;
                }

                phase = current;
                game = evening.GameId;
                await onEvent(new LeagueEvent(PhaseEvent, "/lol-gameflow/v1/gameflow-phase", "Update", JsonSerializer.SerializeToElement(phase, Json)));
            }

            if (evening.QueueId != queue)
            {
                queue = evening.QueueId;
                await onEvent(new LeagueEvent(GameflowEvent, "/lol-gameflow/v1/session", "Update", JsonSerializer.SerializeToElement(Gameflow(), Json)));
            }

            if (evening.Party != party)
            {
                party = evening.Party;
                await onEvent(new LeagueEvent(LobbyEvent, "/lol-lobby/v2/lobby", "Update", JsonSerializer.SerializeToElement(Lobby(), Json)));
            }

            if (current == "ChampSelect")
            {
                var json = JsonSerializer.Serialize(ChampSelect() with { Timer = null }, Json);

                if (json != session)
                {
                    session = json;
                    await onEvent(new LeagueEvent(ChampSelectEvent, "/lol-champ-select/v1/session", "Update", JsonSerializer.SerializeToElement(ChampSelect(), Json)));
                }
            }

            await Task.Delay(Pace, cancellation);
        }
    }

    public Task<JsonElement?> ReadLiveGameAsync(CancellationToken cancellation) =>
        Task.FromResult<JsonElement?>(evening.GameMinutes is { } minutes ? JsonSerializer.SerializeToElement(LiveGame(minutes), Json) : null);

    public void Dispose()
    {
    }

    // The five on the player's side: theirs first.
    private List<(string Puuid, int Champion, int Skin, string Player)> Team(int mine) =>
        [(MyPuuid, mine, evening.Skin, "Demo Player#DEMO"), .. evening.Allies.Select((champion, i) => (Puuid(i + 1), champion, 0, AllyNames[i]))];

    // The client names nobody here: the names are looked up.
    private object Lobby() => new
    {
        members = Enumerable.Range(0, evening.Party + 1).Select(i => new { puuid = Puuid(i), summonerName = "", summonerIconId = i == 0 ? 6012 : 4895 + i }).ToArray(),
    };

    private object Gameflow() => new
    {
        phase = evening.Phase,
        gameData = new
        {
            gameId = evening.GameId,
            queue = new { id = evening.QueueId },
            teamOne = Team(evening.Mine).Select(m => new { puuid = m.Puuid, championId = m.Champion, lastSelectedSkinIndex = m.Skin }).ToArray(),
            teamTwo = Enemies.Select((e, i) => new { puuid = Puuid(10 + i), championId = e.Champion, lastSelectedSkinIndex = 0 }).ToArray(),
        },
    };

    private ChampSelectSession ChampSelect()
    {
        // The player sits third, as they might.
        int[] cells = [2, 1, 0, 3, 4];

        return new ChampSelectSession(
            2,
            [.. Team(evening.Mine).Select((m, i) => new Member(cells[i], m.Puuid, i == 0 ? "Demo Player" : "", i == 0 ? "DEMO" : "", m.Champion, (m.Champion * 1000) + m.Skin, "VISIBLE"))],
            [.. evening.Bench.Select(id => new Bench(id))],
            true,
            true,
            evening.Rerolls,
            [new Trade(1, 0, "AVAILABLE"), new Trade(2, 1, "AVAILABLE")],
            new ChampSelectTimer("FINALIZATION", evening.SelectSecondsLeft * 1000, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
    }

    private const string DemoSkills = "EQWEEREQEQRQQWWRWW";

    private object LiveGame(double minutes)
    {
        var build = evening.Build?.Invoke(evening.Mine) is { Count: > 0 } usual ? usual : UsualBuild;
        var players = Team(evening.Mine).Select((m, i) => LivePlayer(m.Player, m.Champion, "ORDER", m.Skin, minutes, i == 0 ? build : UsualBuild, i, i == 0))
            .Concat(Enemies.Select((e, i) => LivePlayer(e.Player, e.Champion, "CHAOS", 0, minutes, UsualBuild, i + 5, false)));

        // The made-up player levels E, then Q, then W, now and then a point behind, so the next point shows.
        var level = Level(minutes);
        var spent = DemoSkills[..Math.Min(DemoSkills.Length, (int)minutes % 3 == 0 ? level - 1 : level)];
        object Ability(char slot) => new { abilityLevel = spent.Count(c => c == slot) };

        return new
        {
            activePlayer = new
            {
                riotId = "Demo Player#DEMO",
                currentGold = Math.Round(400 + (minutes * 137 % 1500), 1),
                level,
                // Keyed as the game keys them: the names of an object's properties would come out as q, w, e and r.
                abilities = new Dictionary<string, object> { ["Q"] = Ability('Q'), ["W"] = Ability('W'), ["E"] = Ability('E'), ["R"] = Ability('R') },
            },
            allPlayers = players.ToArray(),
            // The game writes these keys in PascalCase, which the camelCase this answers in would change.
            events = new Dictionary<string, object> { ["Events"] = Events(minutes * 60).ToArray() },
            gameData = new { gameMode = "KIWI", gameTime = Math.Round(minutes * 60, 1), mapNumber = 12 },
        };
    }

    // What has happened so far, as the game lists it: first blood, a run of five kills, a triple with the ace, and late
    // on a quadra, or a penta every other game. Jinx gets the player three times, and they get Alistar three times.
    private IEnumerable<object> Events(double seconds)
    {
        const string Me = "Demo Player";
        var penta = evening.GameId % 2 == 1;

        IEnumerable<(double At, Dictionary<string, object> Event)> All()
        {
            Dictionary<string, object> Kill(string killer, string victim) => new() { ["EventName"] = "ChampionKill", ["KillerName"] = killer, ["VictimName"] = victim, ["Assisters"] = Array.Empty<string>() };
            Dictionary<string, object> Multi(int size) => new() { ["EventName"] = "Multikill", ["KillerName"] = Me, ["KillStreak"] = size };

            yield return (70, Kill(Me, "Cow Tipping"));
            yield return (70, new() { ["EventName"] = "FirstBlood", ["Recipient"] = Me });

            foreach (var (at, victim) in new[] { (140.0, "Spin To Win"), (200.0, "Binding Betty"), (262.0, "Long Range Lee"), (318.0, "Get Excited") })
            {
                yield return (at, Kill(Me, victim));
            }

            yield return (365, Kill("Get Excited", Me));
            yield return (450, Kill(Me, "Cow Tipping"));
            yield return (453, Kill(Me, "Binding Betty"));
            yield return (453, Multi(2));
            yield return (457, Kill(Me, "Long Range Lee"));
            yield return (457, Multi(3));
            yield return (457, new() { ["EventName"] = "Ace", ["Acer"] = Me, ["AcingTeam"] = "ORDER" });
            yield return (560, Kill("Spin To Win", Me));
            yield return (600, Kill("Get Excited", Me));

            string[] late = penta ? ["Cow Tipping", "Spin To Win", "Get Excited", "Binding Betty", "Long Range Lee"] : ["Cow Tipping", "Spin To Win", "Get Excited", "Binding Betty"];

            for (var i = 0; i < late.Length; i++)
            {
                yield return (690 + (i * 3), Kill(Me, late[i]));

                if (i > 0)
                {
                    yield return (690 + (i * 3), Multi(i + 1));
                }
            }

            yield return (780, Kill("Get Excited", Me));
        }

        return All().Where(e => e.At <= seconds).Select(e => (object)new Dictionary<string, object>(e.Event) { ["EventTime"] = e.At });
    }

    // The client's friend list: two playing Mayhem, one picking in ARAM, and some who don't count here.
    private static object[] Friends()
    {
        var started = DateTimeOffset.UtcNow.AddMinutes(-12).ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture);

        object Friend(string riotId, int icon, string availability, string status, int queue, int champion) => new
        {
            availability,
            gameName = riotId.Split('#')[0],
            gameTag = riotId.Split('#')[1],
            icon,
            pid = $"{riotId.Split('#')[0].Replace(" ", "", StringComparison.Ordinal).ToLowerInvariant()}@eu1.pvp.net",
            product = "league_of_legends",
            lol = new Dictionary<string, string>
            {
                ["gameStatus"] = status,
                ["queueId"] = queue.ToString(System.Globalization.CultureInfo.InvariantCulture),
                ["championId"] = status == "inGame" ? champion.ToString(System.Globalization.CultureInfo.InvariantCulture) : "",
                ["timeStamp"] = status == "inGame" ? started : "",
            },
        };

        return
        [
            Friend("Binding Betty#EUW", 4025, "dnd", "inGame", Queues.Mayhem, 25),
            Friend("Shadow Clone#ZZZ", 3478, "chat", "championSelect", Queues.Aram, 0),
            Friend("Windwall Wanda#0001", 5212, "chat", "inQueue", Queues.Mayhem, 0),
            Friend("Ranked Randy#EUW", 1111, "dnd", "inGame", 420, 64),
            Friend("Sleepy Sona#EUW", 4568, "offline", "outOfGame", Queues.Aram, 0),
        ];
    }

    private object LivePlayer(string riotId, int champion, string team, int skin, double minutes, IReadOnlyList<int> build, int seed, bool me)
    {
        var parts = riotId.Split('#');
        var (alias, name) = evening.NameOf(champion);
        var owned = Math.Clamp((int)(minutes / 2.6), 0, build.Count);

        return new
        {
            riotId,
            riotIdGameName = parts[0],
            riotIdTagLine = parts[1],
            championName = name,
            rawChampionName = "game_character_displayname_" + alias,
            skinID = skin,
            team,
            level = Level(minutes),
            isDead = false,
            respawnTimer = 0,
            scores = new
            {
                kills = (int)(minutes * (0.45 + (seed % 4 * 0.12))),
                deaths = (int)(minutes * (0.28 + (seed % 3 * 0.1))),
                assists = (int)(minutes * (me ? 1.2 : 0.6 + (seed % 5 * 0.1))),
                creepScore = (int)(minutes * 4.1),
                wardScore = 0,
            },
            items = build.Take(owned).Select((id, slot) => new { itemID = id, displayName = $"Item {id}", slot }).ToArray(),
        };
    }

    private static int Level(double minutes) => Math.Clamp(3 + (int)(minutes * 1.1), 3, 18);

    // All ten players of a game. The player's own numbers are the game's, and the others' are the same every time.
    private object FinishedGame(DemoGame game)
    {
        var team = Team(game.ChampionId);
        var names = team.Select(m => m.Player).Concat(Enemies.Select(e => e.Player)).ToArray();
        var champions = team.Select(m => m.Champion).Concat(Enemies.Select(e => e.Champion)).ToArray();
        var build = evening.Build?.Invoke(game.ChampionId) is { Count: > 0 } usual ? usual : UsualBuild;
        long[] damage = [game.Damage, 58_400, 61_900, 49_300, 46_100, 22_800, 61_000, 57_200, 33_900, 41_700];
        long[] taken = [game.Taken, 31_200, 36_700, 41_900, 29_800, 79_100, 28_700, 33_400, 62_300, 30_100];
        long[] heal = [14_100, 3_100, 6_800, 12_400, 9_200, 18_900, 2_300, 8_100, 15_700, 6_400];
        int[] kda = [game.Kills, game.Deaths, game.Assists, 15, 11, 16, 18, 8, 14, 11, 10, 13, 14, 7, 6, 4, 13, 14, 5, 11, 15, 9, 12, 8, 3, 9, 19, 2, 8, 22];

        return new
        {
            gameId = game.Id,
            platformId = "EUW1",
            queueId = game.QueueId,
            gameCreation = game.StartedAt.ToUnixTimeMilliseconds(),
            gameDuration = game.Seconds,
            participantIdentities = names.Select((name, i) => new
            {
                participantId = i + 1,
                player = new { puuid = i < 5 ? team[i].Puuid : Puuid(10 + i - 5), gameName = name.Split('#')[0], tagLine = name.Split('#')[1] },
            }).ToArray(),
            participants = champions.Select((champion, i) =>
            {
                var stats = new Dictionary<string, object>
                {
                    ["win"] = (i < 5) == game.Win,
                    ["kills"] = kda[i * 3],
                    ["deaths"] = kda[(i * 3) + 1],
                    ["assists"] = kda[(i * 3) + 2],
                    ["champLevel"] = 18,
                    ["goldEarned"] = 14_000 + (i * 731 % 4000),
                    ["totalDamageDealtToChampions"] = damage[i],
                    ["totalDamageTaken"] = taken[i],
                    ["totalHeal"] = heal[i],
                    ["totalMinionsKilled"] = 30 + (i * 7 % 25),
                    ["item6"] = 2052,
                };

                for (var slot = 0; slot < 6; slot++)
                {
                    stats[$"item{slot}"] = (i == 0 ? build : UsualBuild).ElementAtOrDefault(slot);
                }

                if (i == 0 && game.QueueId == Queues.Mayhem)
                {
                    stats["playerAugment1"] = 2132;
                    stats["playerAugment2"] = 1181;
                    stats["playerAugment3"] = 3129;
                    stats["playerAugment4"] = 1062;
                }

                return new { participantId = i + 1, teamId = i < 5 ? 100 : 200, championId = champion, stats };
            }).ToArray(),
        };
    }

    private object History() => new
    {
        games = new
        {
            games = evening.Played.Take(20).Select(g => new
            {
                gameId = g.Id,
                platformId = "EUW1",
                queueId = g.QueueId,
                gameCreation = g.StartedAt.ToUnixTimeMilliseconds(),
                gameDuration = g.Seconds,
                participants = new[]
                {
                    new { championId = g.ChampionId, stats = new { win = g.Win, kills = g.Kills, deaths = g.Deaths, assists = g.Assists, totalDamageDealtToChampions = g.Damage } },
                },
            }).ToArray(),
        },
    };

    private static object? NameFor(string puuid)
    {
        for (var i = 0; i < 5; i++)
        {
            var riotId = i < AllyNames.Length && Puuid(i + 1) == puuid ? AllyNames[i] : Puuid(10 + i) == puuid ? Enemies[i].Player : null;

            if (riotId is not null)
            {
                return new { puuid, gameName = riotId.Split('#')[0], tagLine = riotId.Split('#')[1] };
            }
        }

        return null;
    }

    private static string Puuid(int slot) => $"00000000-0000-4000-8000-{slot:D12}";

    private static readonly object[] Augments =
    [
        new { id = 2132, nameTRA = "Warlock Juicebox", rarity = "kGold", augmentSmallIconPath = "/lol-game-data/assets/ASSETS/UX/Kiwi/Augments/Icons/WarlockJuicebox_small.png" },
        new { id = 1181, nameTRA = "Heavy Hitter", rarity = "kSilver", augmentSmallIconPath = "/lol-game-data/assets/ASSETS/UX/Cherry/Augments/Icons/HeavyHitter_small.png" },
        new { id = 3129, nameTRA = "Sap Magic", rarity = "kGold", augmentSmallIconPath = "/lol-game-data/assets/ASSETS/UX/Kiwi/Augments/Icons/MercysStrike_small.png" },
        new { id = 1062, nameTRA = "Omni Soul", rarity = "kPrismatic", augmentSmallIconPath = "/lol-game-data/assets/ASSETS/UX/Cherry/Augments/Icons/OmniSoul_small.png" },
    ];

    private sealed record ChampSelectSession(
        int LocalPlayerCellId,
        List<Member> MyTeam,
        List<Bench> BenchChampions,
        bool BenchEnabled,
        bool AllowRerolling,
        int RerollsRemaining,
        List<Trade> Trades,
        ChampSelectTimer? Timer);

    private sealed record Member(int CellId, string Puuid, string GameName, string TagLine, int ChampionId, int SelectedSkinId, string NameVisibilityType);

    private sealed record Bench(int ChampionId);

    private sealed record Trade(long Id, int CellId, string State);

    private sealed record ChampSelectTimer(string Phase, double AdjustedTimeLeftInPhase, long InternalNowInEpoch);
}
