using System.Globalization;
using System.Text.Json;
using AramTrackerCompanion.Tracking;

namespace AramTrackerCompanion.Game;

// Turns the client's JSON into the app's records. The client's API is undocumented and changes, so every read
// tolerates a missing field or a different shape, and gives back less rather than failing.
internal static class GameReaders
{
    private const string CommunityDragonBase = "https://raw.communitydragon.org/latest/plugins/rcp-be-lol-game-data/global/default/";
    private const string ClientAssetPrefix = "/lol-game-data/assets/";

    public static Summoner? ReadSummoner(JsonElement? element)
    {
        if (element is not { ValueKind: JsonValueKind.Object } summoner || J.Str(summoner, "puuid") is not { Length: > 0 } puuid)
        {
            return null;
        }

        return new Summoner(
            puuid,
            J.Str(summoner, "gameName") ?? J.Str(summoner, "displayName") ?? "",
            J.Str(summoner, "tagLine") ?? "",
            J.Int(summoner, "summonerLevel") ?? 0,
            J.Int(summoner, "profileIconId") ?? 0);
    }

    // The list answer of lol-match-history: games.games[], each with only the player's own participant.
    public static List<RecentGame> ReadRecentGames(JsonElement? element)
    {
        var games = new List<RecentGame>();

        if (element is not { ValueKind: JsonValueKind.Object } history
            || !history.TryGetProperty("games", out var page)
            || page.ValueKind != JsonValueKind.Object)
        {
            return games;
        }

        foreach (var game in J.Arr(page, "games"))
        {
            if (J.Long(game, "gameId") is not { } gameId
                || J.Int(game, "queueId") is not { } queueId
                || J.Arr(game, "participants").FirstOrDefault() is not { ValueKind: JsonValueKind.Object } participant
                || !participant.TryGetProperty("stats", out var stats)
                || stats.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var duration = J.Int(game, "gameDuration") ?? 0;
            games.Add(new RecentGame(
                gameId,
                MatchMapper.MatchId(game) ?? gameId.ToString(CultureInfo.InvariantCulture),
                queueId,
                J.Long(game, "gameCreation") ?? 0,
                duration,
                J.Int(participant, "championId") ?? 0,
                J.Bool(stats, "win") ?? false,
                J.Int(stats, "kills") ?? 0,
                J.Int(stats, "deaths") ?? 0,
                J.Int(stats, "assists") ?? 0,
                J.Long(stats, "totalDamageDealtToChampions") ?? 0,
                Remake: duration is > 0 and < 240 || J.Bool(stats, "gameEndedInEarlySurrender") == true));
        }

        return games.OrderByDescending(game => game.StartedAt).ToList();
    }

    public static ChampSelectInfo? ReadChampSelect(JsonElement? element)
    {
        if (element is not { ValueKind: JsonValueKind.Object } session || J.Int(session, "localPlayerCellId") is not { } localCell)
        {
            return null;
        }

        var team = J.Arr(session, "myTeam")
            .Where(member => member.ValueKind == JsonValueKind.Object)
            .Select(member =>
            {
                var cell = J.Int(member, "cellId") ?? -1;
                return new ChampSelectMember(
                    cell,
                    J.Str(member, "puuid") is { Length: > 0 } puuid ? puuid : null,
                    J.Str(member, "gameName") is { Length: > 0 } name ? name : null,
                    J.Str(member, "tagLine") is { Length: > 0 } tag ? tag : null,
                    Math.Max(0, J.Int(member, "championId") ?? 0),
                    Math.Max(0, J.Int(member, "selectedSkinId") ?? 0),
                    cell == localCell,
                    string.Equals(J.Str(member, "nameVisibilityType"), "HIDDEN", StringComparison.OrdinalIgnoreCase));
            })
            .ToList();

        var bench = J.Arr(session, "benchChampions")
            .Select(champion => champion.ValueKind == JsonValueKind.Object ? J.Int(champion, "championId") ?? 0 : 0)
            .Where(id => id > 0)
            .ToList();

        var trades = J.Arr(session, "trades")
            .Where(trade => trade.ValueKind == JsonValueKind.Object)
            .Select(trade => new ChampSelectTrade(J.Long(trade, "id") ?? 0, J.Int(trade, "cellId") ?? -1, J.Str(trade, "state") ?? ""))
            .ToList();

        var timerPhase = "";
        long endsAt = 0;

        if (session.TryGetProperty("timer", out var timer) && timer.ValueKind == JsonValueKind.Object)
        {
            timerPhase = J.Str(timer, "phase") ?? "";
            var left = J.Dbl(timer, "adjustedTimeLeftInPhase") ?? 0;
            var now = J.Dbl(timer, "internalNowInEpoch") is > 0 and var clientNow ? clientNow : DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            endsAt = left > 0 ? (long)(now + left) : 0;
        }

        return new ChampSelectInfo(
            localCell,
            team,
            bench,
            J.Bool(session, "benchEnabled") ?? bench.Count > 0,
            J.Bool(session, "allowRerolling") == false ? null : J.Int(session, "rerollsRemaining"),
            timerPhase,
            endsAt,
            trades,
            J.Bool(session, "allowSubsetChampionPicks") ?? false);
    }

    // lol-lobby-team-builder/champ-select/v1/subset-champion-list: the champions offered to the player, as ids. The
    // client answers 404 when there are none.
    public static List<int> ReadOffered(JsonElement? element) => element is not { ValueKind: JsonValueKind.Array } list ? [] :
        [.. list.EnumerateArray().Where(id => id.ValueKind == JsonValueKind.Number && id.TryGetInt32(out var value) && value > 0).Select(id => id.GetInt32()).Distinct()];

    public static List<LobbyMember> ReadLobby(JsonElement? element, string? myPuuid) => element is not { ValueKind: JsonValueKind.Object } lobby ? [] :
    [
        .. J.Arr(lobby, "members")
            .Where(m => J.Str(m, "puuid") is { Length: > 0 })
            .Select(m => new LobbyMember(
                J.Str(m, "puuid")!,
                J.Str(m, "gameName") is { Length: > 0 } name ? name : null,
                J.Str(m, "tagLine") is { Length: > 0 } tag ? tag : null,
                J.Int(m, "summonerIconId"),
                J.Str(m, "puuid") == myPuuid)),
    ];

    public static int? ReadQueueId(JsonElement? gameflowSession) =>
        GameData(gameflowSession) is { } gameData
        && gameData.TryGetProperty("queue", out var queue)
        && queue.ValueKind == JsonValueKind.Object
            ? J.Int(queue, "id") is > 0 and var id ? id : null
            : null;

    public static long? ReadGameId(JsonElement? gameflowSession) =>
        GameData(gameflowSession) is { } gameData && J.Long(gameData, "gameId") is > 0 and var id ? id : null;

    // teamOne and teamTwo of the gameflow session: who plays what, without names.
    public static List<GamePlayer> ReadGamePlayers(JsonElement? gameflowSession, string? myPuuid)
    {
        var players = new List<GamePlayer>();

        if (GameData(gameflowSession) is not { } gameData)
        {
            return players;
        }

        foreach (var (property, teamId) in new[] { ("teamOne", 100), ("teamTwo", 200) })
        {
            foreach (var member in J.Arr(gameData, property))
            {
                if (member.ValueKind != JsonValueKind.Object || J.Str(member, "puuid") is not { Length: > 0 } puuid)
                {
                    continue;
                }

                players.Add(new GamePlayer(
                    puuid,
                    teamId,
                    J.Int(member, "championId") ?? 0,
                    J.Int(member, "lastSelectedSkinIndex") ?? 0,
                    null,
                    null,
                    puuid == myPuuid));
            }
        }

        return players;
    }

    public static LiveGameInfo? ReadLiveGame(JsonElement? element, Summoner? me)
    {
        if (element is not { ValueKind: JsonValueKind.Object } data)
        {
            return null;
        }

        string? activeName = null;
        double? gold = null;
        LiveAbilities? abilities = null;

        if (data.TryGetProperty("activePlayer", out var active) && active.ValueKind == JsonValueKind.Object)
        {
            activeName = J.Str(active, "riotId") ?? J.Str(active, "summonerName");
            gold = J.Dbl(active, "currentGold");
            abilities = ReadAbilities(active);
        }

        var myRiotId = me is null ? null : $"{me.GameName}#{me.TagLine}";
        var players = new List<LivePlayer>();
        // Every name the game's list of events may use for the player, and for each other player their champion.
        var myNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var champions = new Dictionary<string, (string Alias, string Name, string Team)>(StringComparer.OrdinalIgnoreCase);

        foreach (var player in J.Arr(data, "allPlayers"))
        {
            if (player.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var riotId = J.Str(player, "riotId") ?? J.Str(player, "summonerName") ?? "";
            var gameName = J.Str(player, "riotIdGameName") ?? riotId.Split('#')[0];
            var tagLine = J.Str(player, "riotIdTagLine") ?? (riotId.Contains('#') ? riotId[(riotId.IndexOf('#') + 1)..] : "");
            var raw = J.Str(player, "rawChampionName");
            const string RawPrefix = "game_character_displayname_";

            var scores = player.TryGetProperty("scores", out var s) && s.ValueKind == JsonValueKind.Object ? s : default;
            var items = J.Arr(player, "items")
                .Where(item => item.ValueKind == JsonValueKind.Object)
                .Select(item => new LiveItem(J.Int(item, "itemID") ?? 0, J.Str(item, "displayName") ?? "", J.Int(item, "slot") ?? 0, Math.Max(1, J.Int(item, "count") ?? 1), J.Int(item, "price")))
                .Where(item => item.Id > 0)
                .OrderBy(item => item.Slot)
                .ToList();

            var isMe = riotId.Length > 0 && (string.Equals(riotId, activeName, StringComparison.OrdinalIgnoreCase) || string.Equals(riotId, myRiotId, StringComparison.OrdinalIgnoreCase));

            var alias = raw is not null && raw.StartsWith(RawPrefix, StringComparison.Ordinal) ? raw[RawPrefix.Length..] : null;

            foreach (var name in new[] { riotId, gameName, tagLine.Length > 0 ? $"{gameName}#{tagLine}" : null, J.Str(player, "summonerName") })
            {
                if (!isMe && !string.IsNullOrWhiteSpace(name) && alias is not null)
                {
                    champions[name.Trim()] = (alias, J.Str(player, "championName") ?? alias, J.Str(player, "team") ?? "");
                }
            }

            if (isMe)
            {
                foreach (var name in new[] { riotId, gameName, tagLine.Length > 0 ? $"{gameName}#{tagLine}" : null, J.Str(player, "summonerName") })
                {
                    if (!string.IsNullOrWhiteSpace(name))
                    {
                        myNames.Add(name.Trim());
                    }
                }
            }

            players.Add(new LivePlayer(
                gameName,
                tagLine,
                J.Str(player, "championName") ?? "",
                raw is not null && raw.StartsWith(RawPrefix, StringComparison.Ordinal) ? raw[RawPrefix.Length..] : null,
                J.Int(player, "skinID") ?? 0,
                J.Str(player, "team") ?? "",
                J.Int(player, "level") ?? 0,
                scores.ValueKind == JsonValueKind.Object ? J.Int(scores, "kills") ?? 0 : 0,
                scores.ValueKind == JsonValueKind.Object ? J.Int(scores, "deaths") ?? 0 : 0,
                scores.ValueKind == JsonValueKind.Object ? J.Int(scores, "assists") ?? 0 : 0,
                scores.ValueKind == JsonValueKind.Object ? J.Int(scores, "creepScore") ?? 0 : 0,
                items,
                J.Bool(player, "isDead") ?? false,
                J.Dbl(player, "respawnTimer") ?? 0,
                isMe));
        }

        if (players.Count == 0)
        {
            return null;
        }

        var gameData = data.TryGetProperty("gameData", out var g) && g.ValueKind == JsonValueKind.Object ? g : default;

        return new LiveGameInfo(
            gameData.ValueKind == JsonValueKind.Object ? J.Dbl(gameData, "gameTime") ?? 0 : 0,
            gameData.ValueKind == JsonValueKind.Object ? J.Str(gameData, "gameMode") ?? "" : "",
            players,
            gold,
            GameMoments.Read(data, myNames, players.Find(p => p.IsMe)?.Team, champions),
            abilities);
    }

    // activePlayer.abilities: Q, W, E and R, each with its abilityLevel. Null when any is missing.
    private static LiveAbilities? ReadAbilities(JsonElement active)
    {
        if (!active.TryGetProperty("abilities", out var abilities) || abilities.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        int? Level(string slot) =>
            abilities.TryGetProperty(slot, out var ability) && ability.ValueKind == JsonValueKind.Object ? J.Int(ability, "abilityLevel") : null;

        return Level("Q") is { } q && Level("W") is { } w && Level("E") is { } e && Level("R") is { } r ? new LiveAbilities(q, w, e, r) : null;
    }

    // The client's friend list (lol-chat/v1/friends), or one friend from it: only those in ARAM or Mayhem right now.
    public static List<LeagueFriend> ReadFriends(JsonElement? element) => element is not { ValueKind: JsonValueKind.Array } list ? [] :
        [.. list.EnumerateArray().Select(friend => ReadFriend(friend)).OfType<LeagueFriend>()];

    // Null for a friend who is offline, on their phone, in another game or another mode, or not in a game, queue or
    // lobby. The client writes the numbers in "lol" as text.
    public static LeagueFriend? ReadFriend(JsonElement friend)
    {
        if (friend.ValueKind != JsonValueKind.Object
            || J.Str(friend, "availability") is null or "offline" or "mobile"
            || J.Str(friend, "product") is { Length: > 0 } product && product != "league_of_legends"
            || !friend.TryGetProperty("lol", out var lol)
            || lol.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var queueId = (int?)Number(lol, "queueId");
        var status = J.Str(lol, "gameStatus") switch
        {
            "inGame" => "inGame",
            "championSelect" => "championSelect",
            "inQueue" => "inQueue",
            { } hosting when hosting.StartsWith("hosting_", StringComparison.Ordinal) => "lobby",
            _ => null,
        };
        var gameName = J.Str(friend, "gameName") is { Length: > 0 } riotName ? riotName : J.Str(friend, "name");
        var key = J.Str(friend, "pid") ?? J.Str(friend, "id") ?? J.Str(friend, "puuid");

        if (!Queues.IsTracked(queueId) || status is null || string.IsNullOrWhiteSpace(gameName) || key is null)
        {
            return null;
        }

        var playing = status == "inGame";

        return new LeagueFriend(
            key,
            gameName,
            J.Str(friend, "gameTag") is { Length: > 0 } tag ? tag : null,
            J.Int(friend, "icon"),
            status,
            queueId!.Value,
            playing && Number(lol, "championId") is > 0 and var champion ? (int)champion : null,
            playing && Number(lol, "timeStamp") is > 0 and var since ? since : null);
    }

    // A number the client may write as text.
    private static long? Number(JsonElement element, string name) =>
        J.Long(element, name) ?? (long.TryParse(J.Str(element, name), NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? number : null);

    // A finished game from lol-match-history/v1/games/{id}: all ten players.
    public static PostGameInfo? ReadPostGame(JsonElement? element, string? myPuuid)
    {
        if (element is not { ValueKind: JsonValueKind.Object } game
            || J.Long(game, "gameId") is not { } gameId
            || J.Int(game, "queueId") is not { } queueId)
        {
            return null;
        }

        var identities = new Dictionary<int, JsonElement>();

        foreach (var identity in J.Arr(game, "participantIdentities"))
        {
            if (J.Int(identity, "participantId") is { } id && identity.TryGetProperty("player", out var player) && player.ValueKind == JsonValueKind.Object)
            {
                identities[id] = player;
            }
        }

        var players = new List<PostGamePlayer>();
        var remade = false;

        foreach (var participant in J.Arr(game, "participants"))
        {
            if (participant.ValueKind != JsonValueKind.Object
                || !participant.TryGetProperty("stats", out var stats)
                || stats.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            remade |= J.Bool(stats, "gameEndedInEarlySurrender") == true;
            identities.TryGetValue(J.Int(participant, "participantId") ?? -1, out var identity);
            var hasIdentity = identity.ValueKind == JsonValueKind.Object;
            var puuid = hasIdentity ? J.Str(identity, "puuid") : null;

            players.Add(new PostGamePlayer(
                hasIdentity ? J.Str(identity, "gameName") : null,
                hasIdentity ? J.Str(identity, "tagLine") : null,
                J.Int(participant, "teamId") ?? 0,
                J.Int(participant, "championId") ?? 0,
                J.Bool(stats, "win") ?? false,
                J.Int(stats, "kills") ?? 0,
                J.Int(stats, "deaths") ?? 0,
                J.Int(stats, "assists") ?? 0,
                J.Long(stats, "totalDamageDealtToChampions") ?? 0,
                J.Long(stats, "totalDamageTaken") ?? 0,
                J.Long(stats, "totalHeal") ?? 0,
                J.Long(stats, "goldEarned") ?? 0,
                (J.Int(stats, "totalMinionsKilled") ?? 0) + (J.Int(stats, "neutralMinionsKilled") ?? 0),
                J.Int(stats, "champLevel") ?? 0,
                Enumerable.Range(0, 7).Select(slot => J.Int(stats, $"item{slot}") ?? 0).Where(id => id > 0).ToList(),
                Enumerable.Range(1, 6).Select(slot => J.Int(stats, $"playerAugment{slot}") ?? 0).Where(id => id > 0).ToList(),
                puuid is not null && puuid == myPuuid));
        }

        if (players.Count == 0)
        {
            return null;
        }

        var duration = J.Int(game, "gameDuration") ?? 0;

        return new PostGameInfo(
            gameId,
            MatchMapper.MatchId(game) ?? gameId.ToString(CultureInfo.InvariantCulture),
            queueId,
            duration,
            J.Long(game, "gameCreation") ?? 0,
            players,
            remade || duration is > 0 and < 240);
    }

    public static Dictionary<int, AugmentInfo> ReadAugments(JsonElement? element)
    {
        var augments = new Dictionary<int, AugmentInfo>();

        if (element is not { ValueKind: JsonValueKind.Array } list)
        {
            return augments;
        }

        foreach (var augment in list.EnumerateArray())
        {
            if (J.Int(augment, "id") is not { } id || id <= 0)
            {
                continue;
            }

            // A few entries in the client's list have a blank name: their icon is kept, and the name left to the website.
            var name = J.Str(augment, "nameTRA")?.Trim() ?? "";

            augments[id] = new AugmentInfo(id, name, AssetUrl(J.Str(augment, "augmentSmallIconPath")), Rarity(J.Str(augment, "rarity")));
        }

        return augments;
    }

    public static HashSet<int>? ReadIds(JsonElement? element) =>
        element is { ValueKind: JsonValueKind.Array } list
            ? list.EnumerateArray().Where(id => id.ValueKind == JsonValueKind.Number && id.TryGetInt32(out _)).Select(id => id.GetInt32()).Where(id => id > 0).ToHashSet()
            : null;

    // Owned, free this week or rented: the champions a reroll can give.
    public static HashSet<int>? ReadPool(JsonElement? element)
    {
        if (element is not { ValueKind: JsonValueKind.Array } list)
        {
            return null;
        }

        var pool = new HashSet<int>();

        foreach (var champion in list.EnumerateArray())
        {
            if (J.Int(champion, "id") is not { } id || id <= 0)
            {
                continue;
            }

            var ownership = champion.TryGetProperty("ownership", out var o) && o.ValueKind == JsonValueKind.Object ? o : default;
            var owned = ownership.ValueKind == JsonValueKind.Object
                && (J.Bool(ownership, "owned") == true
                    || (ownership.TryGetProperty("rental", out var rental) && rental.ValueKind == JsonValueKind.Object && J.Bool(rental, "rented") == true));

            if (owned || J.Bool(champion, "freeToPlay") == true)
            {
                pool.Add(id);
            }
        }

        return pool;
    }

    public static Dictionary<int, int> ReadMastery(JsonElement? element)
    {
        var mastery = new Dictionary<int, int>();

        if (element is { ValueKind: JsonValueKind.Array } list)
        {
            foreach (var row in list.EnumerateArray())
            {
                if (row.ValueKind == JsonValueKind.Object && J.Int(row, "championId") is > 0 and var id)
                {
                    mastery[id] = J.Int(row, "championPoints") ?? 0;
                }
            }
        }

        return mastery;
    }

    public static Dictionary<int, (string Alias, string Name, IReadOnlyList<string> Roles)> ReadClientChampions(JsonElement? element)
    {
        var champions = new Dictionary<int, (string, string, IReadOnlyList<string>)>();

        if (element is { ValueKind: JsonValueKind.Array } list)
        {
            foreach (var row in list.EnumerateArray())
            {
                if (row.ValueKind == JsonValueKind.Object
                    && J.Int(row, "id") is > 0 and var id
                    && J.Str(row, "alias") is { Length: > 0 } alias
                    && J.Str(row, "name") is { Length: > 0 } name)
                {
                    champions[id] = (alias, name, J.Arr(row, "roles").Where(r => r.ValueKind == JsonValueKind.String).Select(r => r.GetString()!).ToList());
                }
            }
        }

        return champions;
    }

    // A client asset path as its public CommunityDragon copy, so the page can show it without the client's password.
    public static string? AssetUrl(string? clientPath) =>
        clientPath is { Length: > 0 } && clientPath.StartsWith(ClientAssetPrefix, StringComparison.OrdinalIgnoreCase)
            ? CommunityDragonBase + clientPath[ClientAssetPrefix.Length..].ToLowerInvariant()
            : null;

    private static string? Rarity(string? rarity) => rarity switch
    {
        "kSilver" => "silver",
        "kGold" => "gold",
        "kPrismatic" => "prismatic",
        _ => null,
    };

    private static JsonElement? GameData(JsonElement? gameflowSession) =>
        gameflowSession is { ValueKind: JsonValueKind.Object } session
        && session.TryGetProperty("gameData", out var gameData)
        && gameData.ValueKind == JsonValueKind.Object
            ? gameData
            : null;
}

// Small, forgiving JSON reads.
internal static class J
{
    public static string? Str(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    public static int? Int(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number)
            ? (int)Math.Clamp(number, int.MinValue, int.MaxValue)
            : null;

    public static long? Long(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number)
            ? number
            : null;

    public static double? Dbl(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out var number)
            ? number
            : null;

    public static bool? Bool(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? value.GetBoolean()
            : null;

    public static IEnumerable<JsonElement> Arr(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Array
            ? value.EnumerateArray()
            : [];
}
