namespace AramTrackerCompanion.Settings;

internal sealed class AppSettings
{
    public string ApiBaseUrl { get; set; } = AppInfo.DefaultApiBaseUrl;

    public bool SetupCompleted { get; set; }

    public bool TrackingEnabled { get; set; } = true;

    // The minimal app: a small window with how the sending goes, and nothing else. It never opens by itself, puts
    // nothing over the game, holds no keys, reads nothing off the screen, leaves Discord alone and says nothing but what
    // the app itself needs to. For players who have other League apps doing all that. The full app's own switches are
    // kept as they were, for when the player goes back to it.
    public bool Minimal { get; set; }

    public bool CloseToTray { get; set; } = true;

    public long? InstallationId { get; set; }

    public string? InstallationName { get; set; }

    public List<string> LinkedAccounts { get; set; } = [];

    public List<string> ProcessedMatchIds { get; set; } = [];

    public string? LastTrackedMatchId { get; set; }

    public DateTimeOffset? LastTrackedAt { get; set; }

    public DateTimeOffset? LastUploadAt { get; set; }

    public string? LastUploadProblem { get; set; }

    public bool InstallUpdatesAutomatically { get; set; } = true;

    // When the website last answered a check-in or a release check.
    public DateTimeOffset? LastSiteContactAt { get; set; }

    // A version that was installed and didn't start. Not tried again until a newer one is out.
    public string? FailedUpdateVersion { get; set; }

    // The queues the website takes, from the check-in. A website that doesn't say only takes Mayhem.
    public List<int> AcceptedQueues { get; set; } = [2400];

    // Bring the window up, without taking focus, when champion select starts.
    public bool OpenOnChampSelect { get; set; } = true;

    // In champion select, sit beside the League client as a narrow panel when there's room next to it.
    public bool DockBesideClient { get; set; } = true;

    // Put the window away when the game starts.
    public bool HideInGame { get; set; }

    // Keys that bring the window over the game and put it away again. Only held while a game is played.
    public bool OverGame { get; set; } = true;

    public string OverGameKeys { get; set; } = App.OverKeys.Usual;

    // Where the player moved the window over the game, as shares of the game's picture. Empty is the usual place.
    public string? OverGamePlace { get; set; }

    // The in-game panels the player turned off in the window, by key (App.InGamePanels). Every panel shows until then.
    public List<string> HiddenPanels { get; set; } = [];

    // The ones turned off over the game: its own, and fewer to start with, as a column of every panel is taller than
    // the game (App.InGamePanels.OverOffAtFirst).
    public List<string> HiddenOverPanels { get; set; } = [.. App.InGamePanels.OverOffAtFirst];

    // How see-through the panels are over the game, in percent (App.SeeThrough): 100 is solid. And whether they go
    // solid while they're being used: the mouse over them, or a skill point to spend.
    public int OverOpacity { get; set; } = App.SeeThrough.Most;

    public bool OverSolidWhenUsed { get; set; } = true;

    // The in-game panels split out of the column into windows of their own over the game, and where each was put: the
    // share of the game's picture its top left corner is at, "x,y" (App.LoosePlacement).
    public List<string> LoosePanels { get; set; } = [];

    public Dictionary<string, string> PanelPlaces { get; set; } = [];

    // Moving art and the result's animation. Off shows everything at once.
    public bool Motion { get; set; } = true;

    // A notification when the owner's place on the month's board drops, or something else happens to them on the site.
    public bool NotifyNews { get; set; } = true;

    // The newest inbox item already told about, so nothing is said twice.
    public long LastNewsId { get; set; }

    // A Windows notification with what a game earned, once ARAM Tracker has counted it.
    public bool NotifyGames { get; set; } = true;

    // Whether ARAM Tracker has made this account a beta tester: it's then offered beta releases. From the check-in.
    public bool BetaTester { get; set; }

    // The notes of the update being installed, shown once by the new version as "What's new".
    public string? WhatsNewVersion { get; set; }

    public string? WhatsNewNotes { get; set; }

    public bool WhatsNewSeen { get; set; }

    // Where the window was: "x,y,width,height" in screen pixels, with ",max" when maximised.
    public string? WindowBounds { get; set; }

    // The same for the minimal app's small window, which has a place of its own.
    public string? CompactBounds { get; set; }

    // Show what's being played in the player's Discord status. Off until they turn it on.
    public bool DiscordStatus { get; set; }

    // What the status may show (Discord.DiscordShows), each on until the player turns it off.
    public bool DiscordChampion { get; set; } = true;

    public bool DiscordScore { get; set; } = true;

    public bool DiscordPlace { get; set; } = true;

    public bool DiscordEvening { get; set; } = true;

    public bool DiscordParty { get; set; } = true;

    public bool DiscordButton { get; set; } = true;

    public Discord.DiscordShows DiscordShows() =>
        new(DiscordChampion, DiscordScore, DiscordPlace, DiscordEvening, DiscordParty, DiscordButton);

    // ARAM Tracker's 1 to 5 ratings of the augments over the game: the list of every augment, and the ratings next to
    // the ones taken most. Off until the player turns it on, until Riot has looked at it (README, "In game").
    public bool AugmentRatings { get; set; }
}
