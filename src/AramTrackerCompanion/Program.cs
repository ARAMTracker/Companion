using AramTrackerCompanion.Ui;
using AramTrackerCompanion.Updates;

namespace AramTrackerCompanion;

internal static class Program
{
    private static readonly string InstanceName = @"Local\ARAMTrackerCompanion.Instance" + AppInfo.InstanceSuffix;

    // Plays a made-up game in the window instead of reading the League client. Tracking still reads the real one.
    private const string DemoArgument = "--demo";

    // How long a freshly updated companion waits for the old one to exit.
    private static readonly TimeSpan HandOverTimeout = TimeSpan.FromSeconds(60);

    [STAThread]
    private static void Main(string[] arguments)
    {
        var link = arguments.FirstOrDefault(a => a.StartsWith(LinkProtocol.Scheme + ":", StringComparison.OrdinalIgnoreCase));
        var updatedFrom = UpdateInstaller.Argument(arguments, UpdateInstaller.UpdatedFromArgument);
        var updateChannel = UpdateInstaller.Argument(arguments, UpdateInstaller.ChannelArgument);

        // Started by an update: tell the old version this one runs, so it exits and lets go of the instance lock.
        if (updateChannel is not null)
        {
            InstanceChannel.TrySend(UpdateInstaller.StartedMessage, updateChannel);
        }

        using var instance = new Mutex(initiallyOwned: false, InstanceName);

        if (!TryOwn(instance, updateChannel is null ? TimeSpan.Zero : HandOverTimeout))
        {
            if (updateChannel is null)
            {
                InstanceChannel.TrySend(link ?? InstanceChannel.ShowWindowMessage);
            }

            return;
        }

        try
        {
            Run(arguments, link, updatedFrom);
        }
        finally
        {
            instance.ReleaseMutex();
        }
    }

    private static void Run(string[] arguments, string? link, string? updatedFrom)
    {
        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Log.Error("Unhandled interface error", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            if (e.ExceptionObject is Exception exception)
            {
                Log.Error("Unhandled error", exception, ("at", OurFrame(exception) ?? FirstFrame(exception)));
            }
        };

        var startMinimized = arguments.Contains(StartupService.MinimizedArgument, StringComparer.OrdinalIgnoreCase);
        var demo = arguments.Contains(DemoArgument, StringComparer.OrdinalIgnoreCase);
        Log.Info("Companion started", ("version", AppInfo.Version), ("minimized", startMinimized), ("fromLink", link is not null), ("updatedFrom", updatedFrom), ("demo", demo));

        if (updatedFrom is not null && AppInfo.ExePath is { } exePath)
        {
            _ = Task.Run(() => UpdateInstaller.RemoveOldAsync(exePath));
        }

        using var channel = new InstanceChannel();
        using var application = new TrayApplication(startMinimized, channel, LinkProtocol.ReadPairingCode(link), updatedFrom, demo);
        Application.Run(application);

        Log.Info("Companion stopped");
    }

    // The app's own method an error came through, to find it by: names only, never a path or a value.
    private static string? OurFrame(Exception exception) => new System.Diagnostics.StackTrace(exception, false).GetFrames()
        .Select(frame => frame.GetMethod())
        .FirstOrDefault(method => method?.DeclaringType?.FullName?.StartsWith("AramTrackerCompanion", StringComparison.Ordinal) == true) is { } found
        ? $"{found.DeclaringType!.Name}.{found.Name}"
        : null;

    // Where it was thrown when none of the frames is ours (a timer or a socket inside .NET, say), so the log still says.
    private static string? FirstFrame(Exception exception) => new System.Diagnostics.StackTrace(exception, false).GetFrames()
        .Select(frame => frame.GetMethod())
        .FirstOrDefault(method => method?.DeclaringType is not null) is { } found
        ? $"{found.DeclaringType!.FullName}.{found.Name}"
        : null;

    private static bool TryOwn(Mutex instance, TimeSpan wait)
    {
        try
        {
            return instance.WaitOne(wait);
        }
        catch (AbandonedMutexException)
        {
            // The old version exited without letting go. The lock is ours now.
            return true;
        }
    }
}
