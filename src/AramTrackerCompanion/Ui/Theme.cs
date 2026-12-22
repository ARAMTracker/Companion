using System.Runtime.InteropServices;

namespace AramTrackerCompanion.Ui;

// What the window needs before its page has loaded. The page has its own styles (Web/app.css).
internal static class Theme
{
    public static readonly Color Background = Color.FromArgb(9, 9, 11);
    public static readonly Color Muted = Color.FromArgb(161, 161, 170);

    public static Icon AppIcon { get; } = LoadIcon();

    public static void UseDarkTitleBar(IntPtr window)
    {
        var enabled = 1;

        // The caption in the window's own black, on Windows 11. Older Windows ignore it.
        var caption = Background.R | (Background.G << 8) | (Background.B << 16);

        try
        {
            if (DwmSetWindowAttribute(window, 20, ref enabled, sizeof(int)) != 0)
            {
                _ = DwmSetWindowAttribute(window, 19, ref enabled, sizeof(int));
            }

            _ = DwmSetWindowAttribute(window, 35, ref caption, sizeof(int));
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
        }
    }

    private static Icon LoadIcon()
    {
        try
        {
            if (AppInfo.ExePath is { } path && Icon.ExtractAssociatedIcon(path) is { } icon)
            {
                return icon;
            }
        }
        catch (Exception exception) when (exception is IOException or ArgumentException)
        {
        }

        return SystemIcons.Application;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
