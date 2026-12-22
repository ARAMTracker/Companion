using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using AramTrackerCompanion.Account;
using AramTrackerCompanion.Discord;
using AramTrackerCompanion.Api;
using AramTrackerCompanion.App;
using AramTrackerCompanion.Game;
using AramTrackerCompanion.Insights;
using AramTrackerCompanion.Settings;
using AramTrackerCompanion.Tracking;
using AramTrackerCompanion.Updates;

namespace AramTrackerCompanion.Ui;

// Owns the services, the tray icon and the window: sends the window its state, carries out its commands, follows the
// evening (beside the client in champion select, out of the way in game) and says what's worth a notification.
//
// The window can follow a made-up client instead of League ("--demo", or the practice client from the settings). Match
// tracking has its own connection and always reads the real one, so games are sent as usual meanwhile.
internal sealed partial class TrayApplication : ApplicationContext
{
    private const string WebViewDownload = "https://developer.microsoft.com/microsoft-edge/webview2/";

    private static readonly TimeSpan ShutdownTimeout = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(30);

    // A game that's still not counted this long after it ended isn't waited for.
    private static readonly TimeSpan WaitForResult = TimeSpan.FromMinutes(20);

    private static readonly JsonSerializerOptions StateJson = new(JsonSerializerDefaults.Web);

    private readonly SettingsService _settings;
    private readonly AramTrackerApiService _api;
    private readonly AuthenticationService _authentication;
    private readonly Outbox _outbox;
    private readonly UploadService _uploads;
    private readonly MatchTrackingService _tracking;
    private readonly StartupService _startup = new("ARAMTrackerCompanion" + AppInfo.InstanceSuffix);
    private readonly UpdateService _updates;
    private readonly GameSessionService _game;
    private readonly ChampionCatalog _catalog;
    private readonly ItemCatalog _items;
    private readonly SiteInsightsService _website;
    private readonly MomentStore _moments = new(AppInfo.DataDirectory);
    private readonly DiscordStatus _discord = new(AppInfo.DiscordApplicationId);
    private readonly SkillOrderWatch _skillOrders;
    private readonly PurchaseWatch _purchaseWatch;

    // The game the Discord status counts the time of, and when it began: kept, so the clock in Discord doesn't jump.
    private (long Id, DateTimeOffset Since, bool Exact) _discordGame;

    // The player's party for the Discord status: how many, and its made-up name there (FollowParty).
    private (int Size, string? Id) _discordParty;
    private readonly AppStateBuilder _state;
    private readonly NewsWatch _news = new();
    private readonly bool _hasWindow;

    private readonly System.Windows.Forms.Timer _quietMoment = new() { Interval = 60_000 };
    private readonly System.Windows.Forms.Timer _push = new() { Interval = 120 };

    // A finished game waits for ARAM Tracker to count it, and nothing in the client changes meanwhile to ask again.
    private readonly System.Windows.Forms.Timer _watch = new() { Interval = 2000 };

    // While League is open, the month is looked at now and then, to say when someone passes the owner.
    private readonly System.Windows.Forms.Timer _lookAround = new() { Interval = 10 * 60_000 };

    // A window that's been in the tray this long gives up its page, and the browser processes behind it with it: they
    // take hundreds of megabytes, which a game can use. It's built again, in about a second, when it's next shown.
    private readonly System.Windows.Forms.Timer _letGo = new() { Interval = 60_000 };

    // While docked, the window goes where the client goes.
    private readonly System.Windows.Forms.Timer _follow = new() { Interval = 1000 };

    // As much of the log as the website keeps.
    private const int ReportLogBytes = 60_000;

    private string? _reportPicture;

    private readonly CancellationTokenSource _shutdown = new();

    // Waiting for the player to confirm the connection on the website, until it's answered or cancelled.
    private CancellationTokenSource? _connecting;

    // The page it's waiting on, to open again when the browser didn't, or the tab was closed.
    private Uri? _connectPage;
    private readonly Control _invoker = new();
    private readonly NotifyIcon _trayIcon;
    private readonly ToolStripMenuItem _toggleItem = new("Stop sending games");
    private readonly ToolStripMenuItem _updateItem = new("Restart to update") { Visible = false };
    private readonly Task _uploading;

    // Finished games that have been told about.
    private readonly HashSet<string> _announced = [];

    private AppWindow? _app;
    private PracticeWindow? _practice;

