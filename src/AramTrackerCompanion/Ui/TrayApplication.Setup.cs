namespace AramTrackerCompanion.Ui;

// The full app or the minimal one (AppSettings.Minimal): picked on the first run, and changed in Settings. The minimal
// one leaves the full one's switches as they are, so going back is the app as it was.
internal sealed partial class TrayApplication
{
    private void UseMinimal(bool minimal)
    {
        _settings.Update(s => s.Minimal = minimal);

        if (minimal)
        {
            // Nothing stays over the game or beside the client.
            LeaveOver(backToGame: false);
            CloseLoose();
            _follow.Stop();
            _dockedTo = null;
            _state.AugmentTiers = false;
            _state.AugmentPicker = false;
            _state.Page = "now";
        }

        HoldKeys();
        ShowInDiscord();

        if (_app is { IsDisposed: false } window)
        {
            window.UseCompact(minimal, _settings.Read(s => minimal ? s.CompactBounds : s.WindowBounds));
        }

        Log.Info("The app's layout was picked", ("layout", minimal ? "minimal" : "full"));
    }
}
