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

// Over the game: the keys, the panels in a column beside the game or split into windows, and putting them away.
internal sealed partial class TrayApplication
{
    // ---- Over the game

    // The keys are only held while a game is played: the rest of the time they do what they always did.
    private void HoldKeys()
    {
        var snapshot = _game.Snapshot;

        if (_exiting || !_hasWindow || !snapshot.InGame || !_settings.Read(s => s.OverGame && !s.Minimal))
        {
            _hotKey?.Release();
            return;
        }

        _hotKey ??= NewHotKey();
        var keys = _settings.Read(s => s.OverGameKeys);
        var game = snapshot.GameId?.ToString(CultureInfo.InvariantCulture) ?? "";

        if (!_hotKey.Hold(keys) && _keysTakenSaid != game)
        {
            _keysTakenSaid = game;
            Log.Warn("Another app has the keys for over the game", ("keys", keys));
            _state.Notice = $"Another app uses {Spaced(keys)}, so it can't bring ARAM Tracker over the game. Pick other keys in Settings.";
        }
    }

    private HotKey NewHotKey()
    {
        var hotKey = new HotKey(() => GamePlace() is { } game && GameWindow.InFront == game.Handle);
        hotKey.WasPressed += how =>
        {
            Log.Info("The keys for over the game were pressed", ("heard", how));
            ToggleOver();
        };
        return hotKey;
    }

    private static string Spaced(string keys) => keys.Replace("+", " + ", StringComparison.Ordinal);

    // Whether anything is over the game: the column, or a panel in a window of its own.
    private bool OverShown => _app is { IsDisposed: false, IsOver: true, Visible: true } || LooseShown.Any();

    private IEnumerable<PanelWindow> LooseShown => _loose.Values.Where(window => !window.IsDisposed && window.Visible);

    // The keys, or the window's own button: over the game when it isn't, and away again when it is.
    private void ToggleOver()
    {
        if (OverShown)
        {
            LeaveOver(backToGame: true);
            return;
        }

        // Closed to the tray while it was over the game: it goes over it again.
        if (_app is { IsDisposed: false, IsOver: true } over)
        {
            over.LeaveOver();
        }

        if (_exiting || !_hasWindow || !_game.Snapshot.InGame || GamePlace() is not { } game)
        {
            Log.Info("Nothing to go over", ("inGame", _game.Snapshot.InGame), ("gameWindow", GamePlace() is not null));
            return;
        }

        ShowNow();
        ArrangeOver(game);
        Rest();
        PushStateNow();
    }

    // Over the game: the column with the panels left in it, and a window of its own for each panel split out of it,
    // where the player put it. A panel split just now goes beside the column, by where it was in it (Top, in the page's
    // pixels). With every panel off, the column still comes, to say so and to turn them on again.
    private void ArrangeOver((IntPtr Handle, Rectangle Bounds) game, string? split = null, float top = 0)
    {
        _overGame = game.Handle;
        _overOn = game.Bounds;
        var scale = ScreenScale.Of(game.Bounds);
        var state = BuildState();
        var (column, loose) = InGamePanels.Over(
            _settings.Read(s => s.HiddenOverPanels.ToList()),
            _settings.Read(s => s.LoosePanels.ToList()),
            InGamePanels.Drawable(state?.Playing, state?.Mode.QueueId ?? Queues.Aram));
        var columnAt = _app is { IsDisposed: false, IsOver: true, Visible: true } shown ? shown.Bounds : (Rectangle?)null;

        if (column.Count > 0 || loose.Count == 0)
        {
            var window = EnsureWindow();

            if (!window.Failed)
            {
                var place = OverPlacement.On(game.Bounds, scale, _settings.Read(s => s.OverGamePlace), window.MinimumSize);
                window.ShowOver(place);
                columnAt = place;
            }
        }
        else if (_app is { IsDisposed: false, IsOver: true } emptied)
        {
            emptied.LeaveOver();
        }

        var places = _settings.Read(s => new Dictionary<string, string>(s.PanelPlaces));
        var placed = new List<Rectangle>();
        var gap = (int)(10 * scale);

        // The ones with a place first, so a new one keeps out of their way.
        foreach (var key in loose.OrderBy(key => key == split || !places.ContainsKey(key)))
        {
            var window = LooseWindow(key);
            window.MostHeight = PanelWindow.MostHeightOver(game.Bounds);
            var height = window.Visible ? window.Height : (int)(180 * scale);
            var saved = key == split ? null : places.GetValueOrDefault(key);
            var beside = LoosePlacement.Beside(game.Bounds, scale, columnAt, key == split ? (int)(top * scale) : 0);
            var place = LoosePlacement.On(game.Bounds, scale, saved, beside, height);

            if (saved is null)
            {
                place = LoosePlacement.Clear(place, placed, game.Bounds, gap);
            }

            window.ShowAt(place);
            placed.Add(window.Bounds);

            if (saved is null)
            {
                _settings.Update(s => s.PanelPlaces[key] = LoosePlacement.Save(place, game.Bounds));
            }
        }

        foreach (var (key, window) in _loose.Where(pair => !loose.Contains(pair.Key) && !pair.Value.IsDisposed && pair.Value.Visible))
        {
            window.PutAway();
        }

        Log.Info("Over the game", ("game", $"{game.Bounds.Width}x{game.Bounds.Height}"), ("column", string.Join(",", column)), ("split", string.Join(",", loose)));
    }

