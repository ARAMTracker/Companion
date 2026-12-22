using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AramTrackerCompanion.App;

// Where the window goes beside the League client in champion select.
internal static class DockPlacement
{
    // As narrow as the page is made for, and as wide as it gets where there's room. In 96 DPI pixels. The narrowest fits
    // next to a 1280 pixel client in the middle of a 1920 pixel screen.
    public const int Width = 316;
    public const int WidestWidth = 440;

    // The window's own invisible border adds the rest.
    private const int Gap = 2;

    // How much of the client's right edge may be covered when there's no room beside it. That's where the other team
    // would be, and ARAM's champion select doesn't show them.
    private const double Overlap = 0.125;

    // Beside the client with nothing over it: to its right when that side has the room, or its left. With too little on
    // both, over the empty right edge. Null when even that covers too much, such as a client that fills the screen.
    public static Rectangle? Beside(Rectangle client, Rectangle screen, float scale)
    {
        var narrowest = (int)(Width * scale);
        var widest = (int)(WidestWidth * scale);
        var gap = (int)(Gap * scale);
        var right = screen.Right - client.Right - gap;
        var left = client.Left - screen.Left - gap;
        var room = Math.Max(left, right);

        if (client.Width <= 0 || client.Height <= 0)
        {
            return null;
        }

        var top = Math.Max(client.Top, screen.Top);
        var height = Math.Min(client.Bottom, screen.Bottom) - top;

        if (room < narrowest)
        {
            var edge = screen.Right - narrowest;
            return client.Right - edge <= client.Width * Overlap ? new Rectangle(edge, top, narrowest, height) : null;
        }

        var width = Math.Min(room, widest);

        return new Rectangle(right >= left ? client.Right + gap : client.Left - gap - width, top, width, height);
    }
}

// How large a screen draws things: 1 at 96 DPI, 1.5 at 150%. Screens next to each other can differ.
internal static class ScreenScale
{
    public static float Of(Rectangle place)
    {
        var edges = new NativeMethods.Edges { Left = place.Left, Top = place.Top, Right = place.Right, Bottom = place.Bottom };

        return NativeMethods.GetDpiForMonitor(NativeMethods.MonitorFromRect(ref edges, NativeMethods.Nearest), NativeMethods.EffectiveDpi, out var dpi, out _) == 0 && dpi > 0
            ? dpi / 96f
            : 1;
    }

    private static class NativeMethods
    {
        public const uint Nearest = 2;
        public const int EffectiveDpi = 0;

        [StructLayout(LayoutKind.Sequential)]
        public struct Edges
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("user32.dll")]
        public static extern IntPtr MonitorFromRect(ref Edges place, uint flags);

        [DllImport("shcore.dll")]
        public static extern int GetDpiForMonitor(IntPtr monitor, int kind, out uint horizontal, out uint vertical);
    }
}

// Where the League client's window is on the screen. Only its position is read.
internal static class LeagueWindow
{
    private const string ProcessName = "LeagueClientUx";

    public static Rectangle? Find()
    {
        foreach (var process in Process.GetProcessesByName(ProcessName))
        {
            using (process)
            {
                try
                {
                    var window = process.MainWindowHandle;

                    if (window != IntPtr.Zero && NativeMethods.IsWindowVisible(window) && !NativeMethods.IsIconic(window) && NativeMethods.GetWindowRect(window, out var r))
                    {
                        return Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
                    }
                }
                catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
                {
                }
            }
        }

        return null;
    }

    private static class NativeMethods
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct Edges
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetWindowRect(IntPtr window, out Edges edges);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool IsWindowVisible(IntPtr window);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool IsIconic(IntPtr window);
    }
}
