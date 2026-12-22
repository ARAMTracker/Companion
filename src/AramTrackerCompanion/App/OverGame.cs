using System.Globalization;
using System.Runtime.InteropServices;

namespace AramTrackerCompanion.App;

// Keys written the way the window shows them, such as "Ctrl+Shift+Space": Ctrl or Alt, maybe Shift, and one key. Shift
// alone isn't enough, as Shift and a letter is a capital in the game's chat.
internal static class OverKeys
{
    public const string Usual = "Ctrl+Shift+Space";

    private const uint Alt = 0x1;
    private const uint Ctrl = 0x2;
    private const uint Shift = 0x4;

    private static readonly Dictionary<string, uint> Named = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Space"] = 0x20,
        ["Tab"] = 0x09,
        ["PageUp"] = 0x21,
        ["PageDown"] = 0x22,
        ["End"] = 0x23,
        ["Home"] = 0x24,
        ["Insert"] = 0x2D,
        ["Delete"] = 0x2E,
        ["`"] = 0xC0,
    };

    // The modifiers and key as Windows takes them, or null when it isn't keys the app takes.
    public static (uint Modifiers, uint Key)? Parse(string? text)
    {
        var parts = (text ?? "").Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

        if (parts.Length is < 2 or > 4)
        {
            return null;
        }

        uint modifiers = 0;

        foreach (var part in parts[..^1])
        {
            var modifier = part.ToUpperInvariant() switch
            {
                "CTRL" => Ctrl,
                "ALT" => Alt,
                "SHIFT" => Shift,
                _ => 0u,
            };

            if (modifier == 0 || (modifiers & modifier) != 0)
            {
                return null;
            }

            modifiers |= modifier;
        }

        return (modifiers & (Ctrl | Alt)) != 0 && Key(parts[^1]) is { } key ? (modifiers, key) : null;
    }

    // The same keys, always written one way: Ctrl, Alt, Shift, then the key.
    public static string? Normal(string? text)
    {
        if (Parse(text) is not var (modifiers, _))
        {
            return null;
        }

        var key = text!.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)[^1];
        var name = Named.Keys.FirstOrDefault(k => string.Equals(k, key, StringComparison.OrdinalIgnoreCase))
            ?? (key.StartsWith("Num", StringComparison.OrdinalIgnoreCase) ? $"Num{key[3..]}" : key.ToUpperInvariant());

        return string.Join('+', new[] { (modifiers & Ctrl) != 0 ? "Ctrl" : null, (modifiers & Alt) != 0 ? "Alt" : null, (modifiers & Shift) != 0 ? "Shift" : null, name }.OfType<string>());
    }

    private static uint? Key(string key)
    {
        if (Named.TryGetValue(key, out var named))
        {
            return named;
        }

        if (key.Length == 1 && char.IsAsciiLetterOrDigit(key[0]))
        {
            return char.ToUpperInvariant(key[0]);
        }

        if (key.Length > 1 && key[0] is 'F' or 'f' && int.TryParse(key[1..], NumberStyles.None, CultureInfo.InvariantCulture, out var f) && f is >= 1 and <= 24)
        {
            return (uint)(0x70 + f - 1);
        }

        return key.StartsWith("Num", StringComparison.OrdinalIgnoreCase) && key.Length == 4 && char.IsAsciiDigit(key[3]) ? (uint)(0x60 + key[3] - '0') : null;
    }
}

// Keys that work wherever the player is, the game included. Windows gives keys to one app at a time, so the app only
// holds them while a game is played, and they do what they always did the rest of the time. A game in front can tell
// Windows not to pass such keys on, so while one is, the keys are also looked at a few times a second: whichever way a
// press comes, it counts once.
internal sealed class HotKey : NativeWindow, IDisposable
{
    private const int Pressed = 0x0312;
    private const int Id = 0x0A7A;
    private const uint NoRepeat = 0x4000;

    // One press, heard both ways, is one press.
    private static readonly TimeSpan Once = TimeSpan.FromMilliseconds(500);

    private readonly Func<bool> _look;
    private readonly System.Windows.Forms.Timer _watch = new() { Interval = 60 };
    private (uint Modifiers, uint Key)? _keys;
    private bool _down;
    private DateTimeOffset _last;