    // The practice client's window, for the augment reader's thread.
    private volatile nint _practiceWindow;

    // The keys that bring the window over the game, and the game it's over: its window and where its picture was.
    private HotKey? _hotKey;

    // The in-game panels split out of the column, each in a window of its own over the game, by key.
    private readonly Dictionary<string, PanelWindow> _loose = new(StringComparer.Ordinal);
    private string? _notifiedUrl;
    private IntPtr _overGame;
    private Rectangle _overOn;
    private string? _keysTakenSaid;
    private Rectangle? _dockedTo;
    private string? _signedIn;
    private LeagueStatus _leagueStatus = LeagueStatus.NotRunning;
    private bool _trayHintShown;
    private bool _exiting;
    private bool _pairingFromLink;
    private bool _installing;
    private string? _readyAnnounced;

    public TrayApplication(bool startMinimized, InstanceChannel channel, string? pairingCode, string? updatedFrom = null, bool demo = false)
    {
        _ = _invoker.Handle;

        _settings = new SettingsService(AppInfo.DataDirectory);
        _api = CreateApi(_settings.Read(s => s.ApiBaseUrl));
        _authentication = new AuthenticationService(_api, _settings, new TokenStore(AppInfo.DataDirectory));
        _outbox = new Outbox(AppInfo.DataDirectory);
        _uploads = new UploadService(_api, _authentication, _outbox, new Outbox(AppInfo.DataDirectory, Outbox.WaitingFile), _settings);
        var skillOrders = new SkillOrderStore(AppInfo.DataDirectory);
        var purchases = new PurchaseStore(AppInfo.DataDirectory);
        _tracking = new MatchTrackingService(_settings, _outbox, _uploads, skillOrders, purchases);
        _skillOrders = new SkillOrderWatch(skillOrders);
        // An item Data Dragon says isn't bought, like Muramana, isn't a purchase. _items is there by the first game.
        _purchaseWatch = new PurchaseWatch(purchases, id => _items?.Find(id) is not { Purchasable: false });
        _authentication.AccountsAdded += _uploads.ReleaseWaiting;
        _updates = new UpdateService(_api, _authentication, _settings, CheckInStatus, AppInfo.DataDirectory);

        var script = demo ? new ScriptedEvening() : null;
        _game = new GameSessionService(script is null ? new LocalLeagueConnector() : new DemoLeagueConnector(script));
        _catalog = new ChampionCatalog(AppInfo.DataDirectory);
        _items = new ItemCatalog(AppInfo.DataDirectory);
        _website = new SiteInsightsService(_api, _authentication);
        _state = new AppStateBuilder(_settings, _authentication, _tracking, _outbox, _uploads, _startup, _updates, _game, _catalog, _website, _api.Website, CanInstallHere)
        {
            MadeUp = script is null ? null : new DemoSite(_website, script),
        };
        _state.Moments = _moments;
        _state.Discord = _discord;
        _state.Items = _items;
        _hasWindow = AppWindow.IsAvailable();

        _trayIcon = CreateTrayIcon();

        _settings.Changed += RefreshOnUiThread;
        _tracking.StatusChanged += () => OnUiThread(() =>
        {
            CheckInWhenSignedIn();
            LeavePracticeForGame();
            Refresh();
        });
        _updates.Changed += () => OnUiThread(OnUpdateReady);
        _quietMoment.Tick += async (_, _) => await InstallUpdateAsync(automatic: true);
        _push.Tick += (_, _) => PushStateNow();
        _watch.Tick += (_, _) => WatchForResult();
        _watch.Start();
        _lookAround.Tick += (_, _) => LookAround();
        _lookAround.Start();
        _follow.Tick += (_, _) => FollowClient();
        _letGo.Tick += (_, _) => LetGoOfWindow();
        _authentication.Changed += () =>
        {
            _uploads.Wake();

            // Connected another way (a code, or the website's button) while waiting for the page: nothing to wait for.
            if (_authentication.IsLinked)
            {
                _connecting?.Cancel();
            }

            RefreshOnUiThread();
        };
        _game.Changed += () => OnUiThread(OnGameChanged);
        _game.PhaseChanged += phase => OnUiThread(() => OnPhase(phase));
        _catalog.Changed += () => OnUiThread(PushState);
        _items.Changed += () => OnUiThread(PushState);
        _website.Changed += () => OnUiThread(OnSiteChanged);
        _discord.Changed += () => OnUiThread(PushState);

        channel.Listen(message => OnUiThread(() => OnMessageFromSecondLaunch(message)));

        if (!AppInfo.IsIsolated)
        {
            TryRefreshStartupPath();
            LinkProtocol.Register();
        }

        _uploading = Task.Run(() => _uploads.RunAsync(_shutdown.Token));
        _ = Task.Run(() => _updates.RunAsync(_shutdown.Token));
        _ = Task.Run(() => _authentication.VerifyAsync(_shutdown.Token));
        _ = Task.Run(() => _catalog.LoadAsync(_shutdown.Token));
        _ = Task.Run(() => _items.LoadAsync(_shutdown.Token));
        _game.Start();
        _discord.Start();
        ShowInDiscord();

        if (_settings.Read(s => s.TrackingEnabled) && !demo)
        {
            _tracking.Start();
        }

        if (!demo)
        {
            StartRecorder();
        }

        Refresh();

        if (updatedFrom is not null)
        {
            Notify($"Updated to {AppInfo.Version}", "Open the companion to see what's new.");
        }

        if (!startMinimized || pairingCode is not null || demo)
        {
            OnUiThread(async () =>
            {
                if (pairingCode is not null)
                {
                    await PairFromLinkAsync(pairingCode);
                }

                ShowWindow();
            });
        }
    }

