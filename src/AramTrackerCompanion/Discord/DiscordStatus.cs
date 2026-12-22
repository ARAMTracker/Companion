using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AramTrackerCompanion.Discord;

// What Discord shows under the player's name while the status is on: "Playing ARAM Tracker", then these lines. A party
// of more than one shows as "(2 of 5)" after State.
internal sealed record DiscordActivity(
    string Details,
    string? State,
    DateTimeOffset? Since,
    string? LargeImage,
    string? LargeText,
    string? SmallImage,
    string? SmallText,
    string? ButtonLabel,
    string? ButtonUrl,
    int PartySize = 0,
    int PartyMax = 0,
    string? PartyId = null);

// How it is with Discord: the status off, on and waiting for the Discord app (not running, or it said no), or on and
// shown there.
internal enum DiscordConnection
{
    Off,
    Waiting,
    Connected,
}

// The player's status in Discord, through the Discord app on this PC: a named pipe it opens for apps like this (its
// "Rich Presence"), so nothing goes through a server of ours. Only while the player has turned it on. It reconnects when
// Discord starts later, and clears the status when turned off or closed.
internal sealed class DiscordStatus : IDisposable
{
    private const int Handshake = 0;
    private const int Frame = 1;
    private const int Close = 2;

    // Discord takes five changes in twenty seconds: one every four keeps clear of that.
    private static readonly TimeSpan Between = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan Retry = TimeSpan.FromSeconds(30);

    private readonly string _applicationId;
    private readonly object _gate = new();
    private readonly SemaphoreSlim _wake = new(0);
    private readonly CancellationTokenSource _closing = new();
    private Task? _running;
    private bool _on;
    private DiscordActivity? _wanted;
    private DiscordActivity? _preview;
    private DiscordConnection _connection;

    public DiscordStatus(string applicationId)
    {
        _applicationId = applicationId;
    }

    // The connection changed. From the status's own thread.
    public event Action? Changed;

    public DiscordConnection Connection
    {
        get
        {
            lock (_gate)
            {
                return _connection;
            }
        }
    }

    // What the status says now, or would say if it were on: for the settings to show.
    public DiscordActivity? Preview
    {
        get
        {
            lock (_gate)
            {
                return _preview;
            }
        }
    }

    public void Start() => _running ??= Task.Run(() => RunAsync(_closing.Token));

    // What to show, or null for nothing. Off clears it and lets go of Discord, and still keeps the activity as the preview.
    public void Show(bool on, DiscordActivity? activity)
    {
        bool changed;

        lock (_gate)
        {
            _preview = activity;
            activity = on ? activity : null;
            changed = on != _on || activity != _wanted;
            _on = on;
            _wanted = activity;
        }

        if (!on)
        {
            Connect(DiscordConnection.Off);
        }
        else if (Connection == DiscordConnection.Off)
        {
            Connect(DiscordConnection.Waiting);
        }

        if (changed)
        {
            _wake.Release();
        }
    }

    private void Connect(DiscordConnection connection)
    {
        lock (_gate)
        {
            if (_connection == connection)
            {
                return;
            }

            _connection = connection;
        }

        Changed?.Invoke();
    }

    // Cancelled, not disposed: the loop clears the status on its way out.
    public void Dispose()
    {
        _closing.Cancel();
        _running?.Wait(TimeSpan.FromSeconds(1));
    }

