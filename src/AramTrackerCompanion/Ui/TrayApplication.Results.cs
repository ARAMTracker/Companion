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

// What a finished game earned, notifications about it and the evening, and the news worth telling between games.
internal sealed partial class TrayApplication
{
    // While a finished game isn't counted yet, builds the state every couple of seconds, which asks ARAM Tracker again
    // when it's due (SiteInsightsService waits 10 seconds between questions). An open window gets the new state; a
    // hidden one only looks at it, for the notification.
    private void WatchForResult()
    {
        if (_exiting || _game.Snapshot.PostGame is not { } result || _announced.Contains(result.MatchId))
        {
            return;
        }

        var ended = DateTimeOffset.FromUnixTimeMilliseconds(result.StartedAt).AddSeconds(result.DurationSeconds);

        if (DateTimeOffset.UtcNow - ended > WaitForResult)
        {
            return;
        }

        if (_app is { IsDisposed: false, Visible: true })
        {
            PushState();
        }
        else if (BuildState() is { } state)
        {
            Announce(state);
        }
    }

    // A notification for what a game earned once it's counted, when the window isn't there to show it. Said once, and
    // never over a game: the window shows it in champion select and in the next game too.
    private void Announce(ViewState state)
    {
        if ((state.Result ?? state.Last) is not { Earned: { Counted: true } earned } result || !_announced.Add(result.Game.MatchId))
        {
            return;
        }

        // The month, the goals and the picks have this game in them now.
        if (!state.App.Demo)
        {
            _website.RefreshMine();
        }

        var seen = WindowInFront || ((state.Stage == "pick" || state.App.Demo) && _app is { IsDisposed: false, Visible: true, WindowState: not FormWindowState.Minimized });

        if (!seen && state.Stage != "playing" && _settings.Read(s => s.NotifyGames && !s.Minimal))
        {
            var title = GameTitle(result.Game.Win, result.Game.Champion.Name, earned);
            Notify(state.App.Demo ? $"Practice: {title}" : title, GameNews(earned));
        }
    }

    internal static string GameTitle(bool win, string champion, GameEarnedResponse earned)
    {
        var what = $"{(win ? "Victory" : "Defeat")}{(champion.Length > 0 ? $" on {champion}" : "")}";
        return earned.Points is { } points ? string.Create(CultureInfo.InvariantCulture, $"{what}: {points:+#,0;-#,0;0} points") : string.Create(CultureInfo.InvariantCulture, $"{what}: +{earned.Xp:N0} XP");
    }

    // Up to three lines: the place on the board, achievement levels, a finished mission set, then quests and missions.
    internal static string GameNews(GameEarnedResponse earned)
    {
        var lines = new List<string>();

        if (earned.Race is { } race)
        {
            lines.Add(race.After.Rank < race.Before.Rank ? $"#{race.Before.Rank} to #{race.After.Rank} this month" : $"#{race.After.Rank} this month");
        }

        lines.AddRange((earned.Achievements ?? []).Select(a => $"{a.Name} {a.Level}".Trim()));
        lines.AddRange((earned.Missions ?? []).Where(m => m.SetFinished && m.Set is not null).Select(m => $"{m.Set} finished").Distinct());

        var done = (earned.Quests?.Count ?? 0) + (earned.Missions ?? []).Count(m => !m.SetFinished);

        if (done > 0)
        {
            lines.Add(done == 1 ? "1 quest or mission done" : $"{done} quests and missions done");
        }

        if (earned.Near is [var near, ..])
        {
            lines.Add(near.GamesLeft is { } left ? $"{left} more {(left == 1 ? "game" : "games")} to {near.Name}" : $"Close to {near.Name}");
        }

        return lines.Count == 0 ? string.Create(CultureInfo.InvariantCulture, $"+{earned.Xp:N0} XP") : string.Join("\n", lines.Take(3));
    }

    // Asks for the month again while League is open, so a change comes in (OnSiteChanged) even with the window closed.
    private void LookAround()
    {
        if (!_exiting && _authentication.IsLinked && _game.Snapshot is { MadeUp: false, Status: LeagueStatus.Connected, InGame: false, InChampSelect: false } && _settings.Read(s => s.NotifyNews && !s.Minimal))
        {
            _ = BuildState();
        }
    }

    private void OnSiteChanged()
    {
        PushState();
        ShowInDiscord();

        var snapshot = _game.Snapshot;

        if (snapshot.MadeUp || snapshot.InGame || snapshot.InChampSelect || BuildState() is not { Now: { } now })
        {
            return;
        }

        var last = _settings.Read(s => s.LastNewsId);
        var note = _news.Look(now, last, DateTimeOffset.UtcNow, out var newest);

        if (newest != last)
        {
            _settings.Update(s => s.LastNewsId = newest);
        }

        if (note is not null && !WindowInFront && _settings.Read(s => s.NotifyNews && !s.Minimal))
        {
            Notify(note.Title, note.Text, note.Url);
        }
    }

    // League was closed after a few games: the evening in one line.
    private void SayGoodnight()
    {
        if (!_settings.Read(s => s.NotifyGames && !s.Minimal) || BuildState() is not { Evening: { Live: true, Games.Count: >= 3 } evening } state)
        {
            return;
        }

        var points = evening.Points is { } total ? string.Create(CultureInfo.InvariantCulture, $", {total:+#,0;-#,0;0} points") : "";
        var place = state.Now?.Month?.Rank is { } rank ? $"You're #{rank} in {state.Mode.Label} this month." : "See you next time.";
        Notify($"{evening.Games.Count} games, {evening.Wins} won{points}", place);
    }
}
