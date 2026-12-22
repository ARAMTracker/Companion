using System.Runtime.InteropServices;

namespace AramTrackerCompanion.App;

// Over the game, the in-game panels can be see-through so the game shows through them: Windows fades the whole window,
// page and all, as a layered window. A window back to solid stops being layered, so one that isn't faded costs nothing.
// The window says when it's being used (the mouse over it, or a skill point to spend) and is solid then.
internal static class SeeThrough
{
    public const int Least = 50;
    public const int Most = 100;

    private const int ExtendedStyle = -20;
    private const long Layered = 0x00080000;
    private const uint ByAlpha = 0x2;

    // Invalidate, erase, frame and all children.
    private const uint RedrawAll = 0x1 | 0x4 | 0x400 | 0x80;

    // A setting as it's kept: tens from Least to Most.
    public static int Clamp(int percent) => Math.Clamp((int)Math.Round(percent / 10.0) * 10, Least, Most);

    public static void Apply(IntPtr window, int percent)
    {
        if (window == IntPtr.Zero)
        {
            return;
        }

        var style = GetWindowLongPtr(window, ExtendedStyle).ToInt64();

        if (percent >= Most)
        {
            if ((style & Layered) != 0)
            {
                SetWindowLongPtr(window, ExtendedStyle, new IntPtr(style & ~Layered));

                // Windows asks for a window that stops being layered to be drawn again, all of it.
                RedrawWindow(window, IntPtr.Zero, IntPtr.Zero, RedrawAll);
            }

            return;
        }

        if ((style & Layered) == 0)
        {
            SetWindowLongPtr(window, ExtendedStyle, new IntPtr(style | Layered));
        }

        SetLayeredWindowAttributes(window, 0, (byte)Math.Round(255 * Clamp(percent) / 100.0), ByAlpha);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RedrawWindow(IntPtr window, IntPtr area, IntPtr region, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetLayeredWindowAttributes(IntPtr window, uint colorKey, byte alpha, uint flags);
}
