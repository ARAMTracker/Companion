using System.Text.Json;
using AramTrackerCompanion.Api;

namespace AramTrackerCompanion.Tracking;

// The League client's own timeline of a finished game (lol-match-history/v1/game-timelines/{gameId}): every player's
// skill order and what they bought, in order. They go with the game for the website's build guide: the order players
// level their abilities in, the order items are bought in, and what players start with.
internal static class ClientTimeline
{
    private const string Slots = "QWER";

    private const int MaxLevels = 18;

    private const int MostPurchases = 80;

    // Puts each player's skill order and purchases on their part of the game, and says what was found, for the log.
    public static string Apply(MatchSubmission match, JsonElement? timeline, JsonElement game)
    {
        if (timeline is not { ValueKind: JsonValueKind.Object } root)
        {
            return "no timeline";
        }

        if (Frames(root) is not { } frames)
        {
            return $"no frames, only {string.Join(", ", root.EnumerateObject().Select(p => p.Name).Take(10))}";
        }

        var skills = new Dictionary<long, string>();
        var bought = new Dictionary<long, List<long[]>>();
        var types = new SortedSet<string>();
        var events = 0;

        foreach (var frame in frames.EnumerateArray())
        {
            if (frame.ValueKind != JsonValueKind.Object || !frame.TryGetProperty("events", out var list) || list.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var item in list.EnumerateArray())
            {
                events++;

                if (item.ValueKind != JsonValueKind.Object || Text(item, "type") is not { } type)
                {
                    continue;
                }

                types.Add(type);

                if (Number(item, "participantId") is { } player)
                {
                    Add(type, item, player, skills, bought);
                }
            }
        }

        var withSkills = 0;
        var withPurchases = 0;

        foreach (var (participantId, puuid) in MatchMapper.Puuids(game))
        {
            if (match.Participants.FirstOrDefault(p => p.Puuid == puuid) is not { } mine)
            {
                continue;
            }

            if (skills.TryGetValue(participantId, out var order))
            {
                mine.Skills = order.Length > MaxLevels ? order[..MaxLevels] : order;
                withSkills++;
            }

            if (bought.TryGetValue(participantId, out var purchases) && purchases.Count > 0)
            {
                mine.Purchases = [.. purchases.Take(MostPurchases)];
                withPurchases++;
            }
        }

        return $"{frames.GetArrayLength()} frames, {events} events ({string.Join(", ", types.Take(14))}), skill orders for {withSkills}, purchases for {withPurchases}";
    }

    // A skill point (not an evolution, like Kha'Zix's), an item bought, or a purchase undone: the last of that item goes.
    private static void Add(string type, JsonElement item, long player, Dictionary<long, string> skills, Dictionary<long, List<long[]>> bought)
    {
        switch (type)
        {
            case "SKILL_LEVEL_UP" when (Text(item, "levelUpType") ?? "NORMAL") == "NORMAL" && Number(item, "skillSlot") is { } slot && slot is >= 1 and <= 4:
                skills[player] = skills.GetValueOrDefault(player, "") + Slots[(int)slot - 1];
                break;

            case "ITEM_PURCHASED" when Number(item, "itemId") is { } id && id > 0:
                var list = bought.TryGetValue(player, out var existing) ? existing : bought[player] = [];
                list.Add([id, Math.Max(0, Number(item, "timestamp") ?? 0) / 1000]);
                break;

            case "ITEM_UNDO" when Number(item, "beforeId") is { } undone && undone > 0 && bought.TryGetValue(player, out var those):
                var last = those.FindLastIndex(p => p[0] == undone);
                if (last >= 0)
                {
                    those.RemoveAt(last);
                }

                break;
        }
    }

    // The frames, at the top as the client has them, or under "info" as Riot's API does.
    private static JsonElement? Frames(JsonElement root)
    {
        if (root.TryGetProperty("frames", out var frames) && frames.ValueKind == JsonValueKind.Array)
        {
            return frames;
        }

        return root.TryGetProperty("info", out var info) && info.ValueKind == JsonValueKind.Object
            && info.TryGetProperty("frames", out var inner) && inner.ValueKind == JsonValueKind.Array
                ? inner
                : null;
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static long? Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? number : null;
}
