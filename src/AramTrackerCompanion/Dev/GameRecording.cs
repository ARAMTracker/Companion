using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using AramTrackerCompanion.Lcu;

namespace AramTrackerCompanion.Dev;

internal enum RecordingStage
{
    Select,
    Playing,
    After,
}

// One recorded game's folder:
//   everything.jsonl  each answer and event, when it changed, with the time
//   in-game.jsonl     the game's own data, every other second
//   fields.txt        every field there was, with a few of its values
//   summary.txt       which challenges the game moved, what answered and when, and what never did
internal sealed partial class GameRecording : IDisposable
{
    private static readonly JsonSerializerOptions Json = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly object _gate = new();
    private readonly Func<DateTimeOffset> _clock;
    private readonly DateTimeOffset _began;
    private readonly StreamWriter _everything;
    private readonly StreamWriter _inGame;
    private readonly Dictionary<string, string> _marks = new(StringComparer.Ordinal);
    private readonly Dictionary<string, JsonElement> _last = new(StringComparer.Ordinal);
    private readonly Dictionary<string, DateTimeOffset> _times = new(StringComparer.Ordinal);
    private readonly HashSet<string> _done = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, Source> _sources = new(StringComparer.Ordinal);
    private Dictionary<long, Challenge> _before = [];
    private bool _closed;

    public GameRecording(string root, Func<DateTimeOffset> clock, string label, long queue)
    {
        _clock = clock;
        _began = clock();
        Queue = queue;
        Folder = Path.Combine(root, string.Create(CultureInfo.InvariantCulture, $"{_began:yyyy-MM-dd HHmmss} {label}"));
        Directory.CreateDirectory(Folder);
        _everything = Open("everything.jsonl");
        _inGame = Open("in-game.jsonl");
    }

    public string Folder { get; }

    public long Queue { get; }

    public RecordingStage Stage { get; set; }

    public long? GameId { get; set; }

    public DateTimeOffset? EndedAt { get; set; }

    public bool Once(string what) => _done.Add(what);

    public bool Due(string what, TimeSpan every)
    {
        var now = _clock();

        if (_times.TryGetValue(what, out var last) && now - last < every)
        {
            return false;
        }

        _times[what] = now;
        return true;
    }

    public JsonElement? Last(string source)
    {
        lock (_gate)
        {
            return _last.TryGetValue(source, out var value) ? value : null;
        }
    }

    // An answer, written down when it isn't the same as last time.
    public void Save(string name, string when, int status, JsonElement? body)
    {
        lock (_gate)
        {
            if (_closed)
            {
                return;
            }

            var source = Of(name);
            source.Asked++;
            source.LastStatus = status;

            if (status != 200 || body is not { } data)
            {
                return;
            }

            var clean = Clean(data);
            var text = clean.GetRawText();
            var mark = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

            if (_marks.TryGetValue(name, out var before) && before == mark)
            {
                return;
            }

            _marks[name] = mark;
            _last[name] = clean;
            source.Keep(clean, _clock());

            if (name == $"{GameRecorder.Challenges} (before)")
            {
                _before = ChallengesIn(clean);
            }

            Write(_everything, when, $"\"source\":{Quote(name)},\"data\":{text}");
        }
    }

