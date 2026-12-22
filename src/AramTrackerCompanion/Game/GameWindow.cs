using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace AramTrackerCompanion.Game;

// The game's own window (League of Legends.exe, not the client): where its picture is on the screen, without the frame.
internal static class GameWindow
{
    private const string ProcessName = "League of Legends";

    public static (IntPtr Handle, Rectangle Bounds)? Find()
    {
        foreach (var process in Process.GetProcessesByName(ProcessName))
        {
            using (process)
            {
                try
                {
                    if (Of(process.MainWindowHandle) is { } place)
                    {
                        return place;
                    }
                }
                catch (Exception exception) when (exception is InvalidOperationException or Win32Exception)
                {
                }
            }
        }

        return null;
    }

    // Where a window's picture is: a window that's minimised, or too small to be a game, has none.
    public static (IntPtr Handle, Rectangle Bounds)? Of(IntPtr window)
    {
        if (window == IntPtr.Zero || NativeMethods.IsIconic(window) || !NativeMethods.GetClientRect(window, out var client) || client.Right <= 200 || client.Bottom <= 200)
        {
            return null;
        }

        var corner = new NativeMethods.Spot();
        NativeMethods.ClientToScreen(window, ref corner);
        return (window, new Rectangle(corner.X, corner.Y, client.Right, client.Bottom));
    }

    public static IntPtr InFront => NativeMethods.GetForegroundWindow();

    // Gives the keys back to the game.
    public static void Focus(IntPtr window) => NativeMethods.SetForegroundWindow(window);

    private static class NativeMethods
    {
        [StructLayout(LayoutKind.Sequential)]
        public struct Spot
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct Edges
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetForegroundWindow(IntPtr window);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool IsIconic(IntPtr window);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetClientRect(IntPtr window, out Edges edges);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool ClientToScreen(IntPtr window, ref Spot spot);
    }
}
