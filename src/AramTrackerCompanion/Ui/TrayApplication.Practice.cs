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

// The practice client, Discord status and going back to Now.
internal sealed partial class TrayApplication
{
    // A made-up League client to click through: lobby, champion select, the game and its end. The window follows it
    // like the real one until it's closed, with made-up numbers for what ARAM Tracker would say.
    private void StartPractice()
    {
        if (_practice is { } open)
        {
            open.Activate();
            return;
        }

        if (_exiting || !_hasWindow || _game.Snapshot is { MadeUp: true } or { InChampSelect: true } or { InGame: true } || _tracking.Status == LeagueClientStatus.InGame)
        {
            _state.Notice = "Finish your game first. The practice client is for in between.";
            return;
        }

        var evening = new PracticeEvening
        {
            Names = id => _catalog.Find(id) is { } champion ? (champion.Alias, champion.Name) : null,
            Tags = id => _catalog.Find(id)?.Tags,
            Build = UsualBuild,
        };
        evening.Changed += () => OnUiThread(() =>
        {
            _state.Practice = _practice is null ? null : new PracticePart(evening.Event?.Key, evening.Event?.Name, evening.Party);
            PushState();
        });

        // The real client gets a new look when it's back, without a word about the evening in between.
        _leagueStatus = LeagueStatus.NotRunning;
        ShowNow();

        _practice = new PracticeWindow(evening, _api.Website, () => _catalog.Version);
        _practice.FormClosed += (_, _) => StopPractice();
        _practice.HandleCreated += (_, _) => _practiceWindow = _practice?.Handle ?? IntPtr.Zero;
        _state.Practice = new PracticePart(null, null, 0);
        _state.MadeUp = new DemoSite(_website, evening);
        _game.Use(new DemoLeagueConnector(evening));
        _practice.Show();
        Log.Info("The practice client was opened");
    }


    // The Discord status, while the player has it on: the game, champion select or the evening, and their place this month.
    // Off, it's still worked out while the window is open, for the settings to show what it would say.
    private void ShowInDiscord()
    {
        var on = _settings.Read(s => s.DiscordStatus && !s.Minimal);
        var snapshot = _game.Snapshot;
        FollowParty(snapshot);

        if (!on && (_settings.Read(s => s.Minimal) || _app is not { IsDisposed: false, Visible: true }))
        {
            _discord.Show(false, null);
            return;
        }

        var queueId = Queues.IsTracked(snapshot.QueueId) ? snapshot.QueueId!.Value : _state.PickedQueue ?? Queues.Aram;

        // The loading screen first, then the game's own clock once it has one.
        if (snapshot is { InGame: true, GameId: { } game } && (_discordGame.Id != game || (!_discordGame.Exact && snapshot.Live is not null)))
        {
            _discordGame = (game, DateTimeOffset.UtcNow - TimeSpan.FromSeconds(snapshot.Live?.GameTime ?? 0), snapshot.Live is not null);
        }

        var champions = _catalog.With(snapshot);
        var now = snapshot.MadeUp ? null : _website.Now(queueId, AppStateBuilder.RiotId(snapshot));

        _discord.Show(on, DiscordPresence.For(
            snapshot,
            queueId,
            now,
            id => champions.TryGetValue(id, out var champion) ? (champion.Alias, champion.Name) : null,
            _catalog.Version,
            snapshot.InGame && snapshot.GameId == _discordGame.Id ? _discordGame.Since : null,
            _settings.Read(s => s.DiscordShows()),
            _discordParty.Size,
            _discordParty.Id));
    }

    // How many are in the player's party: from the lobby, and kept through champion select and the game, as the client
    // may stop telling once the game starts. The party gets a name of its own for Discord, made up, that says nothing.
    private void FollowParty(GameSnapshot snapshot)
    {
        if (snapshot.Lobby.Count > 0)
        {
            _discordParty = (snapshot.Lobby.Count, _discordParty.Id ?? Guid.NewGuid().ToString("N"));
        }
        else if (!snapshot.InChampSelect && !snapshot.InGame)
        {
            _discordParty = (0, null);
        }
    }

    private string? CurrentGame() => _game.Snapshot is { InGame: true, GameId: { } id } ? id.ToString(CultureInfo.InvariantCulture) : null;

    private void StopPractice()
    {
        if (_practice is null)
        {
            return;
        }

        LeaveOver(backToGame: false);
        CloseLoose();
        _practice = null;
        _practiceWindow = IntPtr.Zero;
        LeaveClient();
        _game.Use(new LocalLeagueConnector());
        _state.Practice = null;
        _state.MadeUp = null;
        ShowNow();
        HoldKeys();

        if (!_tracking.IsClientConnected)
        {
            _signedIn = null;
        }

        PushState();
    }

    private void ShowNow()
    {
        _state.Page = "now";
        _state.PickedQueue = null;
        _state.PickedAccount = null;
        _state.OpenMatchId = null;
    }

    // A real game comes first.
    private void LeavePracticeForGame()
    {
        if (_tracking.Status == LeagueClientStatus.InGame)
        {
            _practice?.Close();
        }
    }
}
