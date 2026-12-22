using System.Diagnostics;
using AramTrackerCompanion.Dev;

namespace AramTrackerCompanion.Ui;

// Development builds only: records each game (Dev/GameRecorder), with a way to the folder in the tray menu.
internal sealed partial class TrayApplication
{
    private GameRecorder? _recorder;

    partial void StartRecorder()
    {
        var folder = Path.Combine(AppInfo.DataDirectory, "recordings");
        Directory.CreateDirectory(folder);

        _recorder = new GameRecorder(folder, RecorderSource.TryConnect);
        _recorder.Finished += (text, _) => OnUiThread(() => Notify("Recorded the game", text));


        _trayIcon.Text = $"{AppInfo.Name} {AppInfo.Version} dev";
        _trayIcon.ContextMenuStrip?.Items.Insert(1, new ToolStripMenuItem("Open recordings", null, (_, _) =>
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true })?.Dispose()));

        Log.Info("Development build: games are recorded on this PC");
        _ = Task.Run(() => _recorder.RunAsync(_shutdown.Token));
    }
}