    private async Task RunAsync(CancellationToken closing)
    {
        NamedPipeClientStream? pipe = null;
        DiscordActivity? shown = null;
        var cleared = true;

        try
        {
            while (!closing.IsCancellationRequested)
            {
                try
                {
                    await _wake.WaitAsync(pipe is null && _on ? Retry : Timeout.InfiniteTimeSpan, closing);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                bool on;
                DiscordActivity? wanted;

                lock (_gate)
                {
                    on = _on;
                    wanted = _wanted;
                }

                if (!on)
                {
                    if (pipe is not null)
                    {
                        await TryAsync(() => SendActivityAsync(pipe, null, closing));
                        pipe.Dispose();
                        pipe = null;
                        Log.Info("Discord status off");
                    }

                    shown = null;
                    cleared = true;
                    continue;
                }

                if (pipe is not null && wanted == shown && (wanted is not null || cleared))
                {
                    continue;
                }

                try
                {
                    pipe ??= await ConnectAsync(closing);

                    if (pipe is null)
                    {
                        continue;
                    }

                    Connect(DiscordConnection.Connected);

                    await SendActivityAsync(pipe, wanted, closing);

                    // Said when what it's about changes, not each time the score does.
                    if (wanted?.Details != shown?.Details || (wanted is null) != (shown is null))
                    {
                        Log.Info("Discord status shows", ("details", wanted?.Details ?? "nothing"), ("party", wanted?.PartySize ?? 0));
                    }

                    shown = wanted;
                    cleared = wanted is null;
                    await Task.Delay(Between, closing);
                }
                catch (Exception exception) when (exception is IOException or InvalidDataException or JsonException or ObjectDisposedException)
                {
                    Log.Info("Discord went away", ("reason", exception.GetType().Name));
                    pipe?.Dispose();
                    pipe = null;
                    shown = null;

                    lock (_gate)
                    {
                        if (!_on)
                        {
                            continue;
                        }
                    }

                    Connect(DiscordConnection.Waiting);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (pipe is not null)
            {
                using var quick = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
                await TryAsync(() => SendActivityAsync(pipe, null, quick.Token));
                pipe.Dispose();
            }
        }
    }

    // Discord's pipe is discord-ipc-0, or the next number up when there's more than one Discord.
    private async Task<NamedPipeClientStream?> ConnectAsync(CancellationToken closing)
    {
        for (var i = 0; i < 10; i++)
        {
            var pipe = new NamedPipeClientStream(".", $"discord-ipc-{i}", PipeDirection.InOut, PipeOptions.Asynchronous);

            try
            {
                await pipe.ConnectAsync(200, closing);
                await WriteAsync(pipe, Handshake, new JsonObject { ["v"] = 1, ["client_id"] = _applicationId }, closing);
                var (op, answer) = await ReadAsync(pipe, closing);

                if (op == Frame && answer?["evt"]?.GetValue<string>() == "READY")
                {
                    Log.Info("Discord status on", ("pipe", i));
                    return pipe;
                }

                Log.Info("Discord turned the status down", ("code", answer?["code"]?.ToString()));
                pipe.Dispose();
                return null;
            }
            catch (Exception exception) when (exception is TimeoutException or IOException or InvalidDataException or JsonException)
            {
                pipe.Dispose();
            }
        }

        return null;
    }

    private static async Task SendActivityAsync(NamedPipeClientStream pipe, DiscordActivity? activity, CancellationToken cancellation)
    {
        await WriteAsync(pipe, Frame, Command(activity, Environment.ProcessId), cancellation);
        var (op, answer) = await ReadAsync(pipe, cancellation);

        if (op == Close || answer?["evt"]?.GetValue<string>() == "ERROR")
        {
            throw new InvalidDataException(answer?["data"]?["message"]?.GetValue<string>() ?? "Discord didn't take the status");
        }
    }

    private static async Task TryAsync(Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (Exception exception) when (exception is IOException or InvalidDataException or JsonException or OperationCanceledException or ObjectDisposedException)
        {
        }
    }

    // The command that sets the status, or clears it with none.
    internal static JsonObject Command(DiscordActivity? activity, int processId)
    {
        JsonNode? shown = null;

        if (activity is not null)
        {
            var body = new JsonObject { ["details"] = Cut(activity.Details) };

            if (activity.State is { Length: > 0 } state)
            {
                body["state"] = Cut(state);
            }

            if (activity.Since is { } since)
            {
                body["timestamps"] = new JsonObject { ["start"] = since.ToUnixTimeMilliseconds() };
            }

            var assets = new JsonObject();
            Put(assets, "large_image", activity.LargeImage);
            Put(assets, "large_text", activity.LargeText);
            Put(assets, "small_image", activity.SmallImage);
            Put(assets, "small_text", activity.SmallText);

            if (assets.Count > 0)
            {
                body["assets"] = assets;
            }

            if (activity is { PartySize: > 1, PartyId.Length: > 0 } && activity.PartyMax >= activity.PartySize)
            {
                body["party"] = new JsonObject { ["id"] = activity.PartyId, ["size"] = new JsonArray(activity.PartySize, activity.PartyMax) };
            }

            if (activity.ButtonLabel is { Length: > 0 } label && activity.ButtonUrl is { Length: > 0 } url)
            {
                body["buttons"] = new JsonArray(new JsonObject { ["label"] = label.Length > 32 ? label[..32] : label, ["url"] = url });
            }

            shown = body;
        }

        return new JsonObject
        {
            ["cmd"] = "SET_ACTIVITY",
            ["args"] = new JsonObject { ["pid"] = processId, ["activity"] = shown },
            ["nonce"] = Guid.NewGuid().ToString("N"),
        };
    }

    // A frame: what it is and how long, both as 32 bits little-endian, then the JSON.
    internal static byte[] Encode(int op, JsonNode body)
    {
        var json = Encoding.UTF8.GetBytes(body.ToJsonString());
        var frame = new byte[8 + json.Length];
        BinaryPrimitives.WriteInt32LittleEndian(frame, op);
        BinaryPrimitives.WriteInt32LittleEndian(frame.AsSpan(4), json.Length);
        json.CopyTo(frame, 8);
        return frame;
    }

    private static async Task WriteAsync(Stream pipe, int op, JsonNode body, CancellationToken cancellation)
    {
        await pipe.WriteAsync(Encode(op, body), cancellation);
        await pipe.FlushAsync(cancellation);
    }

    private static async Task<(int Op, JsonNode? Body)> ReadAsync(Stream pipe, CancellationToken cancellation)
    {
        var header = new byte[8];
        await pipe.ReadExactlyAsync(header, cancellation);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(4));

        if (length is < 0 or > 1 << 20)
        {
            throw new InvalidDataException("A frame from Discord that doesn't make sense");
        }

        var body = new byte[length];
        await pipe.ReadExactlyAsync(body, cancellation);
        return (BinaryPrimitives.ReadInt32LittleEndian(header), JsonNode.Parse(body));
    }

    private static void Put(JsonObject into, string key, string? value)
    {
        if (value is { Length: > 0 })
        {
            into[key] = Cut(value);
        }
    }

    // Discord takes up to 128 characters a line.
    private static string Cut(string text) => text.Length <= 128 ? text : text[..127] + "…";
}