    // Look says when to look at the keys as well: while the game is the window in front.
    public HotKey(Func<bool>? look = null)
    {
        _look = look ?? (() => false);
        _watch.Tick += (_, _) => Watch();

        // A window only for messages: it's never shown.
        CreateHandle(new CreateParams { Parent = new IntPtr(-3) });
    }

    // How it was heard: "windows" or "looked".
    public event Action<string>? WasPressed;

    // The keys held now, or null.
    public string? Held { get; private set; }

    // Holds these keys and lets go of any others. False when they aren't keys the app takes, or another app has them.
    public bool Hold(string keys)
    {
        if (Held == keys)
        {
            return true;
        }

        Release();

        if (OverKeys.Parse(keys) is not var (modifiers, key) || !NativeMethods.RegisterHotKey(Handle, Id, modifiers | NoRepeat, key))
        {
            return false;
        }

        Held = keys;
        _keys = (modifiers, key);
        _down = true;
        _watch.Start();
        return true;
    }

    public void Release()
    {
        _watch.Stop();
        _keys = null;

        if (Held is not null)
        {
            NativeMethods.UnregisterHotKey(Handle, Id);
            Held = null;
        }
    }

    // Whether these keys are free to hold: held and let go again, unless they're held already.
    public bool CanHold(string keys)
    {
        if (Held == keys)
        {
            return true;
        }

        var before = Held;

        if (!Hold(keys))
        {
            if (before is not null)
            {
                Hold(before);
            }

            return false;
        }

        Release();

        if (before is not null)
        {
            Hold(before);
        }

        return true;
    }

    public void Dispose()
    {
        Release();
        _watch.Dispose();
        DestroyHandle();
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == Pressed && m.WParam == Id)
        {
            Heard("windows");
        }

        base.WndProc(ref m);
    }

    // The keys as they are now: all of them down, and no other of Ctrl, Alt and Shift.
    private bool AllDown()
    {
        if (_keys is not var (modifiers, key))
        {
            return false;
        }

        static bool Down(int key) => (NativeMethods.GetAsyncKeyState(key) & 0x8000) != 0;

        return Down((int)key)
            && Down(0x11) == ((modifiers & 0x2) != 0)
            && Down(0x12) == ((modifiers & 0x1) != 0)
            && Down(0x10) == ((modifiers & 0x4) != 0);
    }

    private void Watch()
    {
        var down = AllDown();
        var pressed = down && !_down;
        _down = down;

        if (pressed && _look())
        {
            Heard("looked");
        }
    }

    private void Heard(string how)
    {
        var now = DateTimeOffset.UtcNow;

        if (now - _last < Once)
        {
            return;
        }

        _last = now;
        WasPressed?.Invoke(how);
    }

    private static class NativeMethods
    {
        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int key);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool UnregisterHotKey(IntPtr window, int id);
    }
}

// Where the window goes over the game: a narrow panel on the right, between the score at the top and the minimap at the
// bottom, unless the player moved it. Then where they put it, as shares of the game's picture, so it stays put when the
// game's size changes.
internal static class OverPlacement
{
    // In 96 DPI pixels: a little wider than the window's narrowest.
    private const int Width = 340;
    private const int Margin = 14;
    private const double Top = 0.09;
    private const double Bottom = 0.70;

    public static Rectangle On(Rectangle game, float scale, string? saved = null, Size? smallest = null)
    {
        var least = smallest ?? Size.Empty;

        if (Shares(saved) is var (x, y, w, h))
        {
            var width = Math.Max(least.Width, (int)Math.Round(game.Width * w));
            var height = Math.Max(least.Height, (int)Math.Round(game.Height * h));
            var left = Math.Clamp(game.Left + (int)Math.Round(game.Width * x), game.Left, Math.Max(game.Left, game.Right - width));
            var top = Math.Clamp(game.Top + (int)Math.Round(game.Height * y), game.Top, Math.Max(game.Top, game.Bottom - height));
            return new Rectangle(left, top, width, height);
        }

        var wide = Math.Max(least.Width, Math.Min((int)(Width * scale), game.Width / 3));
        var margin = (int)(Margin * scale);
        var high = Math.Max((int)(game.Height * (Bottom - Top)), Math.Min(least.Height, game.Height - (margin * 2)));
        var from = Math.Min(game.Top + (int)(game.Height * Top), game.Bottom - high);

        return new Rectangle(game.Right - wide - margin, Math.Max(game.Top, from), wide, high);
    }

