using AramTrackerCompanion.Api;
using AramTrackerCompanion.App;

namespace AramTrackerCompanion.Ui;

// "In a game now" on ARAM Tracker: when a game starts and when it ends, the website is told, for the account League is
// signed in to. The website shows it only to people the player lets see it (their own setting there), and forgets it
// within the hour. Not for a made-up client, and not while sending games is turned off.
internal sealed partial class TrayApplication
{
    // What the website was last told, so each start and end is said once.
    private bool _presencePlaying;

    private void TellPresence()
    {
        var snapshot = _game.Snapshot;
        var playing = snapshot.InGame && !snapshot.MadeUp;

        if (playing == _presencePlaying)
        {
            return;
        }

        if (_authentication.Token is not { } token || !_tracking.IsRunning || snapshot.MadeUp || AppStateBuilder.RiotId(snapshot) is not { } riotId)
        {
            _presencePlaying = false;
            return;
        }

        _presencePlaying = playing;
        var champion = snapshot.GamePlayers.FirstOrDefault(player => player.IsMe)?.ChampionId;
        var request = new PresenceRequest(riotId, playing, playing ? snapshot.QueueId : null, champion is > 0 ? champion : null);

        _ = Task.Run(async () =>
        {
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
                timeout.CancelAfter(TimeSpan.FromSeconds(10));
                await _api.PresenceAsync(token, request, timeout.Token);
            }
            catch (Exception error) when (error is ApiException or HttpRequestException or OperationCanceledException)
            {
                // An older website has no such endpoint, and a missed one only means the profile doesn't say it.
                Log.Info("Couldn't tell the website about the game", ("playing", playing), ("reason", error.GetType().Name));
            }
        });
    }
}
