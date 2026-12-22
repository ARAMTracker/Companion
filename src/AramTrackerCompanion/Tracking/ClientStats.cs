using System.Text.Json;

namespace AramTrackerCompanion.Tracking;

// What numbers the League client has about a finished game, for the log: every stat key it gives, and any value whose
// name mentions snowballs, wherever it is. So a game shows what more could be sent, like Mark hits in Mayhem.
internal static class ClientStats
{
    // The stat keys of the players in a game from the match history, each once, in order.
    public static string Keys(JsonElement game)
    {
        var keys = new SortedSet<string>(StringComparer.Ordinal);

        if (game.TryGetProperty("participants", out var participants) && participants.ValueKind == JsonValueKind.Array)
        {
            foreach (var participant in participants.EnumerateArray())
            {
                if (participant.ValueKind == JsonValueKind.Object && participant.TryGetProperty("stats", out var stats) && stats.ValueKind == JsonValueKind.Object)
                {
                    keys.UnionWith(stats.EnumerateObject().Select(p => p.Name));
                }
            }
        }

        return keys.Count == 0 ? "none" : string.Join(", ", keys);
    }

    // The player's own numbers on the end-of-game screen (lol-end-of-game/v1/eog-stats-block), each with its value.
    public static string EndOfGame(JsonElement block)
    {
        if (block.ValueKind != JsonValueKind.Object)
        {
            return "none";
        }

        if (block.TryGetProperty("localPlayer", out var player) && player.ValueKind == JsonValueKind.Object
            && player.TryGetProperty("stats", out var stats) && stats.ValueKind == JsonValueKind.Object)
        {
            return string.Join(", ", stats.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal).Select(p => $"{p.Name}={p.Value}"));
        }

        return $"no localPlayer.stats, only {string.Join(", ", block.EnumerateObject().Select(p => p.Name).Take(15))}";
    }

    // Everyone on the end-of-game screen, team by team: how many numbers each has, and their healing and shielding on
    // teammates, which the match history doesn't have. No names.
    public static string Players(JsonElement block)
    {
        if (block.ValueKind != JsonValueKind.Object || !block.TryGetProperty("teams", out var teams) || teams.ValueKind != JsonValueKind.Array)
        {
            return "no teams";
        }

        var parts = new List<string>();

        foreach (var team in teams.EnumerateArray())
        {
            if (team.ValueKind != JsonValueKind.Object || !team.TryGetProperty("players", out var players) || players.ValueKind != JsonValueKind.Array)
            {
                parts.Add("a team without players");
                continue;
            }

            var seen = players.EnumerateArray().Select(player =>
            {
                if (player.ValueKind != JsonValueKind.Object || !player.TryGetProperty("stats", out var stats) || stats.ValueKind != JsonValueKind.Object)
                {
                    return "no stats";
                }

                string Of(string name) => stats.TryGetProperty(name, out var value) ? value.ToString() : "-";
                return $"{stats.EnumerateObject().Count()} numbers, healed {Of("TOTAL_HEAL_ON_TEAMMATES")}, shielded {Of("TOTAL_DAMAGE_SHIELDED_ON_TEAMMATES")}";
            });

            parts.Add($"team of {players.GetArrayLength()}: {string.Join("; ", seen)}");
        }

        return string.Join(" | ", parts);
    }

    // Every value whose name mentions snowballs (Mark, Dash), anywhere in the answer, with where it is.
    public static string Snowballs(JsonElement element)
    {
        var found = new List<string>();
        Search(element, "", found);

        return found.Count == 0 ? "none" : string.Join(", ", found.Take(30));
    }

    private static void Search(JsonElement element, string path, List<string> found)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in element.EnumerateObject())
            {
                var at = path.Length == 0 ? property.Name : $"{path}.{property.Name}";

                if (property.Name.Contains("snow", StringComparison.OrdinalIgnoreCase) || property.Name.Contains("mark", StringComparison.OrdinalIgnoreCase))
                {
                    found.Add($"{at}={(property.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array ? property.Value.ValueKind.ToString() : property.Value.ToString())}");
                }

                Search(property.Value, at, found);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            var index = 0;
            foreach (var item in element.EnumerateArray())
            {
                Search(item, $"{path}[{index++}]", found);
            }
        }
    }
}