    // Where the player put it, to keep: shares of the game's picture.
    public static string Save(Rectangle place, Rectangle game) => game.Width <= 0 || game.Height <= 0
        ? ""
        : string.Create(CultureInfo.InvariantCulture, $"{(double)(place.Left - game.Left) / game.Width:0.####},{(double)(place.Top - game.Top) / game.Height:0.####},{(double)place.Width / game.Width:0.####},{(double)place.Height / game.Height:0.####}");

    private static (double X, double Y, double W, double H)? Shares(string? saved)
    {
        var parts = saved?.Split(',');
        var values = new double[4];

        if (parts is not { Length: 4 })
        {
            return null;
        }

        for (var i = 0; i < 4; i++)
        {
            if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]) || values[i] is < -0.5 or > 1.5)
            {
                return null;
            }
        }

        return values[2] is > 0.05 and <= 1 && values[3] is > 0.1 and <= 1 ? (values[0], values[1], values[2], values[3]) : null;
    }
}

// Where a panel split out of the column goes over the game: where the player put it and as wide as they made it, kept
// as shares of the game's picture ("x,y,width"), so it stays put and in proportion when the game's size changes. A new
// one goes where it's asked for: beside the column, by the panel it was, as wide as the column's panels. Always whole
// on the game's picture.
internal static class LoosePlacement
{
    // In 96 DPI pixels: the column's width less its margins, and the narrowest and widest the player can make it.
    public const int Width = 324;
    public const int Narrowest = 240;
    public const int Widest = 680;

    public static Rectangle On(Rectangle game, float scale, string? saved, Point fallback, int height)
    {
        var place = Shares(saved);
        var width = place?.Width is > 0 and var share
            ? Math.Clamp((int)Math.Round(game.Width * share), (int)(Narrowest * scale), (int)(Widest * scale))
            : (int)(Width * scale);
        width = Math.Min(width, game.Width);
        height = Math.Clamp(height, 1, game.Height);
        var (x, y) = place is { } corner
            ? (game.Left + (int)Math.Round(game.Width * corner.Left), game.Top + (int)Math.Round(game.Height * corner.Top))
            : (fallback.X, fallback.Y);

        return new Rectangle(Math.Clamp(x, game.Left, game.Right - width), Math.Clamp(y, game.Top, game.Bottom - height), width, height);
    }

    // Beside the column, on its left, at the height the panel was in it. Without the column, at the game's left.
    public static Point Beside(Rectangle game, float scale, Rectangle? column, int top)
    {
        var width = (int)(Width * scale);
        var gap = (int)(10 * scale);

        return column is { } over
            ? new Point(over.Left - width - gap, over.Top + top)
            : new Point(game.Left + (int)(game.Width * 0.02), game.Top + (int)(game.Height * 0.12) + top);
    }

    public static string Save(Rectangle place, Rectangle game) => game.Width <= 0 || game.Height <= 0
        ? ""
        : string.Create(CultureInfo.InvariantCulture, $"{(double)(place.X - game.Left) / game.Width:0.####},{(double)(place.Y - game.Top) / game.Height:0.####},{(double)place.Width / game.Width:0.####}");

    // Out of the way of the windows already there: below the one it would cover, or when there's no room below, in a
    // new column on their left. Still whole on the game's picture.
    public static Rectangle Clear(Rectangle place, IReadOnlyList<Rectangle> others, Rectangle game, int gap)
    {
        for (var tries = 0; tries < 12 && others.FirstOrDefault(other => other.IntersectsWith(place)) is { Width: > 0 } covered; tries++)
        {
            place.Y = covered.Bottom + gap;

            if (place.Bottom > game.Bottom)
            {
                place.X = Math.Max(game.Left, covered.Left - place.Width - gap);
                place.Y = game.Top + (int)(game.Height * 0.12);
            }
        }

        return place;
    }

    // "x,y" from before a split panel could be made wider, or "x,y,width". Width is 0 when it wasn't kept.
    private static (double Left, double Top, double Width)? Shares(string? saved)
    {
        var parts = saved?.Split(',');
        var values = new double[3];

        if (parts is not { Length: 2 or 3 })
        {
            return null;
        }

        for (var i = 0; i < parts.Length; i++)
        {
            if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out values[i]))
            {
                return null;
            }
        }

        return values[0] is >= -0.5 and <= 1.5 && values[1] is >= -0.5 and <= 1.5 && values[2] is >= 0 and <= 1 ? (values[0], values[1], values[2]) : null;
    }
}