    // Development builds record games to look at (Dev/TrayApplication.Recorder). There's nothing here in a release.
    partial void StartRecorder();

    private bool WindowInFront => _app is { IsDisposed: false, Visible: true } app
        && app.WindowState != FormWindowState.Minimized
        && NativeMethods.GetForegroundWindow() == app.Handle;

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _trayIcon.Dispose();
            _quietMoment.Dispose();
            _push.Dispose();
            _watch.Dispose();
            _lookAround.Dispose();
            _follow.Dispose();
            _letGo.Dispose();
            _updates.Dispose();
            _practice?.Dispose();
            _hotKey?.Dispose();
            CloseLoose();
            _app?.Dispose();
            _catalog.Dispose();
            _items.Dispose();
            _discord.Dispose();
            _invoker.Dispose();
            _api.Dispose();
            _shutdown.Dispose();
        }

        base.Dispose(disposing);
    }

    private static AramTrackerApiService CreateApi(string baseUrl)
    {
        try
        {
            return new AramTrackerApiService(baseUrl);
        }
        catch (ArgumentException exception)
        {
            Log.Error("The configured API address is not usable, using the default", exception);
            return new AramTrackerApiService(AppInfo.DefaultApiBaseUrl);
        }
    }

    private NotifyIcon CreateTrayIcon()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open", null, (_, _) => ShowWindow());
        menu.Items.Add(_updateItem);
        menu.Items.Add(_toggleItem);
        menu.Items.Add("Open ARAM Tracker", null, (_, _) => OpenUrl(_api.Website.AbsoluteUri));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, async (_, _) => await ExitAsync());
        _toggleItem.Click += async (_, _) => await ToggleSendingAsync();
        _updateItem.Click += async (_, _) => await InstallUpdateAsync(automatic: false);

        var icon = new NotifyIcon
        {
            Icon = Theme.AppIcon,
            Text = AppInfo.Name,
            ContextMenuStrip = menu,
            Visible = true,
        };
        icon.DoubleClick += (_, _) => ShowWindow();
        icon.BalloonTipClicked += (_, _) =>
        {
            // A notification about a page on the website, such as a recap, opens it; any other opens the window.
            if (_notifiedUrl is { Length: > 0 } url && Uri.TryCreate(_api.Website, url, out var page)
                && page.Scheme == Uri.UriSchemeHttps && page.Host == _api.Website.Host)
            {
                OpenUrl(page.AbsoluteUri);
                return;
            }

            ShowWindow();
        };
        return icon;
    }

    private void Notify(string title, string text, string? url = null)
    {
        _notifiedUrl = url;
        _trayIcon.ShowBalloonTip(6000, title, text.Length == 0 ? AppInfo.Name : text, ToolTipIcon.None);
    }

    private void ShowWindow()
    {
        if (_exiting)
        {
            return;
        }

        if (!_hasWindow || _app is { Failed: true })
        {
            if (MessageBox.Show(
                "The window needs Microsoft Edge WebView2 Runtime, which this PC doesn't have. Open its download page?\n\nYour games are sent to ARAM Tracker either way.",
                AppInfo.Name,
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Information) == DialogResult.Yes)
            {
                OpenUrl(WebViewDownload);
            }

            return;
        }

        var window = EnsureWindow();
        window.Show();

        if (window.WindowState == FormWindowState.Minimized)
        {
            window.WindowState = FormWindowState.Normal;
        }

        window.Activate();
        PushStateNow();
    }

    private AppWindow EnsureWindow()
    {
        if (_app is null || _app.IsDisposed)
        {
            var minimal = _settings.Read(s => s.Minimal);
            _app = new AppWindow(_settings.Read(s => minimal ? s.CompactBounds : s.WindowBounds), _api.Website, minimal) { Fade = _settings.Read(s => s.OverOpacity) };
            _app.CommandReceived += command => OnUiThread(async () => await OnCommandAsync(command));
            _app.BoundsChanged += (bounds, compact) => _settings.Update(s =>
            {
                if (compact)
                {
                    s.CompactBounds = bounds;
                }
                else
                {
                    s.WindowBounds = bounds;
                }
            });
            _app.LayoutChanged += PushState;
            _app.FormClosing += OnWindowClosing;
            _app.VisibleChanged += (_, _) =>
            {
                _letGo.Enabled = _app is { IsDisposed: false, Visible: false };
                Rest();
                ShowInDiscord();
                PushState();
            };
            _app.Activated += (_, _) => Rest();
            _app.Deactivate += (_, _) => Rest();
            _app.OverMoved += place => _settings.Update(s => s.OverGamePlace = OverPlacement.Save(place, _overOn));
        }

        return _app;
    }

    private void LetGoOfWindow()
    {
        _letGo.Stop();

        if (_app is { IsDisposed: false, Visible: false } window)
        {
            _app = null;
            window.Dispose();
        }
    }

    // While nobody looks at the window, or a game is played with it behind, it gives its memory back.
    private void Rest() =>
        _app?.Rest(_app is not { Visible: true } || (_game.Snapshot.InGame && !WindowInFront && !_app.IsOver));

    private void OnGameChanged()
    {
        var snapshot = _game.Snapshot;
        _moments.Note(snapshot);
        _skillOrders.See(snapshot);
        _purchaseWatch.See(snapshot);
        ShowInDiscord();

        if (snapshot.MadeUp)
        {
            PushState();
            return;
        }

        CheckInWhenSignedIn();

        if (snapshot.Status != _leagueStatus)
        {
            if (_leagueStatus == LeagueStatus.Connected && snapshot.Status == LeagueStatus.NotRunning)
            {
                _signedIn = null;
                SayGoodnight();
            }

            _leagueStatus = snapshot.Status;
        }

        PushState();
    }


    // The website stops looking for a player's games once it hears who's signed in and that their games are sent. The
    // window and the tracking each have their own connection to the client, so it waits until both are there.
    private void CheckInWhenSignedIn()
    {
        if (_tracking.IsClientConnected && _game.Snapshot is { MadeUp: false } snapshot && AppStateBuilder.RiotId(snapshot) is { } riotId && riotId != _signedIn)
        {
            _signedIn = riotId;
            _state.PickedAccount = null;
            _updates.Wake();
        }
    }

    private void OnPhase(string phase)
    {
        // Already over, or from the client that was followed before.
        if (_game.Snapshot.Phase != phase)
        {
            return;
        }

        switch (phase)
        {
            case "ChampSelect":
                _state.Page = "now";
                _state.PickedQueue = null;
                _state.PickedAccount = null;
                OpenForChampSelect();
                break;

            case "GameStart" or "InProgress" or "Reconnect":
                _state.Page = "now";
                LeaveClient();

                if (_settings.Read(s => s.HideInGame) && _app is { IsDisposed: false, Visible: true })
                {
                    _app.Hide();
                }

                break;

            default:
                LeaveClient();
                break;
        }

        TellPresence();

        if (!_game.Snapshot.InGame)
        {
            LeaveOver(backToGame: false);
            CloseLoose();
            _state.AugmentTiers = false;
            _state.AugmentPicker = false;
        }

        HoldKeys();

        if (phase == "EndOfGame")
        {
            _state.PickedAccount = null;

            if (!_game.Snapshot.MadeUp)
            {
                _website.RefreshMine();
            }
        }

        // The practice client covers the window it's there to show. League doesn't: it's where the player is.
        if (_practice is not null && phase != "ChampSelect" && _app is { IsDisposed: false, Visible: true } window)
        {
            window.ShowQuietly();
        }

        Rest();
        PushState();
    }

    // Champion select: the window comes up without taking focus from the client, beside it when there's room.
    private void OpenForChampSelect()
    {
        if (!_hasWindow || _exiting || !_settings.Read(s => s.OpenOnChampSelect && !s.Minimal))
        {
            return;
        }

        var window = EnsureWindow();

        if (window.Failed)
        {
            return;
        }

        if (_settings.Read(s => s.DockBesideClient) && ClientPlace() is { } client && window.DockBeside(client))
        {
            _dockedTo = client;
            _follow.Start();
            return;
        }

        window.ShowQuietly();
    }

    private void FollowClient()
    {
        if (_app is not { IsDisposed: false, IsDocked: true } window)
        {
            _follow.Stop();
            return;
        }

        // Only when the client moves: a player who moved the panel wants it there.
        if (ClientPlace() is { } client && client != _dockedTo)
        {
            _dockedTo = client;

            if (!window.DockBeside(client))
            {
                window.Undock(hideIfItWas: false);
            }
        }
    }

    private Rectangle? ClientPlace() => _practice is { } practice ? practice.Place
        : _game.Snapshot.MadeUp ? null
        : LeagueWindow.Find();

    private void LeaveClient()
    {
        _follow.Stop();
        _dockedTo = null;

        if (_app is { IsDisposed: false, IsDocked: true } window)
        {
            window.Undock(hideIfItWas: true);
        }
    }

    private async void OnWindowClosing(object? sender, FormClosingEventArgs e)
    {
        if (_exiting || e.CloseReason != CloseReason.UserClosing)
        {
            return;
        }

        e.Cancel = true;

        if (!_settings.Read(s => s.CloseToTray))
        {
            await ExitAsync();
            return;
        }

        (sender as Form)?.Hide();

        if (!_trayHintShown)
        {
            _trayHintShown = true;
            Notify("Still here, in the tray", _settings.Read(s => s.OpenOnChampSelect && !s.Minimal) ? "It opens again in champion select, and your games are sent meanwhile." : "Your games are sent as they end.");
        }
    }

    private async Task OnCommandAsync(AppCommand command)
    {
        switch (command.Name)
        {
            case "ready":
                PushStateNow();
                return;

            case "window":
                _app?.Command(command.Text("action"));
                return;

            case "over":
                ToggleOver();
                return;

            case "overKeys":
                SetOverKeys(command.Text("keys"));
                break;

            case "page":
                OpenPage(command);
                break;

            case "mode":
                if (command.Number("queueId") is { } queue && Queues.IsTracked(queue))
                {
                    _state.PickedQueue = queue;
                }

                break;

            case "seen":
                _state.SeenMatchId = command.Text("matchId");
                return;

            case "account":
                _state.PickedAccount = command.Text("riotId");
                break;

            case "practice":
                StartPractice();
                break;

            case "practiceGo":
                _practice?.Go(command.Text("phase") ?? "");
                break;

            case "practiceEvent":
                _practice?.NextEvent(command.Number("by") ?? 1);
                break;

            case "practiceParty":
                _practice?.NextParty(command.Number("by") ?? 1);
                break;

            case "endPractice":
                _practice?.Close();
                break;

            case "show":
                _state.ShownChampion = command.Number("championId") is > 0 and var shown ? shown : null;
                break;

            case "report":
                await StartReportAsync();
                return;

            case "sendReport":
                await SendReportAsync(command);
                return;

            case "toggleSending" when !_game.Snapshot.MadeUp:
                await ToggleSendingAsync();
                break;

            case "pair":
                await PairFromAppAsync(command.Text("code") ?? "");
                break;

            case "connect":
                await ConnectFromAppAsync();
                break;

            case "cancelConnect":
                _connecting?.Cancel();
                break;

            case "reopenConnect":
                if (_connecting is not null && _connectPage is { } page)
                {
                    OpenUrl(page.AbsoluteUri);
                }

                return;

            case "linkAccount" when _authentication.IsLinked && !_game.Snapshot.MadeUp:
                OpenUrl(new Uri(_api.Website, "/auth/riot/link").AbsoluteUri);
                _ = WatchForNewAccountAsync();
                break;

            case "disconnect":
                // The page has asked "are you sure" already.
                if (!await _authentication.DisconnectAsync(_shutdown.Token))
                {
                    _state.Notice = "The account was removed from this computer, but the website could not be reached. Remove this companion under Settings, Companion on the website as well.";
                }

                break;

            case "openUrl":
                OpenAllowedUrl(command.Text("url"));
                break;

            case "openWebsite":
                OpenUrl(_api.Website.AbsoluteUri);
                break;

            case "openCompanionSettings":
                OpenUrl(_api.WebsiteSettingsUrl.AbsoluteUri);
                break;

            case "setting":
                ApplySetting(command.Text("key"), command.Flag("value") ?? false);
                break;

            // How see-through the panels are over the game: every window over it at once.
            case "overOpacity":
                var fade = SeeThrough.Clamp(command.Number("value") ?? SeeThrough.Most);
                _settings.Update(s => s.OverOpacity = fade);

                if (_app is { IsDisposed: false })
                {
                    _app.Fade = fade;
                }

                foreach (var window in _loose.Values.Where(window => !window.IsDisposed))
                {
                    window.Fade = fade;
                }

                break;

            case "panel":
                if (command.Text("where") == "window")
                {
                    _settings.Update(s => s.HiddenPanels = InGamePanels.Turn(s.HiddenPanels, command.Text("key"), command.Flag("on") ?? true));
                }
                else
                {
                    _settings.Update(s => s.HiddenOverPanels = InGamePanels.Turn(s.HiddenOverPanels, command.Text("key"), command.Flag("on") ?? true));
                }

                RearrangeOver();
                break;

            case "split":
                _settings.Update(s => s.LoosePanels = InGamePanels.Split(s.LoosePanels, command.Text("key"), command.Flag("split") ?? false));
                RearrangeOver(command.Flag("split") == true ? command.Text("key") : null, command.Length("top"));
                break;

            case "rescan":
                _state.Notice = await _tracking.RescanAsync()
                    ? "Done. Your recent games were sent again, and ARAM Tracker keeps the ones it was missing."
                    : "The League client has to be open, and sending on, to do this.";
                break;

            case "openLogs":
                OpenUrl(AppInfo.DataDirectory);
                break;

            case "installUpdate":
                await InstallUpdateAsync(automatic: false);
                break;

            case "finishSetup":
                TrySetStartup(command.Flag("startWithWindows") ?? true);
                _settings.Update(s => s.SetupCompleted = true);
                UseMinimal(command.Text("layout") == "minimal");
                break;

            case "layout":
                UseMinimal(command.Text("layout") == "minimal");
                break;

            case "dismissNotice":
                _state.Notice = null;
                break;

            case "dismissWhatsNew":
                _settings.Update(s => s.WhatsNewSeen = true);
                break;


            case "augmentPicker":
                _state.AugmentPicker = command.Flag("open") ?? false;
                break;

            case "augmentTiers":
                _state.AugmentTiers = command.Flag("open") ?? false;
                break;

            case "copyPicture":
                await CopyPictureAsync(command);
                return;
        }

        PushState();
    }

    private void OpenPage(AppCommand command)
    {
        if (command.Text("page") is not ("now" or "race" or "champions" or "games" or "game" or "settings") || command.Text("page") is not { } page)
        {
            return;
        }

        _state.Page = page;
        _state.ChampionId = command.Number("championId") is > 0 and var champion ? champion : null;

        if (command.Text("scope") is "all" or "friends")
        {
            _state.RaceScope = command.Text("scope")!;
        }

        if (page == "game" && command.Text("matchId") is { } matchId)
        {
            _state.OpenMatchId = matchId;

            if (long.TryParse(matchId[(matchId.LastIndexOf('_') + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var gameId))
            {
                _game.OpenGame(gameId);
            }
        }
    }

    // The window as it was when the player pressed "Report a problem", shown with the form so they see what goes along.
    private async Task StartReportAsync()
    {
        if (_app is { IsDisposed: false } window)
        {
            _reportPicture = await window.CaptureAsync();
            window.Post(JsonSerializer.Serialize(new { type = "report", picture = _reportPicture is null ? null : $"data:image/jpeg;base64,{_reportPicture}" }, StateJson));
        }
    }

    private async Task SendReportAsync(AppCommand command)
    {
        string? problem = null;

        try
        {
            if (_authentication.Token is not { } token)
            {
                problem = "Connect your ARAM Tracker account first, under Settings.";
            }
            else
            {
                var snapshot = _game.Snapshot;
                var details = string.Create(CultureInfo.InvariantCulture,
                    $"{(snapshot.MadeUp ? "practice, " : "")}{(snapshot.Status == LeagueStatus.Connected ? $"League at {snapshot.Phase}" : "League closed")}, page {_state.Page}, window {_app?.Width ?? 0}x{_app?.Height ?? 0}{(_app is { IsDocked: true } ? " docked" : "")} at {_app?.DeviceDpi ?? 96} DPI, Windows {Environment.OSVersion.Version}");

                await _api.ReportProblemAsync(
                    token,
                    new ProblemRequest(
                        command.Text("kind") == "idea" ? "idea" : "bug",
                        command.Text("message") ?? "",
                        AppInfo.Version,
                        details,
                        command.Flag("picture") == true ? _reportPicture : null,
                        command.Flag("log") == true ? Log.Tail(ReportLogBytes) : null),
                    _shutdown.Token);
                _reportPicture = null;
            }
        }
        catch (ApiException exception)
        {
            Log.Warn("A problem could not be reported", ("reason", exception.Failure), ("status", exception.StatusCode));
            problem = exception.StatusCode is 404 or 405 ? "ARAM Tracker can't take reports from the app yet. Try again after its next update." : exception.Message;
        }
        catch (OperationCanceledException)
        {
            return;
        }

        _app?.Post(JsonSerializer.Serialize(new { type = "reported", ok = problem is null, text = problem }, StateJson));
    }

    private async Task CopyPictureAsync(AppCommand command)
    {
        if (_app is { IsDisposed: false } window)
        {
            var part = new RectangleF(command.Length("x"), command.Length("y"), command.Length("width"), command.Length("height"));
            var copied = await window.CopyPictureAsync(part);
            window.Post(JsonSerializer.Serialize(new { type = "copied", ok = copied }, StateJson));
        }
    }

    // What most players buy on a champion, when ARAM Tracker's guide for it is already here.
    private IReadOnlyList<int>? UsualBuild(int championId) =>
        _state.MadeUp?.Guide(_game.Snapshot.QueueId ?? Queues.Mayhem, championId)?.Builds?.FirstOrDefault()?.Items?.Select(i => (int)i.Id).ToList();

    private void ApplySetting(string? key, bool value)
    {
        switch (key)
        {
            case "startWithWindows":
                TrySetStartup(value);
                break;
            case "closeToTray":
                _settings.Update(s => s.CloseToTray = value);
                break;
            case "autoUpdate":
                _settings.Update(s => s.InstallUpdatesAutomatically = value);
                OnUpdateReady();
                break;
            case "openOnChampSelect":
                _settings.Update(s => s.OpenOnChampSelect = value);
                break;
            case "dockBesideClient":
                _settings.Update(s => s.DockBesideClient = value);
                break;
            case "overSolidWhenUsed":
                _settings.Update(s => s.OverSolidWhenUsed = value);
                break;
            case "hideInGame":
                _settings.Update(s => s.HideInGame = value);
                break;
            case "overGame":
                _settings.Update(s => s.OverGame = value);
                HoldKeys();

                if (!value)
                {
                    LeaveOver(backToGame: false);
                }

                break;
            case "notifyGames":
                _settings.Update(s => s.NotifyGames = value);
                break;
            case "notifyNews":
                _settings.Update(s => s.NotifyNews = value);
                break;
            case "motion":
                _settings.Update(s => s.Motion = value);
                break;
            case "discordStatus":
                _settings.Update(s => s.DiscordStatus = value);
                ShowInDiscord();
                break;
            case "discordChampion" or "discordScore" or "discordPlace" or "discordEvening" or "discordParty" or "discordButton":
                _settings.Update(s =>
                {
                    switch (key)
                    {
                        case "discordChampion": s.DiscordChampion = value; break;
                        case "discordScore": s.DiscordScore = value; break;
                        case "discordPlace": s.DiscordPlace = value; break;
                        case "discordEvening": s.DiscordEvening = value; break;
                        case "discordParty": s.DiscordParty = value; break;
                        default: s.DiscordButton = value; break;
                    }
                });
                ShowInDiscord();
                break;
            case "augmentRatings":
                _settings.Update(s => s.AugmentRatings = value);

                if (!value)
                {
                    _state.AugmentTiers = false;
                }

                break;
        }
    }

    private async Task ExitAsync()
    {
        if (_exiting)
        {
            return;
        }

        _exiting = true;
        _trayIcon.Visible = false;
        _practice?.Hide();
        _app?.Hide();
        _push.Stop();
        _shutdown.Cancel();

        var stopping = Task.WhenAll(_tracking.StopAsync(), _game.StopAsync(), _uploading);
        await Task.WhenAny(stopping, Task.Delay(ShutdownTimeout));

        ExitThread();
    }

    private void TrySetStartup(bool enabled)
    {
        try
        {
            _startup.SetEnabled(enabled);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Log.Error("Start with Windows could not be changed", exception);
        }
    }

    private void TryRefreshStartupPath()
    {
        try
        {
            _startup.RefreshPath();
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Log.Error("The start-up entry could not be refreshed", exception);
        }
    }

    private void RefreshOnUiThread() => OnUiThread(Refresh);

    private void OnUiThread(Action action)
    {
        if (_exiting || _invoker.IsDisposed)
        {
            return;
        }

        try
        {
            _invoker.BeginInvoke(action);
        }
        catch (Exception exception) when (exception is InvalidOperationException or ObjectDisposedException)
        {
        }
    }

    private void Refresh()
    {
        if (_exiting)
        {
            return;
        }

        _toggleItem.Text = _tracking.IsRunning ? "Stop sending games" : "Send games again";
        _updateItem.Visible = _updates.Ready is not null;
        _updateItem.Text = _updates.Ready is { } ready ? (CanInstallHere() ? $"Restart to update to {ready.Version}" : $"Download {ready.Version}") : "";

        var status = _tracking.Status switch
        {
            LeagueClientStatus.TrackingPaused => "not sending games",
            LeagueClientStatus.Connected => "League is open",
            LeagueClientStatus.InGame => "in a game",
            _ => "waiting for League",
        };
        _trayIcon.Text = $"{AppInfo.Name}: {status}";

        PushState();
    }

    // Many changes come at once, so the page gets one state for them a moment later.
    private void PushState()
    {
        if (!_exiting && (_app is { IsDisposed: false, Visible: true } || LooseShown.Any()) && !_push.Enabled)
        {
            _push.Start();
        }
    }

    // The same state to every page that's shown: the window's, and each split panel's.
    private void PushStateNow()
    {
        _push.Stop();

        var window = _app is { IsDisposed: false, Visible: true } shown ? shown : null;
        var loose = LooseShown.ToList();

        if (_exiting || (window is null && loose.Count == 0) || BuildState() is not { } state)
        {
            return;
        }

        try
        {
            var json = JsonSerializer.Serialize(new { type = "state", state }, StateJson);
            window?.Post(json);

            foreach (var panel in loose)
            {
                panel.Post(json);
            }
        }
        catch (Exception exception) when (exception is InvalidOperationException or NotSupportedException or JsonException)
        {
            Log.Error("The window's state could not be sent", exception);
        }

        Announce(state);
    }

    private ViewState? BuildState()
    {
        _state.Shown = _app is { IsDisposed: false, Visible: true } || LooseShown.Any();
        _state.Docked = _app is { IsDisposed: false, IsDocked: true };
        _state.Over = _app is { IsDisposed: false, IsOver: true };
        _state.Maximized = _app is { IsDisposed: false, WindowState: FormWindowState.Maximized };

        try
        {
            return _state.Build();
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or KeyNotFoundException)
        {
            Log.Error("The window's state could not be built", exception);
            return null;
        }
    }

    private HeartbeatRequest CheckInStatus()
    {
        var sendsAram = _tracking.IsRunning && _settings.Read(s => s.AcceptedQueues.Contains(Queues.Aram));
        var snapshot = _game.Snapshot;

        return new HeartbeatRequest(
            AppInfo.Version,
            _tracking.IsClientConnected,
            _outbox.Count,
            _uploads.WaitingCount + _tracking.Capturing,
            _updates.LastErrorCode ?? _uploads.LastErrorCode,
            // With the practice client open, whoever was signed in to League before it still is.
            sendsAram && _tracking.IsClientConnected ? (snapshot.MadeUp ? _signedIn : AppStateBuilder.RiotId(snapshot)) : null,
            // The setting, not whether tracking runs: the first check-in can go out before it has started.
            _settings.Read(s => s.TrackingEnabled) ? null : true);
    }

    private static void OpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true })?.Dispose();
        }
        catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            Log.Error("The browser could not be opened", exception);
        }
    }

    private static class NativeMethods
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();
    }
}
