using System.ComponentModel;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using AramTrackerCompanion.Ui;
using Microsoft.Web.WebView2.Core;

namespace AramTrackerCompanion.App;

// The app's window: its page, edge to edge, with its own title bar. In champion select the window can sit beside the
// League client as a narrow panel, and goes back after.
internal sealed class AppWindow : Form
{
    // A copied picture is this wide, whatever size the window is.
    private const double PictureWidth = 1600;

    private static readonly Size StartSize = new(1320, 860);

    // How long the browser gets to draw a picture.
    private static readonly TimeSpan PictureTime = TimeSpan.FromSeconds(8);
    private static readonly Size SmallestSize = new(DockPlacement.Width, 520);

    // The minimal app's window: a small one with how the sending goes.
    private static readonly Size CompactStartSize = new(420, 600);
    private static readonly Size CompactSmallestSize = new(360, 460);

    private readonly WebPage _page;

    // While developing: a folder that pictures are saved in, so the clipboard is left alone.
    private readonly string? _pictures = Environment.GetEnvironmentVariable("ARAMTRACKER_COMPANION_PICTURES");

    private FormWindowState _lastState;
    private bool _quiet;
    private (Rectangle Bounds, bool Maximized, bool Visible)? _beforeDock;
    private (NativeMethods.Placement Placement, bool Visible, FormWindowState State)? _beforeOver;
    private int _fade = SeeThrough.Most;
    private bool _solid;

