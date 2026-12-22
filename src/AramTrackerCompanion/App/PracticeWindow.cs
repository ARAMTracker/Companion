using System.Text.Json;
using AramTrackerCompanion.Game;
using AramTrackerCompanion.Ui;

namespace AramTrackerCompanion.App;

// What the practice client's page draws.
internal sealed record PracticeState(
    string Phase,
    int QueueId,
    bool Win,
    bool SlowCounting,
    int Width,
    string? Ddragon,
    ChampRef Mine,
    IReadOnlyList<ChampRef> Team,
    IReadOnlyList<ChampRef> Bench,
    int Rerolls,
    double SecondsLeft,
    double? GameMinutes,
    PracticeGame? Last,
    int Games,
    PracticeEvent? Event,
    int Party,
    IReadOnlyList<PracticeCard>? Cards = null);

// An augment card in the practice client: what the game's card shows.
internal sealed record PracticeCard(int Id, string Name, string? Icon, string? Rarity, string? Text);

internal sealed record PracticeEvent(string Key, string Name, string Description, string Art);

internal sealed record PracticeGame(ChampRef Champion, bool Win, int Kills, int Deaths, int Assists, double Points);

// A make-believe League client to click through: lobby, champion select, the game and its end. It stands where the real
// one would, in the sizes the real one comes in, so the companion docks beside it and follows it the same way.
internal sealed class PracticeWindow : Form
{
    // The League client's own sizes: each is 16 by 9.
    private static readonly int[] Widths = [1024, 1280, 1600];

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly PracticeEvening _evening;
    private readonly Func<string?> _ddragon;
    private readonly WebPage _page;
    private readonly System.Windows.Forms.Timer _tick = new() { Interval = 500 };
    private int _width = 1280;

    private readonly Func<IReadOnlyList<PracticeCard>> _augments;
    private IReadOnlyList<PracticeCard>? _cards;

    // In an ARAM Mayhem game the practice client can show three augment cards, and says which the player took.
    public event Action<int>? TookAugment;

    public PracticeWindow(PracticeEvening evening, Uri website, Func<string?> ddragon, Func<IReadOnlyList<PracticeCard>>? augments = null)
    {
        _augments = augments ?? (() => []);
        _evening = evening;
        _ddragon = ddragon;
        _page = new WebPage("practice.html", website);
        _page.CommandReceived += OnCommand;

        Text = "Practice client";
        Icon = Theme.AppIcon;
        BackColor = Theme.Background;
        AutoScaleMode = AutoScaleMode.None;

        // Like the real client's window: no frame, so it's exactly as large as it looks.
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Controls.Add(_page.View);
        MoveTo(Screen.FromPoint(Cursor.Position).WorkingArea);

        Load += async (_, _) =>
        {
            if (!await _page.OpenAsync())
            {
                Close();
            }
        };
        _evening.Changed += Send;
        _tick.Tick += (_, _) => Send();
        _tick.Start();
    }

    // Where the client is on the screen, for the companion to sit beside. Null while it's minimised.
    public Rectangle? Place => Visible && WindowState != FormWindowState.Minimized ? Bounds : null;

    public void Go(string phase) => _evening.Go(phase);

    // Alone up to a full team, and round again.
    public void NextParty(int by) => _evening.Invite((_evening.Party + by + 5) % 5);

    // Steps through the events, with none on as one of the steps.
    public void NextEvent(int by)
    {
        var steps = DemoEvents.All.Count + 1;
        var at = _evening.Event is { } live ? DemoEvents.All.ToList().IndexOf(live) + 1 : 0;
        var next = ((at + by) % steps + steps) % steps;
        _evening.Choose(next == 0 ? null : DemoEvents.All[next - 1]);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _evening.Changed -= Send;
            _tick.Dispose();
        }

        base.Dispose(disposing);
    }

    private void OnCommand(AppCommand command)
    {
        switch (command.Name)
        {
            case "ready":
                Send();
                break;
            case "go":
                _evening.Go(command.Text("phase") ?? "");
                break;
            case "end":
                _evening.Win = command.Flag("win") ?? true;
                _evening.Remake = command.Flag("remake") ?? false;
                _evening.Go("EndOfGame");
                break;
            case "mode":
                _evening.Choose(command.Number("queueId") ?? 0);
                break;
            case "event":
                NextEvent(command.Number("by") ?? 1);
                break;
            case "cards":
                _cards = _evening.Phase == "InProgress" && _evening.QueueId == Queues.Mayhem ? _augments() : null;
                Send();
                break;
            case "take" when _cards is not null && command.Number("id") is { } taken && _cards.Any(c => c.Id == taken):
                _cards = null;
                TookAugment?.Invoke(taken);
                Send();
                break;
            case "party":
                NextParty(command.Number("by") ?? 1);
                break;
            case "swap":
                _evening.Swap(command.Number("championId") ?? 0);
                break;
            case "reroll":
                _evening.Reroll();
                break;
            case "slow":
                _evening.SlowCounting = command.Flag("value") ?? false;
                Send();
                break;
            case "size" when command.Number("width") is { } width && Widths.Contains(width):
                _width = width;
                MoveTo(Screen.FromControl(this).WorkingArea);
                Send();
                break;
            case "minimize":
                WindowState = FormWindowState.Minimized;
                break;
            case "close":
                Close();
                break;
        }
    }

    // In the middle of the screen, where the real client opens.
    private void MoveTo(Rectangle screen)
    {
        var scale = ScreenScale.Of(screen);
        var size = new Size((int)(_width * scale), (int)(_width * scale * 9 / 16));
        Bounds = new Rectangle(screen.X + ((screen.Width - size.Width) / 2), screen.Y + Math.Max(0, (screen.Height - size.Height) / 2), size.Width, size.Height);
    }

    private void Send()
    {
        ChampRef Champion(int id)
        {
            var (alias, name) = _evening.NameOf(id);
            return new ChampRef(id, alias, name);
        }

        var last = _evening.Played.FirstOrDefault();

        _page.Post(JsonSerializer.Serialize(
            new PracticeState(
                _evening.Phase,
                _evening.QueueId,
                _evening.Win,
                _evening.SlowCounting,
                _width,
                _ddragon(),
                Champion(_evening.Mine),
                [.. _evening.Allies.Select(Champion)],
                [.. _evening.Bench.Select(Champion)],
                _evening.Rerolls,
                _evening.SelectSecondsLeft,
                _evening.GameMinutes,
                last is null ? null : new PracticeGame(Champion(last.ChampionId), last.Win, last.Kills, last.Deaths, last.Assists, last.Points),
                _evening.Played.Count,
                _evening.Event is { } live ? new PracticeEvent(live.Key, live.Name, live.Description, live.ArtUrl) : null,
                _evening.Party,
                _evening.Phase == "InProgress" ? _cards : null),
            Json));
    }
}
