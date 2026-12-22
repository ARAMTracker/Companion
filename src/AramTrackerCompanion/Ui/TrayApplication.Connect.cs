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

// Connecting to ARAM Tracker (from the app, a code or the aramtracker:// link), the other Riot accounts, and sending games on or off.
internal sealed partial class TrayApplication
{
    // Connecting without a code: the website's page opens in the browser, the player confirms there while signed in with
    // Riot, and this waits until they have. League's Riot ID goes along, so the page can say whether it's theirs.
    private async Task ConnectFromAppAsync()
    {
        if (_state.PairingBusy || _authentication.IsLinked || _connecting is not null)
        {
            return;
        }

        using var connecting = CancellationTokenSource.CreateLinkedTokenSource(_shutdown.Token);
        _connecting = connecting;
        _state.Connecting = true;
        _state.PairingError = null;
        PushStateNow();

        try
        {
            var riotId = _game.Snapshot.MadeUp ? null : AppStateBuilder.RiotId(_game.Snapshot);
            var end = await _authentication.ConnectAsync(riotId, page =>
            {
                _connectPage = page;
                OpenUrl(page.AbsoluteUri);
            }, connecting.Token);

            if (end == ConnectEnd.Connected)
            {
                _updates.Wake();

                // It was confirmed in the browser, which is in front: the window comes back, and says it's done.
                var linked = _settings.Read(s => s.LinkedAccounts.ToList());
                var account = riotId is not null && linked.Contains(riotId, StringComparer.OrdinalIgnoreCase) ? riotId : linked.FirstOrDefault();
                Notify("Connected to ARAM Tracker", account is null ? "Your games are sent from now on." : $"As {account}. Your games are sent from now on.");
                ShowWindow();
            }
            else
            {
                _state.PairingError = end == ConnectEnd.Denied
                    ? "It was turned down on the website, so it isn't connected."
                    : "The page ran out before it was confirmed. Press Connect to try again.";
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (ApiException exception)
        {
            _state.PairingError = exception.Failure is ApiFailure.Network or ApiFailure.Server
                ? "ARAM Tracker can't be reached right now. Try again in a moment."
                : exception.Message;
        }
        finally
        {
            _connecting = null;
            _connectPage = null;
            _state.Connecting = false;
        }
    }

    // After the website's Riot sign-in was opened to add the account League is signed in to: the accounts are asked for
    // again every little while for a few minutes, so the games kept for it go as soon as it's added.
    private async Task WatchForNewAccountAsync()
    {
        var before = _settings.Read(s => s.LinkedAccounts.Count);

        for (var i = 0; i < 20; i++)
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(15), _shutdown.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            await _authentication.VerifyAsync(_shutdown.Token);

            if (_settings.Read(s => s.LinkedAccounts.Count) > before || !_authentication.IsLinked)
            {
                return;
            }
        }
    }

    private async Task PairFromAppAsync(string code)
    {
        if (_state.PairingBusy)
        {
            return;
        }

        _state.PairingBusy = true;
        _state.PairingError = null;
        PushStateNow();

        try
        {
            await _authentication.PairAsync(code, _shutdown.Token);
            _updates.Wake();
        }
        catch (ApiException exception)
        {
            _state.PairingError = exception.Failure == ApiFailure.InvalidCode
                ? "That code is wrong, used or older than 10 minutes. Make a new one on the website."
                : exception.Message;
        }
        finally
        {
            _state.PairingBusy = false;
        }
    }

    private static bool KeyPage(string host) => false;

    // Links from the page open in the browser, and only to the website, GitHub or Microsoft's WebView2 download.
    private void OpenAllowedUrl(string? url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            return;
        }

        var website = _api.Website;
        var allowed = (uri.Scheme == Uri.UriSchemeHttps && (uri.Host.Equals(website.Host, StringComparison.OrdinalIgnoreCase)
                || uri.Host is "aramtracker.com" or "www.aramtracker.com" or "github.com" or "developer.microsoft.com" || KeyPage(uri.Host)))
            || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback && website.IsLoopback);

        if (allowed)
        {
            OpenUrl(uri.AbsoluteUri);
        }
        else
        {
            Log.Warn("A link to another site was not opened", ("host", uri.Host));
        }
    }

    private async Task ToggleSendingAsync()
    {
        if (_tracking.IsRunning)
        {
            await _tracking.StopAsync();
            _settings.Update(s => s.TrackingEnabled = false);
        }
        else
        {
            _tracking.Start();
            _settings.Update(s => s.TrackingEnabled = true);
        }

        // The website looks for the owner's games itself while nothing is sent.
        _updates.Wake();
        Refresh();
    }

    private async void OnMessageFromSecondLaunch(string message)
    {
        if (LinkProtocol.ReadPairingCode(message) is { } code)
        {
            await PairFromLinkAsync(code);
        }

        ShowWindow();
    }

    // Any web page can open the link, so ask first.
    private async Task PairFromLinkAsync(string code)
    {
        if (_exiting || _pairingFromLink)
        {
            return;
        }

        _pairingFromLink = true;
        var owner = _app is { IsDisposed: false, Visible: true } ? _app : null;

        try
        {
            owner?.Activate();

            var question = _authentication.IsLinked
                ? "This companion is already connected to an ARAM Tracker account. Replace that with the account that just asked to connect?"
                : "Connect this companion to your ARAM Tracker account?";

            var answer = MessageBox.Show(
                owner,
                question + "\n\nOnly continue if you just pressed Connect the companion on aramtracker.com.",
                AppInfo.Name,
                MessageBoxButtons.OKCancel,
                MessageBoxIcon.Question);

            if (answer != DialogResult.OK)
            {
                Log.Info("Pairing from a link was declined");
                return;
            }

            if (_authentication.IsLinked)
            {
                await _authentication.DisconnectAsync(_shutdown.Token);
            }

            await _authentication.PairAsync(code, _shutdown.Token);
            _updates.Wake();
        }
        catch (ApiException exception)
        {
            MessageBox.Show(
                owner,
                exception.Failure == ApiFailure.InvalidCode
                    ? "That link has already been used or is older than 10 minutes. Press Connect the companion on the website again."
                    : exception.Message,
                AppInfo.Name,
                MessageBoxButtons.OK,
                MessageBoxIcon.Warning);
        }
        finally
        {
            _pairingFromLink = false;
            Refresh();
        }
    }
}