    public AppWindow(string? bounds, Uri website, bool compact = false)
    {
        Compact = compact;

        // Small and nothing more: double-clicking its title bar doesn't make it fill the screen.
        MaximizeBox = !compact;
        _page = new WebPage("index.html", website);
        _page.CommandReceived += command =>
        {
            // The page says it's being used, or not: solid then, see-through otherwise (SeeThrough).
            if (command.Name == "solid")
            {
                _solid = command.Flag("on") ?? false;
                FadeNow();
                return;
            }

            CommandReceived?.Invoke(command);
        };

        Text = AppInfo.Name;
        Icon = Theme.AppIcon;
        BackColor = Theme.Background;
        AutoScaleMode = AutoScaleMode.None;
        StartPosition = FormStartPosition.Manual;
        PlaceWindow(bounds);
        Controls.Add(_page.View);

        HandleCreated += (_, _) =>
        {
            Theme.UseDarkTitleBar(Handle);

            // Asks Windows to work out the frame again, now without the title bar (see WndProc).
            NativeMethods.SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, NativeMethods.NoMove | NativeMethods.NoSize | NativeMethods.NoActivate | NativeMethods.NoZOrder | NativeMethods.FrameChanged);
        };
        Load += async (_, _) => await OpenPageAsync();
        ResizeEnd += (_, _) =>
        {
            RememberBounds();

            if (IsOver)
            {
                OverMoved?.Invoke(Bounds);
            }
        };
        FormClosing += (_, _) => RememberBounds();
        Resize += (_, _) => OnStateChanged();
        DpiChanged += (_, e) => FitTo(e.DeviceDpiNew);
    }

    public event Action<AppCommand>? CommandReceived;

    // Where the window is now, and whether it's the small one of the minimal app: each has its own place.
    public event Action<string, bool>? BoundsChanged;

    public event Action? LayoutChanged;

    // The player moved or sized the window while it was over the game.
    public event Action<Rectangle>? OverMoved;

    public bool Failed { get; private set; }

    public bool IsDocked => _beforeDock is not null;

    public bool IsOver => _beforeOver is not null;

    // The minimal app's small window, rather than the full app's.
    public bool Compact { get; private set; }

    private Size Smallest => Compact ? CompactSmallestSize : SmallestSize;

    // How see-through it is over the game, in percent (SeeThrough): only over the game, and solid while it's being used.
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int Fade
    {
        get => _fade;
        set
        {
            _fade = SeeThrough.Clamp(value);
            FadeNow();
        }
    }

    private void FadeNow()
    {
        if (IsHandleCreated)
        {
            SeeThrough.Apply(Handle, IsOver && !_solid ? _fade : SeeThrough.Most);
        }
    }

    protected override bool ShowWithoutActivation => _quiet;

    // WebView2 needs Microsoft's Edge WebView2 Runtime. Windows 11 has it, and Windows 10 gets it with Edge.
    public static bool IsAvailable()
    {
        try
        {
            var version = CoreWebView2Environment.GetAvailableBrowserVersionString();
            Log.Info("WebView2 found", ("version", version));
            return !string.IsNullOrEmpty(version);
        }
        catch (Exception exception) when (exception is WebView2RuntimeNotFoundException or DllNotFoundException or BadImageFormatException or COMException)
        {
            Log.Warn("WebView2 is not available, so there is no window", ("reason", exception.GetType().Name));
            return false;
        }
    }

    public void Post(string json) => _page.Post(json);

    // Brings the window up without taking focus from the League client.
    public void ShowQuietly()
    {
        if (!Visible)
        {
            _quiet = true;
            Show();
            _quiet = false;
        }

        if (WindowState == FormWindowState.Minimized)
        {
            NativeMethods.ShowWindow(Handle, NativeMethods.ShowNoActivate);
        }

        NativeMethods.SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, NativeMethods.NoMove | NativeMethods.NoSize | NativeMethods.NoActivate);
    }

    // Sits beside the League client as a narrow panel until Undock, when there's room for it. Remembers where the
    // window was, and whether it was open at all.
    public bool DockBeside(Rectangle client)
    {
        if (DockPlacement.Beside(client, Screen.FromRectangle(client).WorkingArea, ScreenScale.Of(client)) is not { } place)
        {
            return false;
        }

        _beforeDock ??= (WindowState == FormWindowState.Normal ? Bounds : RestoreBounds, WindowState == FormWindowState.Maximized, Visible && WindowState != FormWindowState.Minimized);

        if (WindowState == FormWindowState.Maximized)
        {
            WindowState = FormWindowState.Normal;
        }

        MoveTo(place);
        ShowQuietly();
        LayoutChanged?.Invoke();
        return true;
    }

    // Back to where it was. Hides it again when champion select was what opened it and the caller wants that.
    public void Undock(bool hideIfItWas)
    {
        if (_beforeDock is not { } before)
        {
            return;
        }

        _beforeDock = null;
        MoveTo(before.Bounds);

        if (before.Maximized)
        {
            WindowState = FormWindowState.Maximized;
        }

        if (hideIfItWas && !before.Visible)
        {
            Hide();
        }

        LayoutChanged?.Invoke();
    }

    // From the full app to the minimal one, or back: the window takes the size and place it had as that one, or the
    // size it starts with. Never docked nor over the game after, as the minimal app is neither.
    public void UseCompact(bool compact, string? bounds)
    {
        if (compact == Compact)
        {
            return;
        }

        LeaveOver();
        Undock(hideIfItWas: false);
        RememberBounds();
        Compact = compact;
        MaximizeBox = !compact;
        WindowState = FormWindowState.Normal;
        FitTo(DeviceDpi);
        PlaceWindow(bounds);
        LayoutChanged?.Invoke();
    }

    // Over the game: on top of it, and without taking its keys, until LeaveOver. Remembers how the window was, maximised
    // or hidden, and puts it back like that. Windows brings a window out of maximised or minimised only by coming to the
    // front, unless it's done with its placement, so that's how.
    public void ShowOver(Rectangle place)
    {
        if (_beforeOver is null)
        {
            var before = NativeMethods.Placement.Of(Handle);
            _beforeOver = (before, Visible, WindowState);

            if (WindowState != FormWindowState.Normal && Visible)
            {
                NativeMethods.Placement.Set(Handle, before with { ShowCommand = NativeMethods.ShowNoActivate, Flags = before.Flags & ~NativeMethods.RestoreToMaximized });
            }
            else if (WindowState != FormWindowState.Normal)
            {
                NativeMethods.Placement.Set(Handle, before with { ShowCommand = NativeMethods.HideIt });
                WindowState = FormWindowState.Normal;
            }
        }

        MoveTo(place);
        ShowQuietly();
        NativeMethods.SetWindowPos(Handle, NativeMethods.OnTopOfAll, 0, 0, 0, 0, NativeMethods.NoMove | NativeMethods.NoSize | NativeMethods.NoActivate);
        FadeNow();
        LayoutChanged?.Invoke();
    }

    public void LeaveOver()
    {
        if (_beforeOver is not { } before)
        {
            return;
        }

        _beforeOver = null;
        _solid = false;
        FadeNow();
        NativeMethods.SetWindowPos(Handle, NativeMethods.NotOnTop, 0, 0, 0, 0, NativeMethods.NoMove | NativeMethods.NoSize | NativeMethods.NoActivate);

        if (before.Visible)
        {
            NativeMethods.Placement.Set(Handle, before.Placement with
            {
                ShowCommand = before.State switch
                {
                    FormWindowState.Maximized => NativeMethods.ShowMaximized,
                    FormWindowState.Minimized => NativeMethods.ShowMinimizedNoActivate,
                    _ => NativeMethods.ShowNoActivate,
                },
            });
        }
        else
        {
            Hide();
            NativeMethods.Placement.Set(Handle, before.Placement with { ShowCommand = NativeMethods.HideIt });
            WindowState = before.State == FormWindowState.Maximized ? FormWindowState.Maximized : FormWindowState.Normal;
        }

        LayoutChanged?.Invoke();
    }

    public void Command(string? action)
    {
        switch (action)
        {
            case "minimize":
                WindowState = FormWindowState.Minimized;
                break;
            case "maximize" when !Compact:
                WindowState = WindowState == FormWindowState.Maximized ? FormWindowState.Normal : FormWindowState.Maximized;
                break;
            case "close":
                Close();
                break;
            case "undock":
                Undock(hideIfItWas: false);
                break;
            case "resizeTop":
                // The page covers the top edge, so it passes the drag on.
                NativeMethods.ReleaseCapture();
                NativeMethods.SendMessage(Handle, NativeMethods.NonClientLeftButtonDown, NativeMethods.HitTop, 0);
                break;
        }
    }

    // A part of the page as a picture on the clipboard, ready to paste in a chat. The browser draws it anew at the
    // picture's own size, so it's as sharp from a small window as from a large one. A browser that doesn't draw, as one
    // that thinks it's out of sight may not, is given a few seconds, and every way it goes is in the log.
    public async Task<bool> CopyPictureAsync(RectangleF part)
    {
        if (_page.Core is not { } core)
        {
            Log.Warn("The picture could not be copied", ("reason", "no page"));
            return false;
        }

        if (part.Width < 1 || part.Height < 1)
        {
            Log.Warn("The picture could not be copied", ("reason", "nothing to picture"), ("width", part.Width), ("height", part.Height));
            return false;
        }

        try
        {
            var clip = new { x = part.X, y = part.Y, width = part.Width, height = part.Height, scale = PictureWidth / part.Width * 96 / DeviceDpi };
            var answer = await core.CallDevToolsProtocolMethodAsync("Page.captureScreenshot", JsonSerializer.Serialize(new { format = "png", clip, captureBeyondViewport = false }))
                .WaitAsync(PictureTime);
            using var document = JsonDocument.Parse(answer);
            using var stream = new MemoryStream(Convert.FromBase64String(document.RootElement.GetProperty("data").GetString() ?? ""));
            using var drawn = new Bitmap(stream);
            using var picture = drawn.Clone(new Rectangle(Point.Empty, drawn.Size), PixelFormat.Format24bppRgb);

            if (_pictures is { Length: > 0 })
            {
                picture.Save(Path.Combine(_pictures, "picture.png"), ImageFormat.Png);
                return true;
            }

            Clipboard.SetImage(picture);
            Log.Info("Picture copied", ("width", picture.Width), ("height", picture.Height));
            return true;
        }
        catch (TimeoutException)
        {
            Log.Warn("The picture could not be copied", ("reason", "the page didn't draw it in time"), ("visible", Visible), ("state", WindowState));
            return false;
        }
        catch (Exception exception) when (exception is ExternalException or ArgumentException or InvalidOperationException or FormatException or KeyNotFoundException or JsonException or ThreadStateException)
        {
            Log.Error("The picture could not be copied", exception);
            return false;
        }
    }

    // The whole page as a JPG in base64, for a problem report.
    public async Task<string?> CaptureAsync()
    {
        if (_page.Core is not { } core)
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("Page.captureScreenshot", """{"format":"jpeg","quality":80}"""));
            return document.RootElement.GetProperty("data").GetString();
        }
        catch (Exception exception) when (exception is ExternalException or ArgumentException or InvalidOperationException or KeyNotFoundException or JsonException)
        {
            Log.Error("The window could not be pictured", exception);
            return null;
        }
    }

    // Keeps the page small while nobody looks at it: a game needs the memory more.
    public void Rest(bool resting)
    {
        if (_page.Core is not { } core)
        {
            return;
        }

        try
        {
            core.MemoryUsageTargetLevel = resting ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal;

            if (resting && !Visible)
            {
                _ = core.TrySuspendAsync();
            }
        }
        catch (Exception exception) when (exception is COMException or InvalidOperationException)
        {
        }
    }

    protected override void WndProc(ref Message m)
    {
        // The window keeps its frame, so it still snaps, casts a shadow and resizes from the sides, but the page starts
        // at its very top: the title bar is the page's own.
        if (m.Msg == NativeMethods.CalculateClientSize && m.WParam != IntPtr.Zero)
        {
            var top = Marshal.ReadInt32(m.LParam, 4);
            base.WndProc(ref m);

            // A maximised window hangs over the screen's edge by its frame.
            var overhang = NativeMethods.IsZoomed(Handle)
                ? NativeMethods.GetSystemMetricsForDpi(NativeMethods.FrameHeight, DeviceDpi) + NativeMethods.GetSystemMetricsForDpi(NativeMethods.PaddedBorder, DeviceDpi)
                : 0;
            Marshal.WriteInt32(m.LParam, 4, top + overhang);
            m.Result = IntPtr.Zero;
            return;
        }

        base.WndProc(ref m);
    }

    private async Task OpenPageAsync()
    {
        FitTo(DeviceDpi);

        if (await _page.OpenAsync())
        {
            return;
        }

        Failed = true;
        Controls.Remove(_page.View);
        Controls.Add(new Label
        {
            Text = "The window couldn't start. Install Microsoft Edge WebView2 Runtime from microsoft.com, then start the companion again. Your games are still sent meanwhile.",
            ForeColor = Theme.Muted,
            Dock = DockStyle.Fill,
            Padding = new Padding(32),
        });
    }

    private void FitTo(int dpi) => MinimumSize = new Size(Smallest.Width * dpi / 96, Smallest.Height * dpi / 96);

    // Moving to a screen with another scaling makes Windows resize the window to match, so the place is set again after.
    private void MoveTo(Rectangle place)
    {
        Bounds = place;

        if (Bounds != place)
        {
            FitTo(DeviceDpi);
            Bounds = place;
        }
    }

    private void OnStateChanged()
    {
        if (WindowState != _lastState)
        {
            _lastState = WindowState;
            LayoutChanged?.Invoke();
        }
    }

    private void RememberBounds()
    {
        // Docked and over the game are visits, not where the window lives.
        if (!IsDocked && !IsOver)
        {
            BoundsChanged?.Invoke(SaveBounds(), Compact);
        }
    }

    private void PlaceWindow(string? bounds)
    {
        var parts = bounds?.Split(',');

        if (parts is { Length: >= 4 }
            && int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var x)
            && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var y)
            && int.TryParse(parts[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out var width)
            && int.TryParse(parts[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out var height))
        {
            var saved = new Rectangle(x, y, Math.Max(width, Smallest.Width), Math.Max(height, Smallest.Height));

            // Only where a screen still is, so an unplugged monitor doesn't hide the window.
            if (Screen.AllScreens.Any(s => s.WorkingArea.IntersectsWith(new Rectangle(saved.X + 40, saved.Y + 10, 120, 40))))
            {
                Bounds = saved;
                WindowState = parts.Length > 4 && parts[4] == "max" && !Compact ? FormWindowState.Maximized : FormWindowState.Normal;
                return;
            }
        }

        var screen = Screen.FromPoint(Cursor.Position).WorkingArea;
        var scale = ScreenScale.Of(screen);
        var start = Compact ? CompactStartSize : StartSize;
        var size = new Size(Math.Min((int)(start.Width * scale), screen.Width - 40), Math.Min((int)(start.Height * scale), screen.Height - 40));
        Bounds = new Rectangle(screen.X + ((screen.Width - size.Width) / 2), screen.Y + ((screen.Height - size.Height) / 2), size.Width, size.Height);
    }

    private string SaveBounds()
    {
        var rectangle = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
        return string.Create(CultureInfo.InvariantCulture, $"{rectangle.X},{rectangle.Y},{rectangle.Width},{rectangle.Height}{(WindowState == FormWindowState.Maximized ? ",max" : "")}");
    }

    private static class NativeMethods
    {
        public const int HideIt = 0;
        public const int ShowMaximized = 3;
        public const int ShowNoActivate = 4;
        public const int ShowMinimizedNoActivate = 7;
        public const int RestoreToMaximized = 0x2;
        public static readonly IntPtr OnTopOfAll = new(-1);
        public static readonly IntPtr NotOnTop = new(-2);
        public const uint NoSize = 0x0001;
        public const uint NoMove = 0x0002;
        public const uint NoZOrder = 0x0004;
        public const uint NoActivate = 0x0010;
        public const uint FrameChanged = 0x0020;
        public const int CalculateClientSize = 0x0083;
        public const int NonClientLeftButtonDown = 0x00A1;
        public const int HitTop = 12;
        public const int FrameHeight = 33;
        public const int PaddedBorder = 92;

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool ShowWindow(IntPtr window, int command);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetWindowPlacement(IntPtr window, ref Placement placement);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetWindowPlacement(IntPtr window, ref Placement placement);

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

        // Where a window is and how it's shown: maximised, minimised or neither, and where it goes when it's neither.
        [StructLayout(LayoutKind.Sequential)]
        public struct Placement
        {
            public int Length;
            public int Flags;
            public int ShowCommand;
            public Spot Least;
            public Spot Most;
            public Edges Normal;

            public static Placement Of(IntPtr window)
            {
                var placement = new Placement { Length = Marshal.SizeOf<Placement>() };
                GetWindowPlacement(window, ref placement);
                return placement;
            }

            public static void Set(IntPtr window, Placement placement)
            {
                placement.Length = Marshal.SizeOf<Placement>();
                SetWindowPlacement(window, ref placement);
            }
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool IsZoomed(IntPtr window);

        [DllImport("user32.dll")]
        public static extern int GetSystemMetricsForDpi(int index, int dpi);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr window, int message, nint wParam, nint lParam);
    }
}
