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

// Updating itself: whether it can install where it is, swapping in a release at a quiet moment, and a failed one.
internal sealed partial class TrayApplication
{
    private static bool CanInstallHere() =>
        AppInfo.ExePath is { } path
        && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
        && UpdateInstaller.CanWriteTo(Path.GetDirectoryName(path) ?? "");

    private async void OnUpdateReady()
    {
        Refresh();

        if (_updates.Ready is not { } ready)
        {
            _quietMoment.Stop();
            return;
        }

        if (_settings.Read(s => s.InstallUpdatesAutomatically) && CanInstallHere())
        {
            _quietMoment.Start();
            await InstallUpdateAsync(automatic: true);
            return;
        }

        _quietMoment.Stop();

        if (_readyAnnounced != ready.Version)
        {
            _readyAnnounced = ready.Version;
            Notify($"{ready.Version} is {(CanInstallHere() ? "ready" : "out")}", CanInstallHere() ? "Restart to update from the tray menu." : "Download it from the tray menu.");
        }
    }

    // Swaps the exe, starts the new one and waits for it to say it runs. If it doesn't, the old one goes back.
    private async Task InstallUpdateAsync(bool automatic)
    {
        if (_installing || _exiting || _updates.Ready is not { } ready || _updates.ReadyFile is not { } file)
        {
            return;
        }

        if (!CanInstallHere())
        {
            if (!automatic)
            {
                OpenUrl(ready.Url);
            }

            return;
        }

        // A game in champion select or in progress is no moment either: the window would vanish mid-game.
        if (_tracking.IsBusy || _uploads.IsSending || _practice is not null || _game.Snapshot.InChampSelect || _game.Snapshot.InGame)
        {
            if (!automatic)
            {
                _state.Notice = _practice is not null ? "Close the practice client first, then update." : "A game is being played or sent. The update waits until it's done.";
                PushState();
            }

            return;
        }

        _installing = true;
        _quietMoment.Stop();
        var exe = AppInfo.ExePath!;

        // The new version shows these once, as "What's new".
        _settings.Update(s =>
        {
            s.WhatsNewVersion = ready.Version;
            s.WhatsNewNotes = ready.Notes;
            s.WhatsNewSeen = false;
        });

        try
        {
            UpdateInstaller.Swap(exe, file, ready.Sha256);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Log.Error("The update could not be put in place", exception, ("version", ready.Version));
            Failed(ready.Version);
            return;
        }

        var channel = $"ARAMTrackerCompanion.Update.{Guid.NewGuid():N}";
        var started = InstanceChannel.WaitForMessageAsync(channel, StartTimeout);
        var start = new ProcessStartInfo(exe) { UseShellExecute = false };
        start.ArgumentList.Add(StartupService.MinimizedArgument);
        start.ArgumentList.Add(UpdateInstaller.UpdatedFromArgument + AppInfo.Version);
        start.ArgumentList.Add(UpdateInstaller.ChannelArgument + channel);

        // Started away from the window's thread, because Windows can stop it with a message box of its own. The wait
        // for "started" ends on time either way.
        var launch = Task.Run(() => Process.Start(start));

        if (await started == UpdateInstaller.StartedMessage)
        {
            Log.Info("Handing over to the update", ("version", ready.Version));
            (await launch)?.Dispose();
            await ExitAsync();
            return;
        }

        Log.Warn("The update didn't start in time, going back", ("version", ready.Version));
        Process? process = null;

        try
        {
            process = launch.IsCompletedSuccessfully ? launch.Result : null;

            if (launch.Exception is { } failure)
            {
                Log.Error("The updated companion could not be started", failure.GetBaseException(), ("version", ready.Version));
            }

            if (process is { HasExited: false })
            {
                process.Kill();
                process.WaitForExit(5000);
            }

            UpdateInstaller.Restore(exe);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Log.Error("Going back after a failed update failed", exception);
        }
        finally
        {
            process?.Dispose();
        }

        Failed(ready.Version);
    }

    private void Failed(string version)
    {
        _installing = false;
        _settings.Update(s => s.FailedUpdateVersion = version);
        _updates.LastErrorCode = "update_failed";
        _updates.Forget();
    }
}
