using System.ComponentModel;
using System.Runtime.InteropServices;
using AramTrackerCompanion.Ui;
using Microsoft.Web.WebView2.Core;

namespace AramTrackerCompanion.App;

// One in-game panel split out of the column, in a window of its own over the game: where the player dragged it, by its
// header, as wide as they made it, by its sides, and as tall as what's in it, which the page says. It comes over the
// game and goes away again with the rest, and isn't in the taskbar or Alt+Tab. Its page is the window's own, in panel
// mode (index.html?panel=key).
//
// Like the main window, it keeps its frame, so Windows gives it its shadow, its corners and edges to size it by, but
// the page starts at its very top. Only its sides size it: its height is the panel's.
internal sealed class PanelWindow : Form
{
    // Taller than this, what's in it scrolls: a share of the game's picture.
    private const double Tallest = 0.86;

    private readonly WebPage _page;
    private int _contentHeight;
    private bool _sizing;
    private int _fade = SeeThrough.Most;
    private bool _solid;

    public PanelWindow(string key, Uri website)
    {
        Key = key;
        _page = new WebPage($"index.html?panel={Uri.EscapeDataString(key)}", website);
        _page.CommandReceived += command =>
        {
            if (command.Name == "size")
            {
                Fit(command.Length("height"));
                return;
            }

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
        FormBorderStyle = FormBorderStyle.SizableToolWindow;
        ControlBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.Manual;
        Controls.Add(_page.View);

        HandleCreated += (_, _) =>
        {
            Theme.UseDarkTitleBar(Handle);

            // Asks Windows to work out the frame again, now without the title bar (see WndProc).
            NativeMethods.SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, NativeMethods.NoMove | NativeMethods.NoSize | NativeMethods.NoActivate | NativeMethods.NoZOrder | NativeMethods.FrameChanged);
        };
        Load += async (_, _) =>
        {
            FitTo(DeviceDpi);
            Failed = !await _page.OpenAsync();
        };
        DpiChanged += (_, e) => FitTo(e.DeviceDpiNew);
        ResizeBegin += (_, _) => _sizing = true;
        ResizeEnd += (_, _) =>
        {
            // Made wider or narrower, what's in it may be taller or shorter now.
            _sizing = false;
            Fit();
            Placed?.Invoke(this);
        };
    }

    public event Action<AppCommand>? CommandReceived;

    // The player moved it or made it wider or narrower.
    public event Action<PanelWindow>? Placed;

    public string Key { get; }

    public bool Failed { get; private set; }

    // The most it may grow to, from the game's picture it's over.
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public int MostHeight { get; set; } = int.MaxValue;

    // How see-through it is, in percent (SeeThrough), solid while it's being used.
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

    protected override bool ShowWithoutActivation => true;

    private void FadeNow()
    {
        if (IsHandleCreated)
        {
            SeeThrough.Apply(Handle, _solid ? SeeThrough.Most : _fade);
        }
    }

    public void Post(string json) => _page.Post(json);

    // Over the game at this place, on top of it, without taking its keys.
    public void ShowAt(Rectangle place)
    {
        Bounds = place;
        Fit();

        // The page is told it's seen again, and so wakes up.
        _page.View.Visible = true;

        if (!Visible)
        {
            Show();
        }

        NativeMethods.SetWindowPos(Handle, NativeMethods.OnTopOfAll, 0, 0, 0, 0, NativeMethods.NoMove | NativeMethods.NoSize | NativeMethods.NoActivate);
        FadeNow();
        Rest(false);
    }

    // The page is told it's out of sight too, which a hidden window alone doesn't do, so it can rest.
    public void PutAway()
    {
        _solid = false;
        _page.View.Visible = false;
        Hide();
        Rest(true);
    }

    // How tall it may be over a game this tall.
    public static int MostHeightOver(Rectangle game) => Math.Max(120, (int)(game.Height * Tallest));

    protected override void WndProc(ref Message m)
    {
        // The page starts at the window's very top: the frame keeps its sides and bottom, which size it, but no title bar.
        if (m.Msg == NativeMethods.CalculateClientSize && m.WParam != IntPtr.Zero)
        {
            var top = Marshal.ReadInt32(m.LParam, 4);
            base.WndProc(ref m);
            Marshal.WriteInt32(m.LParam, 4, top);
            m.Result = IntPtr.Zero;
            return;
        }

        // Only its sides size it, its height being what's in it: left of the page sizes it from the left, right of it
        // from the right, and below it nothing. The page covers the rest, and its header moves it.
        if (m.Msg == NativeMethods.HitTest)
        {
            var at = PointToClient(new Point(unchecked((short)(long)m.LParam), unchecked((short)((long)m.LParam >> 16))));
            m.Result = at.X < 0 ? NativeMethods.HitLeft
                : at.X >= ClientSize.Width ? NativeMethods.HitRight
                : at.Y >= 0 && at.Y < ClientSize.Height ? NativeMethods.HitClient
                : NativeMethods.HitBorder;
            return;
        }

        base.WndProc(ref m);
    }

    // Keeps the page small while it's put away: a game needs the memory more.
    private void Rest(bool resting)
    {
        if (_page.Core is not { } core)
        {
            return;
        }

        try
        {
            core.MemoryUsageTargetLevel = resting ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal;

            if (resting)
            {
                _ = core.TrySuspendAsync();
            }
        }
        catch (Exception exception) when (exception is COMException or InvalidOperationException)
        {
        }
    }

    // As narrow as a panel still reads, and no wider than a couple of them side by side. Its height is what's in it, so
    // as tall as a window can be: a maximum of 0 isn't none to Windows, but none at all.
    private void FitTo(int dpi) => (MinimumSize, MaximumSize) = (new Size(LoosePlacement.Narrowest * dpi / 96, 60), new Size(LoosePlacement.Widest * dpi / 96, SystemInformation.MaxWindowTrackSize.Height));

    // As tall as the page's panel, in its CSS pixels, up to the most it may be. Not while the player is sizing it: after.
    private void Fit(float height)
    {
        if (height > 0)
        {
            _contentHeight = (int)Math.Ceiling(height * DeviceDpi / 96f);
            Fit();
        }
    }

    private void Fit()
    {
        if (_sizing || _contentHeight <= 0)
        {
            return;
        }

        // The frame as it is, without a title bar: setting ClientSize would make room for one.
        var frame = Height - ClientSize.Height;
        var height = Math.Min(_contentHeight + frame, MostHeight);

        if (height != Height)
        {
            Height = height;
        }
    }

    private static class NativeMethods
    {
        public static readonly IntPtr OnTopOfAll = new(-1);
        public const uint NoSize = 0x0001;
        public const uint NoMove = 0x0002;
        public const uint NoZOrder = 0x0004;
        public const uint NoActivate = 0x0010;
        public const uint FrameChanged = 0x0020;
        public const int CalculateClientSize = 0x0083;
        public const int HitTest = 0x0084;
        public const int HitClient = 1;
        public const int HitLeft = 10;
        public const int HitRight = 11;
        public const int HitBorder = 18;

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
    }
}