    public void Heard(string when, LeagueEvent heard)
    {
        lock (_gate)
        {
            if (_closed || heard.Data.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            {
                return;
            }

            var name = "event: " + AnyId().Replace(heard.Uri, "/{id}");
            var clean = Clean(heard.Data);
            var source = Of(name);
            source.Asked++;
            source.LastStatus = 200;
            source.Keep(clean, _clock());
            Write(_everything, when, $"\"source\":{Quote(name)},\"type\":{Quote(heard.EventType)},\"uri\":{Quote(heard.Uri)},\"data\":{clean.GetRawText()}");
        }
    }

    public void SaveLive(string when, JsonElement data)
    {
        lock (_gate)
        {
            if (_closed)
            {
                return;
            }

            var clean = Clean(data);
            var source = Of($"game: {GameRecorder.AllGameData}");
            source.Asked++;
            source.LastStatus = 200;
            source.Keep(clean, _clock());
            Write(_inGame, when, $"\"data\":{clean.GetRawText()}");
        }
    }

    // Writes summary.txt and fields.txt, and returns the line for the notification.
    public string WriteSummary()
    {
        lock (_gate)
        {
            var moved = Moved();
            var answered = _sources.Where(s => s.Value.Versions > 0).ToList();
            var text = new StringBuilder();

            text.AppendLine(CultureInfo.InvariantCulture, $"Recorded {_began:d MMMM yyyy HH:mm}, queue {Queue}, game {GameId?.ToString(CultureInfo.InvariantCulture) ?? "unknown"}");
            text.AppendLine(EndedAt is { } end ? string.Create(CultureInfo.InvariantCulture, $"The game ended at {end:HH:mm:ss}.") : "The end of the game wasn't seen.");
            text.AppendLine().AppendLine(CultureInfo.InvariantCulture, $"CHALLENGES THE GAME MOVED ({moved.Count})");
            text.AppendLine("The player's own, from before and after. Riot counts these, so they can hold numbers the game's stats don't.");

            foreach (var (was, now) in moved)
            {
                text.AppendLine(CultureInfo.InvariantCulture, $"  {now.Value - was.Value:+0.##;-0.##}  {now.Name}: {now.About} ({was.Value:0.##} to {now.Value:0.##})");
            }

            text.AppendLine().AppendLine("WHAT ANSWERED");

            foreach (var (name, source) in answered)
            {
                var late = EndedAt is { } ended && source.FirstAt is { } first && first >= ended
                    ? string.Create(CultureInfo.InvariantCulture, $", first {(first - ended).TotalSeconds:0} s after the game")
                    : "";
                text.AppendLine(CultureInfo.InvariantCulture, $"  {name}: {source.Fields.Count} fields, {source.Versions} different of {source.Asked}{late}");
            }

            text.AppendLine().AppendLine("NEVER ANSWERED");

            foreach (var (name, source) in _sources.Where(s => s.Value.Versions == 0))
            {
                text.AppendLine(CultureInfo.InvariantCulture, $"  {name}: {source.LastStatus}, asked {source.Asked} times");
            }

            File.WriteAllText(Path.Combine(Folder, "summary.txt"), text.ToString());

            var fields = new StringBuilder("Every field, how often it was seen, and up to three of its values. Names and ids of players are left out of this file.").AppendLine();

            foreach (var (name, source) in answered)
            {
                fields.AppendLine().AppendLine(CultureInfo.InvariantCulture, $"== {name}");
                source.Fields.Write(fields);
            }

            File.WriteAllText(Path.Combine(Folder, "fields.txt"), fields.ToString());

            return string.Create(CultureInfo.InvariantCulture, $"{answered.Sum(s => s.Value.Fields.Count):N0} fields from {answered.Count} places. {moved.Count} challenges moved.");
        }
    }

    public void Discard()
    {
        Dispose();

        try
        {
            Directory.Delete(Folder, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _closed = true;
            _everything.Dispose();
            _inGame.Dispose();
        }
    }

    private StreamWriter Open(string name) => new(Path.Combine(Folder, name), append: true, new UTF8Encoding(false)) { AutoFlush = true };

    private void Write(StreamWriter to, string when, string rest) =>
        to.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{{\"at\":\"{_clock():HH:mm:ss.fff}\",\"when\":{Quote(when)},{rest}}}"));

    private Source Of(string name)
    {
        if (!_sources.TryGetValue(name, out var source))
        {
            _sources[name] = source = new Source();
        }

        return source;
    }

    private List<(Challenge Was, Challenge Now)> Moved() =>
        _last.TryGetValue($"{GameRecorder.Challenges} (after)", out var after)
            ? [.. ChallengesIn(after)
                .Where(c => _before.TryGetValue(c.Key, out var was) && Math.Abs(was.Value - c.Value.Value) > 0.0001)
                .Select(c => (_before[c.Key], c.Value))
                .OrderByDescending(c => c.Value.Value - c.Item1.Value)]
            : [];

    private static Dictionary<long, Challenge> ChallengesIn(JsonElement data)
    {
        var found = new Dictionary<long, Challenge>();

        if (data.ValueKind != JsonValueKind.Object)
        {
            return found;
        }

        foreach (var entry in data.EnumerateObject())
        {
            if (entry.Value.ValueKind == JsonValueKind.Object && long.TryParse(entry.Name, CultureInfo.InvariantCulture, out var id)
                && entry.Value.TryGetProperty("currentValue", out var value) && value.ValueKind == JsonValueKind.Number)
            {
                found[id] = new Challenge(Text(entry.Value, "name"), Tags().Replace(Text(entry.Value, "descriptionShort"), ""), value.GetDouble());
            }
        }

        return found;
    }

    private static string Text(JsonElement from, string name) =>
        from.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    private static string Quote(string text) => JsonSerializer.Serialize(text, Json);

    // Without anything that could open a door: passwords, tokens, keys and server addresses. And on one line: the game
    // writes its data over many, which would break a file with an entry a line.
    internal static JsonElement Clean(JsonElement data)
    {
        var node = JsonNode.Parse(data.GetRawText());

        if (HasSecret(data))
        {
            Strip(node);
        }

        return JsonSerializer.SerializeToElement(node, Json);
    }

    private static bool HasSecret(JsonElement data) => data.ValueKind switch
    {
        JsonValueKind.Object => data.EnumerateObject().Any(p => Secret().IsMatch(p.Name) || HasSecret(p.Value)),
        JsonValueKind.Array => data.EnumerateArray().Any(HasSecret),
        _ => false,
    };

    private static void Strip(JsonNode? node)
    {
        if (node is JsonObject map)
        {
            foreach (var name in map.Select(p => p.Key).ToList())
            {
                if (Secret().IsMatch(name))
                {
                    map[name] = "(left out)";
                }
                else
                {
                    Strip(map[name]);
                }
            }
        }
        else if (node is JsonArray list)
        {
            foreach (var item in list)
            {
                Strip(item);
            }
        }
    }

    [GeneratedRegex("password|token|jwt|secret|credential|encryptionkey|spectatorkey|serverip|serverport|chatid|multiuserchat|authorization", RegexOptions.IgnoreCase)]
    private static partial Regex Secret();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tags();

    [GeneratedRegex("/(\\d{4,}|[A-Za-z0-9_-]{30,})")]
    private static partial Regex AnyId();

    private sealed record Challenge(string Name, string About, double Value);

    private sealed class Source
    {
        public int Asked { get; set; }

        public int Versions { get; private set; }

        public int LastStatus { get; set; }

        public DateTimeOffset? FirstAt { get; private set; }

        public FieldList Fields { get; } = new();

        public void Keep(JsonElement data, DateTimeOffset now)
        {
            Versions++;
            FirstAt ??= now;
            Fields.Add(data);
        }
    }
}

// Every field there is in some JSON, as a path, with how often it was there and a few of its values.
internal sealed partial class FieldList
{
    private const int Examples = 3;

    private readonly SortedDictionary<string, Field> _fields = new(StringComparer.Ordinal);

    public int Count => _fields.Count;

    public void Add(JsonElement data) => Walk("", data);

    public void Write(StringBuilder to)
    {
        foreach (var (path, field) in _fields)
        {
            to.AppendLine(CultureInfo.InvariantCulture, $"  {path}  x{field.Seen}  {string.Join(" | ", field.Values)}");
        }
    }

    private void Walk(string path, JsonElement data)
    {
        switch (data.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in data.EnumerateObject())
                {
                    // A map by number or player has the same fields under each of its keys.
                    var name = Key().IsMatch(property.Name) ? "{}" : property.Name;
                    Walk(path.Length == 0 ? name : $"{path}.{name}", property.Value);
                }

                break;

            case JsonValueKind.Array:
                foreach (var item in data.EnumerateArray())
                {
                    Walk(path + "[]", item);
                }

                break;

            case JsonValueKind.Undefined:
                break;

            default:
                if (!_fields.TryGetValue(path, out var field))
                {
                    _fields[path] = field = new Field();
                }

                field.Seen++;

                if (field.Values.Count < Examples)
                {
                    var text = Person().IsMatch(path[(path.LastIndexOf('.') + 1)..]) ? "(someone)" : data.GetRawText();
                    text = text.Length > 60 ? text[..57] + "..." : text;

                    if (!field.Values.Contains(text))
                    {
                        field.Values.Add(text);
                    }
                }

                break;
        }
    }

    [GeneratedRegex("^(-?\\d+|[A-Za-z0-9_-]{30,})$")]
    private static partial Regex Key();

    [GeneratedRegex("puuid|summonerName|summonerId|summonerInternalName|riotId|gameName|tagLine|accountId|obfuscated|playerAlias", RegexOptions.IgnoreCase)]
    private static partial Regex Person();

    private sealed class Field
    {
        public int Seen { get; set; }

        public List<string> Values { get; } = [];
    }
}