    // A panel's own window, made the first time it's split out in a game and kept until the game ends.
    private PanelWindow LooseWindow(string key)
    {
        if (_loose.TryGetValue(key, out var known) && !known.IsDisposed)
        {
            return known;
        }

        var window = new PanelWindow(key, _api.Website) { Fade = _settings.Read(s => s.OverOpacity) };
        window.CommandReceived += command => OnUiThread(async () => await OnCommandAsync(command));
        window.Placed += placed => _settings.Update(s => s.PanelPlaces[placed.Key] = LoosePlacement.Save(placed.Bounds, _overOn));
        _loose[key] = window;
        return window;
    }

    // A game that's over takes its panels' windows with it: the next game makes its own.
    private void CloseLoose()
    {
        foreach (var window in _loose.Values)
        {
            window.Dispose();
        }

        _loose.Clear();
    }

    // Panels turned on or off, or split out or put back, while they're over the game: arranged again at once.
    private void RearrangeOver(string? split = null, float top = 0)
    {
        if (OverShown && GamePlace() is { } game)
        {
            ArrangeOver(game, split, top);
            PushStateNow();
        }
    }

    // Back to how the window was, and the panels' own windows away. The keys go back to the game when one of the
    // companion's windows had them.
    private void LeaveOver(bool backToGame)
    {
        var front = GameWindow.InFront;
        var hadKeys = LooseShown.Any(window => window.Handle == front);

        foreach (var window in LooseShown.ToList())
        {
            window.PutAway();
        }

        if (_app is { IsDisposed: false, IsOver: true } over)
        {
            hadKeys |= front == over.Handle;
            over.LeaveOver();
        }

        var game = _overGame;
        _overGame = IntPtr.Zero;

        if (backToGame && hadKeys && game != IntPtr.Zero)
        {
            GameWindow.Focus(game);
        }

        Rest();
        PushState();
    }

    // The game's picture: the practice client's while it's open, and League's own.
    private (IntPtr Handle, Rectangle Bounds)? GamePlace() => _practice is not null ? GameWindow.Of(_practiceWindow)
        : _game.Snapshot.MadeUp ? null
        : GameWindow.Find();

    private void SetOverKeys(string? keys)
    {
        if (OverKeys.Normal(keys) is not { } normal)
        {
            _state.Notice = "Use Ctrl or Alt, and one more key.";
            return;
        }

        _hotKey ??= NewHotKey();

        if (!_hotKey.CanHold(normal))
        {
            _state.Notice = $"Another app uses {Spaced(normal)}. Pick other keys.";
            return;
        }

        _settings.Update(s => s.OverGameKeys = normal);
        _keysTakenSaid = null;
        HoldKeys();
    }
}
