using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using CubeRadar.Core.Radar;
using CubeRadar.Core.Update;

namespace CubeRadar.Cli;

/// <summary>
/// Small always-on-top mini radar over the game: north up, we in the middle, live cubes with distance and height, our
/// recent trail. It never takes focus and can be dragged with the mouse whenever it is visible (position saved on
/// release); the mouse wheel zooms. Like other game overlays it hides while AION 2 is not the foreground window and,
/// optionally, while the mouse cursor is visible (menus / UI mode: in the world the game hides the cursor), also when
/// the cursor is over it, so it never covers a menu. A cursor that comes out while Alt is held (AION 2 shows it then)
/// does not count as a menu as long as Alt stays down; this needs admin rights, see <see cref="Elevation"/>. While the
/// settings window is open it stays visible, so it can be moved and zoomed then. Only Windows window/cursor/key state is
/// read, nothing from the game itself.
/// Ctrl+Shift+F10 switches it off/on, Ctrl+Shift+F11 opens/closes the settings, Ctrl+Shift+F12 cycles the range.
/// Nothing can draw over exclusive fullscreen.
/// </summary>
internal sealed class OverlayWindow : Form
{
    private const int WsExLayered = 0x80000, WsExToolWindow = 0x80, WsExNoActivate = 0x08000000, WsExTopmost = 0x8;
    private const int WmNcHitTest = 0x84, WmMouseActivate = 0x21, WmExitSizeMove = 0x232, HtCaption = 2, MaNoActivate = 3;
    private const int CursorShowing = 0x1, VkMenu = 0x12;
    private const byte AcSrcAlpha = 0x1;
    private const int UlwAlpha = 0x2;
    private static readonly IntPtr HwndTopmost = new(-1);
    public static readonly int[] Ranges = [60, 120, 250];

    private readonly Func<RadarSnapshot> _snapshot;
    private readonly RadarSettings _settings;
    private readonly OverlayActions _actions;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 150 };
    private SettingsForm? _settingsForm;
    private RadarSnapshot? _last;
    private int _ticks;
    private bool _moving;
    private int[] _gamePids = [];
    private long _gamePidsAt = -10_000;
    private long _cursorShownSince = -1;
    private bool _cursorByAlt;
    private NotifyIcon? _tray;
    private ToolStripMenuItem? _updateItem;
    private readonly List<(ToolStripMenuItem Item, string Mode)> _modeItems = [];
    private readonly MinimapHeading _heading;
    private readonly ArrowWindow _arrow;
    /// <summary>Where each cube was drawn in the last frame (unscaled overlay units), topmost last: a click hides it.</summary>
    private List<(RectangleF Box, uint Id)> _cubeHits = [];

    /// <summary>Display modes as stored in <see cref="RadarSettings.OverlayMode"/>, with their German names.</summary>
    public static readonly (string Value, string Text)[] Modes =
        [("radar", "Mini-Radar"), ("arrow", "Pfeil über dem Charakter"), ("both", "Radar und Pfeil")];

    public OverlayWindow(Func<RadarSnapshot> snapshot, RadarSettings settings, OverlayActions actions)
    {
        _snapshot = snapshot;
        _settings = settings;
        _actions = actions;
        _heading = new MinimapHeading(settings);
        _arrow = new ArrowWindow(settings, _heading, () => _last);
        _ = _arrow.Handle;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Palette.Background;
        DoubleBuffered = true;
        Text = "Cube Radar Overlay";
        ApplySettings();
        var p = new Point(settings.OverlayX ?? 0, settings.OverlayY ?? 0);
        Location = settings.OverlayX is not null && OnSomeScreen(p) ? p : DefaultLocation();
        _timer.Tick += (_, _) => Tick();
        _timer.Start();
    }

    /// <summary>Runs the overlay on its own UI thread; returns once the window exists.</summary>
    public static OverlayWindow Start(Func<RadarSnapshot> snapshot, RadarSettings settings, OverlayActions actions)
    {
        OverlayWindow? window = null;
        using var ready = new ManualResetEventSlim();
        var thread = new Thread(() =>
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            window = new OverlayWindow(snapshot, settings, actions);
            _ = window.Handle; // the handle must exist for calls from other threads, also while hidden
            ready.Set();
            Application.Run(new ApplicationContext());
        }) { IsBackground = true, Name = "overlay" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        ready.Wait();
        return window!;
    }

    protected override bool ShowWithoutActivation => true;

    protected override CreateParams CreateParams
    {
        get
        {
            var cp = base.CreateParams;
            cp.ExStyle |= WsExLayered | WsExToolWindow | WsExNoActivate | WsExTopmost;
            return cp;
        }
    }

    protected override void WndProc(ref Message m)
    {
        switch (m.Msg)
        {
            case WmNcHitTest:
                var screen = new Point(unchecked((short)(long)m.LParam), unchecked((short)((long)m.LParam >> 16)));
                var client = PointToClient(screen);
                if (OverlayRenderer.GearRect(RenderScale).Contains(client) || CubeAt(client) is not null)
                {
                    m.Result = 1; // HTCLIENT: the gear button and the cubes get the click
                    return;
                }
                m.Result = HtCaption; // everything else is a drag handle; Windows moves it
                _moving = (MouseButtons & MouseButtons.Left) != 0;
                return;
            case WmMouseActivate:
                m.Result = MaNoActivate; // clicking it never takes the focus from the game
                return;
            case WmExitSizeMove:
                _moving = false;
                _settings.OverlayX = Left;
                _settings.OverlayY = Top;
                _settings.Save();
                break;
        }
        base.WndProc(ref m);
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        if (e.Button == MouseButtons.Left && OverlayRenderer.GearRect(RenderScale).Contains(e.Location)) OpenSettings();
        else if (e.Button == MouseButtons.Left && CubeAt(e.Location) is { } id && _actions.Cubes?.Hide(id) == true) RefreshNow();
        base.OnMouseClick(e);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        Cursor = CubeAt(e.Location) is not null ? Cursors.Hand : Cursors.Default; // a cube can be clicked away
        base.OnMouseMove(e);
    }

    /// <summary>The cube drawn under a client point, if any (the one on top).</summary>
    private uint? CubeAt(Point client)
    {
        var p = new PointF(client.X / RenderScale, client.Y / RenderScale);
        for (var i = _cubeHits.Count - 1; i >= 0; i--)
            if (_cubeHits[i].Box.Contains(p)) return _cubeHits[i].Id;
        return null;
    }

    /// <summary>Strg+Umschalt+Entf (or the tray): hides the cube the arrow points to.</summary>
    public void HideTarget() => Ui(() =>
    {
        _actions.Cubes?.HideTarget();
        RefreshNow();
    });

    /// <summary>New snapshot at once (after hiding a cube), not only at the next tick.</summary>
    private void RefreshNow()
    {
        if (!Visible && !_arrow.Visible) return;
        _last = _snapshot();
        if (Visible) Redraw();
    }

    /// <summary>Overlay scale: screen DPI times the user's size setting.</summary>
    private float RenderScale => DeviceDpi / 96f * Math.Clamp(_settings.OverlayScalePct, 50, 200) / 100f;

    /// <summary>Re-reads size and opacity (called after every change in the settings window).</summary>
    public void ApplySettings()
    {
        Size = OverlayRenderer.Measure(RenderScale, _settings.ShowEnemies);
        foreach (var (item, mode) in _modeItems) item.Checked = mode == _settings.OverlayMode;
        if (IsHandleCreated) UpdateVisibility(); // not from the constructor: the window is not placed yet
        if (_arrow.Visible) _arrow.ApplySettings();
        Redraw();
    }

    /// <summary>Radar, arrow or both (tray menu and settings).</summary>
    public void SetMode(string mode) => Ui(() =>
    {
        _settings.OverlayMode = mode;
        _settings.Save();
        ApplySettings();
    });

    /// <summary>
    /// Paints the overlay into a bitmap and hands it to Windows with per-pixel alpha (UpdateLayeredWindow), so the radar
    /// and the enemy list below it each get their own opacity. A window updated this way does not use WM_PAINT.
    /// </summary>
    private void Redraw()
    {
        var size = ClientSize;
        if (!IsHandleCreated || size.Width <= 0 || size.Height <= 0) return;
        using var frame = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
        var hits = new List<(RectangleF Box, uint Id)>();
        using (var g = Graphics.FromImage(frame))
            OverlayRenderer.Render(g, size, _last, RenderScale, _settings.OverlayRangeM, _settings.ShowEnemies, hits);
        _cubeHits = hits;
        OverlayRenderer.ApplyOpacity(frame, RenderScale, Math.Clamp(_settings.OverlayOpacityPct, 40, 100),
            Math.Clamp(_settings.OverlayListOpacityPct ?? _settings.OverlayOpacityPct, 40, 100));
        var bitmap = frame.GetHbitmap(Color.FromArgb(0)); // premultiplied alpha, as UpdateLayeredWindow needs it
        var dc = CreateCompatibleDC(IntPtr.Zero);
        var old = SelectObject(dc, bitmap);
        try
        {
            var source = Point.Empty;
            var blend = new BlendFunction { SourceConstantAlpha = 255, AlphaFormat = AcSrcAlpha };
            UpdateLayeredWindow(Handle, IntPtr.Zero, IntPtr.Zero, ref size, dc, ref source, 0, ref blend, UlwAlpha);
        }
        finally
        {
            SelectObject(dc, old);
            DeleteDC(dc);
            DeleteObject(bitmap);
        }
    }

    public void OpenSettings() => Ui(() =>
    {
        if (_settingsForm is { IsDisposed: false })
        {
            _settingsForm.Activate();
            return;
        }
        _settingsForm = new SettingsForm(_settings, _actions, ApplySettings, ResetPosition, ConfirmUpdate, _heading, _arrow.ResetPosition);
        _settingsForm.FormClosed += (_, _) => UpdateVisibility(); // the arrow stops being draggable at once
        _settingsForm.Show();
        UpdateVisibility();
    });

    /// <summary>Ctrl+Shift+F11: settings open (overlay visible to move and zoom it) or closed again.</summary>
    public void ToggleSettings() => Ui(() =>
    {
        if (SettingsOpen) _settingsForm!.Close();
        else OpenSettings();
    });

    private bool SettingsOpen => _settingsForm is { IsDisposed: false, Visible: true };

    private void ResetPosition()
    {
        Location = DefaultLocation();
        _settings.OverlayX = _settings.OverlayY = null;
        _settings.Save();
    }

    private Point DefaultLocation()
    {
        var screen = Screen.PrimaryScreen!.WorkingArea;
        return new Point(screen.Right - Width - (int)(24 * RenderScale), screen.Top + (int)(300 * RenderScale));
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        var i = Math.Max(0, Array.IndexOf(Ranges, _settings.OverlayRangeM));
        i = Math.Clamp(i + (e.Delta > 0 ? -1 : 1), 0, Ranges.Length - 1); // wheel up = zoom in
        _settings.OverlayRangeM = Ranges[i];
        _settings.Save();
        Redraw();
    }

    /// <summary>Ctrl+Shift+F10: the user's on/off switch (auto-hiding works on top of it).</summary>
    public void ToggleVisible() => Ui(() =>
    {
        _settings.OverlayVisible = !_settings.OverlayVisible;
        _settings.Save();
        UpdateVisibility();
    });

    public void CycleRange() => Ui(() =>
    {
        var i = Array.IndexOf(Ranges, _settings.OverlayRangeM);
        _settings.OverlayRangeM = Ranges[(i + 1) % Ranges.Length];
        _settings.Save();
        Redraw();
    });

    public void Shutdown() => Ui(() =>
    {
        if (_tray is not null)
        {
            _tray.Visible = false; // otherwise a dead icon stays in the tray until the mouse passes over it
            _tray.Dispose();
        }
        _heading.Dispose();
        _arrow.Close();
        Close();
        Application.ExitThread();
    });

    /// <summary>Tray icon with a menu: overlay on/off, range, web view, quit; and an update entry once one is found.</summary>
    public void ShowTray() => Ui(() =>
    {
        var menu = new ContextMenuStrip();
        _updateItem = new ToolStripMenuItem { Visible = false, Font = new Font(menu.Font, FontStyle.Bold) };
        _updateItem.Click += (_, _) => ConfirmUpdate();
        menu.Items.Add(_updateItem);
        menu.Items.Add("Einstellungen … (Strg+Umschalt+F11)", null, (_, _) => OpenSettings());
        menu.Items.Add("Overlay ein/aus (Strg+Umschalt+F10)", null, (_, _) => ToggleVisible());
        var modeMenu = new ToolStripMenuItem("Anzeige");
        foreach (var (value, text) in Modes)
        {
            var item = new ToolStripMenuItem(text) { Checked = value == _settings.OverlayMode };
            item.Click += (_, _) => SetMode(value);
            modeMenu.DropDownItems.Add(item);
            _modeItems.Add((item, value));
        }
        menu.Items.Add(modeMenu);
        menu.Items.Add("Zoom wechseln (Strg+Umschalt+F12)", null, (_, _) => CycleRange());
        if (_actions.Cubes is { } cubes)
        {
            menu.Items.Add("Nächsten Cube ausblenden (Strg+Umschalt+Entf)", null, (_, _) => HideTarget());
            var unhide = new ToolStripMenuItem();
            unhide.Click += (_, _) =>
            {
                cubes.UnhideAll();
                RefreshNow();
            };
            menu.Items.Add(unhide);
            menu.Opening += (_, _) =>
            {
                var n = cubes.HiddenCount();
                unhide.Text = n > 0 ? $"Ausgeblendete Cubes wieder zeigen ({n})" : "Keine Cubes ausgeblendet";
                unhide.Enabled = n > 0;
            };
        }
        menu.Items.Add("Web-Ansicht öffnen", null, (_, _) => _actions.OpenWeb());
        menu.Items.Add("Aufnahmen-Ordner öffnen", null, (_, _) => _actions.OpenCaptures());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Beenden", null, (_, _) => _actions.Quit());
        _tray = new NotifyIcon
        {
            Icon = AppIcon(),
            Text = "Cube Radar",
            ContextMenuStrip = menu,
            Visible = true,
        };
        _tray.DoubleClick += (_, _) => OpenSettings();
        _tray.BalloonTipClicked += (_, _) => ConfirmUpdate();
        if (_actions.Updater is { } updater) updater.Found += OnUpdateFound;
    });

    /// <summary>A newer version exists: tray entry plus a one-time notification (it never takes the focus).</summary>
    private void OnUpdateFound(ReleaseInfo release) => Ui(() =>
    {
        if (_tray is null || _updateItem is null) return;
        var version = release.Version.ToString(3);
        _updateItem.Text = release.Installable ? $"Update auf {version} installieren …" : $"Version {version} herunterladen …";
        _updateItem.Visible = true;
        _tray.ShowBalloonTip(10_000, "Cube Radar", $"Version {version} ist verfügbar. Zum Aktualisieren hier klicken.", ToolTipIcon.Info);
    });

    /// <summary>Asks before installing the available update; without a verifiable exe it offers the release page.</summary>
    public void ConfirmUpdate() => Ui(async () =>
    {
        if (_actions.Updater is not { Available: { } release, Installing: false } updater) return;
        var version = release.Version.ToString(3);
        // The settings window is topmost: an unowned message box could open hidden behind it.
        var owner = SettingsOpen ? _settingsForm : null;
        DialogResult Ask(string text, MessageBoxIcon icon) => MessageBox.Show(owner, text, "Cube Radar – Update", MessageBoxButtons.YesNo, icon);

        if (!release.Installable)
        {
            if (Ask($"Cube Radar {version} ist verfügbar, kann sich aber nicht selbst installieren.\n\nRelease-Seite öffnen?",
                    MessageBoxIcon.Information) == DialogResult.Yes)
                updater.OpenPage();
            return;
        }
        if (Ask($"Cube Radar {version} ist verfügbar (installiert: {Updater.Current.ToString(3)}).\n\n" +
                "Jetzt herunterladen und installieren? Das Radar startet danach neu, Einstellungen und Daten bleiben erhalten.",
                MessageBoxIcon.Question) != DialogResult.Yes)
            return;
        _tray?.ShowBalloonTip(5_000, "Cube Radar", $"Version {version} wird heruntergeladen …", ToolTipIcon.Info);
        if (await updater.InstallAsync() is { } error
            && Ask($"Das Update hat nicht geklappt:\n\n{error}\n\nRelease-Seite öffnen, um es von Hand herunterzuladen?",
                MessageBoxIcon.Warning) == DialogResult.Yes)
            updater.OpenPage();
    });

    /// <summary>The program icon (assets/cuberadar.ico, compiled into the exe); a drawn glyph if that fails.</summary>
    public static Icon AppIcon()
    {
        try
        {
            if (Environment.ProcessPath is { } exe && Icon.ExtractAssociatedIcon(exe) is { } icon) return icon;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException)
        {
        }
        return TrayGlyph();
    }

    /// <summary>A small radar glyph: rings and a green cube.</summary>
    private static Icon TrayGlyph()
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using var bg = new SolidBrush(Palette.Background);
            g.FillEllipse(bg, 0, 0, 31, 31);
            using var ring = new Pen(Palette.Me, 2);
            g.DrawEllipse(ring, 2, 2, 27, 27);
            g.DrawEllipse(ring, 10, 10, 11, 11);
            using var cube = new SolidBrush(Palette.Visible);
            g.FillRectangle(cube, 19, 6, 8, 8);
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    private void Ui(Action action)
    {
        if (IsDisposed) return;
        if (InvokeRequired) BeginInvoke(action);
        else action();
    }

    private void Tick()
    {
        UpdateVisibility();
        if (!Visible && !_arrow.Visible) return;
        _last = _snapshot(); // the arrow draws from this one too (it only needs the camera direction more often)
        // Some games push themselves to the top when they regain focus: re-assert every 2 s.
        if (++_ticks % 13 == 0)
        {
            if (Visible) SetWindowPos(Handle, HwndTopmost, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
            if (_arrow.Visible) SetWindowPos(_arrow.Handle, HwndTopmost, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
        }
        if (Visible) Redraw();
    }

    private void UpdateVisibility()
    {
        var wanted = _settings.OverlayVisible && (_moving || WantedOverGame());
        var arrow = wanted && _settings.ShowsArrow;
        _heading.Active = arrow || SettingsOpen; // the settings show what the minimap reading sees
        _arrow.Positioning = SettingsOpen;
        if (arrow && _last is null) _last = _snapshot();
        _arrow.SetShown(arrow);

        var show = wanted && _settings.ShowsRadar;
        if (show == Visible) return;
        if (show)
        {
            _last = _snapshot();
            Redraw(); // the content must be there before the window shows
            Show(); // without activation (ShowWithoutActivation)
        }
        else Hide();
    }

    /// <summary>Only while the game is in front, and (optionally) not while its cursor is out for a menu.</summary>
    private bool WantedOverGame()
    {
        if (SettingsOpen) return true; // the user is adjusting it: keep it visible to drag and zoom
        var now = Environment.TickCount64;
        if (now - _gamePidsAt > 5_000)
        {
            _gamePids = CubeRadar.Core.Capture.GameProcessLocator.FindGameProcessIds();
            _gamePidsAt = now;
        }
        if (_gamePids.Length == 0) return true; // no game running (replay / testing): just show it

        GetWindowThreadProcessId(GetForegroundWindow(), out var pid);
        // Our own window is in front (tray menu, a dialog): leave the overlay as it is. Showing it now would close the
        // tray menu that is just opening (right-click on the tray icon brings our process to the front).
        if (pid == Environment.ProcessId) return Visible || _arrow.Visible;
        if (!_gamePids.Contains((int)pid)) return !_settings.OverlayOnlyWhenGameFocused;

        if (!_settings.OverlayHideInMenus) return true;
        var info = new CursorInfo { Size = Marshal.SizeOf<CursorInfo>() };
        var cursorShown = GetCursorInfo(ref info) && (info.Flags & CursorShowing) != 0;
        if (!cursorShown)
        {
            _cursorShownSince = -1;
            return true;
        }
        // Without admin rights Windows reports no keys while the (elevated) game is in front: then Alt counts as a menu.
        var altDown = (GetAsyncKeyState(VkMenu) & 0x8000) != 0;
        if (_cursorShownSince < 0)
        {
            _cursorShownSince = now;
            _cursorByAlt = altDown; // came out while Alt is held (AION 2 shows it then), not for a menu
        }
        if (_cursorByAlt)
        {
            if (altDown) return true;
            _cursorByAlt = false; // Alt released but the cursor stays out: a menu after all
            _cursorShownSince = now;
        }
        return now - _cursorShownSince < 300; // brief cursor flashes do not make it flicker
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        _timer.Dispose();
        base.OnFormClosed(e);
    }

    private static bool OnSomeScreen(Point p) => Screen.AllScreens.Any(s => s.WorkingArea.Contains(p));

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorInfo
    {
        public int Size;
        public int Flags;
        public IntPtr Cursor;
        public Point Position;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BlendFunction
    {
        public byte BlendOp;
        public byte BlendFlags;
        public byte SourceConstantAlpha;
        public byte AlphaFormat;
    }

    [DllImport("user32.dll")]
    private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, IntPtr pptDst, ref Size psize, IntPtr hdcSrc,
        ref Point pptSrc, int crKey, ref BlendFunction pblend, int flags);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hdc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr obj);

    [DllImport("user32.dll")]
    private static extern bool GetCursorInfo(ref CursorInfo info);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vk);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr insertAfter, int x, int y, int cx, int cy, uint flags);
}

internal static class Palette
{
    public static readonly Color Background = Color.FromArgb(14, 18, 23);
    public static readonly Color Text = Color.FromArgb(230, 235, 240);
    public static readonly Color Muted = Color.FromArgb(139, 150, 163);
    public static readonly Color Line = Color.FromArgb(48, 58, 70);
    public static readonly Color Visible = Color.FromArgb(61, 220, 132);
    public static readonly Color OutOfView = Color.FromArgb(242, 179, 61);
    public static readonly Color Opening = Color.FromArgb(255, 225, 77);
    public static readonly Color Me = Color.FromArgb(77, 163, 255);
    public static readonly Color Warn = Color.FromArgb(255, 107, 91);
}

/// <summary>Draws the mini radar; also used to render a PNG for checking the layout.</summary>
internal static class OverlayRenderer
{
    private const float Side = 230, Header = 22, Margin = 14, EnemyFooter = 104;
    private const double LevelMetres = 3, SendRadiusM = 100;

    public static Size Measure(float scale, bool showEnemies = true) =>
        new((int)(Side * scale), (int)((Side + Header + (showEnemies ? EnemyFooter : 0)) * scale));

    /// <summary>The settings button in the header, in client pixels.</summary>
    public static Rectangle GearRect(float scale) =>
        Rectangle.Round(new RectangleF((Side - 24) * scale, 1 * scale, 22 * scale, Header * scale - 2 * scale));

    /// <param name="cubeHits">If given, receives the area of every cube drawn (marker and label, unscaled), topmost last.</param>
    public static void Render(Graphics g, Size size, RadarSnapshot? s, float scale, int rangeM, bool showEnemies = true,
        List<(RectangleF Box, uint Id)>? cubeHits = null)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;
        g.Clear(Palette.Background);
        g.ScaleTransform(scale, scale);

        using var small = new Font("Segoe UI", 8f, FontStyle.Bold, GraphicsUnit.Point);
        using var label = new Font("Segoe UI", 8.5f, FontStyle.Bold, GraphicsUnit.Point);
        using var tiny = new Font("Segoe UI", 7f, FontStyle.Regular, GraphicsUnit.Point);
        using var rankFont = new Font("Segoe UI", 8.5f, FontStyle.Bold, GraphicsUnit.Point);

        using (var border = new Pen(Palette.Line, 1))
            g.DrawRectangle(border, 0.5f, 0.5f, Side - 1, Side + Header + (showEnemies ? EnemyFooter : 0) - 1);

        // header: name, own position age, range
        Text(g, "CUBE RADAR", small, Palette.Muted, 7, 4);
        Text(g, $"{rangeM} m", small, Palette.Muted, Side - 27, 4, right: true);
        using (var gear = new Font("Segoe UI Symbol", 10.5f, FontStyle.Regular, GraphicsUnit.Point))
            Text(g, "⚙", gear, Palette.Text, Side - 13, 1, center: true);
        var me = Me(s);
        if (s is not null)
        {
            var (posText, posColor) = me switch
            {
                { Ring: > 0 } m => ($"± {m.Ring / 100:0} m", Palette.OutOfView),
                { } m => ($"Pos. {m.AgeMs / 1000} s", m.AgeMs <= s.FixFreshSeconds * 1000 ? Palette.Visible : m.AgeMs <= 30_000 ? Palette.OutOfView : Palette.Warn),
                null => ("Pos. ?", Palette.Warn),
            };
            var tw = g.MeasureString(posText, small).Width;
            var px = Side / 2 - tw / 2 + 5;
            using var dot = new SolidBrush(posColor);
            g.FillEllipse(dot, px - 10, 9, 6, 6);
            Text(g, posText, small, Palette.Muted, px, 4);
        }

        var cx = Side / 2;
        var cy = Header + Side / 2;
        var r = Side / 2 - Margin;
        var px2world = r / (rangeM * 100f); // pixels per game unit

        // rings, cross, north
        using (var ring = new Pen(Palette.Line, 1))
        {
            g.DrawEllipse(ring, cx - r, cy - r, 2 * r, 2 * r);
            g.DrawEllipse(ring, cx - r / 2, cy - r / 2, r, r);
            g.DrawLine(ring, cx - r, cy, cx + r, cy);
            g.DrawLine(ring, cx, cy - r, cx, cy + r);
        }
        Text(g, $"{rangeM / 2} m", tiny, Palette.Muted, cx + 3, cy - r / 2 - 12);
        Text(g, "N", small, Palette.Text, cx - 4, cy - r - 13);
        if (SendRadiusM < rangeM)
        {
            using var send = new Pen(Color.FromArgb(110, Palette.Me), 1) { DashStyle = DashStyle.Dash };
            var sr = (float)(SendRadiusM * 100 * px2world);
            g.DrawEllipse(send, cx - sr, cy - sr, 2 * sr, 2 * sr);
        }

        if (s is null || me is null)
        {
            if (showEnemies) EnemyList(g, s, small, tiny);
            Text(g, s is null ? "wartet auf Daten …" : "eigene Position unbekannt", label, Palette.Muted, cx, cy + r / 2, center: true);
            if (s is not null) Text(g, "(Buff wirken hilft)", tiny, Palette.Muted, cx, cy + r / 2 + 16, center: true);
            return;
        }

        var o = s.Orientation;
        PointF ToScreen(double x, double y)
        {
            double dx = x - me.X, dy = y - me.Y;
            var n = dx * o.NorthX + dy * o.NorthY;
            var e = dx * o.EastX + dy * o.EastY;
            return new PointF(cx + (float)(e * px2world), cy - (float)(n * px2world));
        }

        // own trail (last ~2 minutes): shows where we came from, i.e. roughly where we are heading
        using (var trail = new Pen(Color.FromArgb(90, Palette.Me), 1.5f))
        {
            PointF? prev = null;
            foreach (var p in s.Trail.TakeLast(40))
            {
                if (p.Length < 2) { prev = null; continue; }
                var q = ToScreen(p[0], p[1]);
                if (prev is { } a && Inside(a, cx, cy, r) && Inside(q, cx, cy, r)) g.DrawLine(trail, a, q);
                prev = q;
            }
        }

        // us
        if (me.Ring > 0)
        {
            using var unc = new Pen(Color.FromArgb(140, Palette.Me), 1) { DashStyle = DashStyle.Dot };
            var ur = Math.Max(4f, (float)(me.Ring * px2world));
            g.DrawEllipse(unc, cx - ur, cy - ur, 2 * ur, 2 * ur);
        }
        using (var meBrush = new SolidBrush(me.AgeMs <= s.FixFreshSeconds * 1000 ? Palette.Me : Color.FromArgb(130, Palette.Me)))
            g.FillEllipse(meBrush, cx - 4.5f, cy - 4.5f, 9, 9);

        // cubes, nearest drawn last (on top)
        var live = s.Cubes.Where(c => c.Status is nameof(CubeStatus.Visible) or nameof(CubeStatus.Opening) or nameof(CubeStatus.OutOfView))
            .OrderByDescending(c => c.DistanceM ?? double.MaxValue).ToList();
        foreach (var c in live)
        {
            var color = c.Status switch
            {
                nameof(CubeStatus.Visible) => Palette.Visible,
                nameof(CubeStatus.Opening) => Palette.Opening,
                _ => Palette.OutOfView,
            };
            var dist = Math.Sqrt(Math.Pow(c.X - me.X, 2) + Math.Pow(c.Y - me.Y, 2)) / 100;
            (string Kind, string Text) height = c.DzUnits is { } dz
                ? Math.Abs(dz / 100) <= LevelMetres ? ("level", "≈") : dz > 0 ? ("up", $"▲{dz / 100:0}") : ("down", $"▼{-dz / 100:0}")
                : ("level", "");
            var text = $"{dist:0} m {height.Text}".Trim();
            var p = ToScreen(c.X, c.Y);
            var textWidth = g.MeasureString(text, label).Width;
            if (Inside(p, cx, cy, r - 4))
            {
                Marker(g, p.X, p.Y, 6.5f, height.Kind, color, filled: c.Status != nameof(CubeStatus.OutOfView));
                var lx = p.X + 9;
                if (lx + textWidth > Side - 3) lx = p.X - 9 - textWidth;
                Text(g, text, label, color, lx, p.Y - 8);
                cubeHits?.Add((RectangleF.Union(new RectangleF(p.X - 9, p.Y - 9, 18, 18), new RectangleF(lx, p.Y - 8, textWidth, 16)), c.ObjectId));
            }
            else
            {
                // beyond the range: an open chevron on the rim (not a filled triangle, which would read as ▲/▼ height)
                var a = Math.Atan2(p.Y - cy, p.X - cx);
                var ax = cx + (float)Math.Cos(a) * (r - 7);
                var ay = cy + (float)Math.Sin(a) * (r - 7);
                var state = g.Save();
                g.TranslateTransform(ax, ay);
                g.RotateTransform((float)(a * 180 / Math.PI));
                using (var chevron = new Pen(color, 2.5f) { LineJoin = LineJoin.Round, StartCap = LineCap.Round, EndCap = LineCap.Round })
                {
                    g.DrawLines(chevron, [new PointF(-4, -7), new PointF(5, 0), new PointF(-4, 7)]);
                    g.DrawLines(chevron, [new PointF(-10, -7), new PointF(-1, 0), new PointF(-10, 7)]);
                }
                g.Restore(state);
                var tx = cx + (float)Math.Cos(a) * (r - 30);
                var ty = cy + (float)Math.Sin(a) * (r - 22);
                Text(g, text, label, color, tx, ty - 7, center: true);
                cubeHits?.Add((RectangleF.Union(new RectangleF(ax - 12, ay - 12, 24, 24), new RectangleF(tx - textWidth / 2, ty - 7, textWidth, 16)), c.ObjectId));
            }
        }
        if (showEnemies)
        {
            // Fresh positions only. Red diamonds cannot be mistaken for green square/height cube markers.
            const float markerRadius = 10;
            var placed = new List<RectangleF>();
            var markers = new List<(PointF Point, PlayerView Player)>();
            foreach (var p in s.Players.Where(p => p.IsEnemy == true && !p.PositionStale && p.X is not null && p.Y is not null)
                         .OrderBy(p => p.DistanceM ?? double.MaxValue).Take(12))
            {
                var q = ToScreen(p.X!.Value, p.Y!.Value);
                if (!Inside(q, cx, cy, r - markerRadius - 1))
                {
                    var angle = Math.Atan2(q.Y - cy, q.X - cx);
                    q = new PointF(cx + (float)Math.Cos(angle) * (r - markerRadius - 1), cy + (float)Math.Sin(angle) * (r - markerRadius - 1));
                }
                markers.Add((q, p));
                var name = p.Name.Length > 9 ? p.Name[..9] + "…" : p.Name;
                var text = $"{name} {(p.DistanceEstimated ? "~" : "")}{p.DistanceM:0}m";
                var width = g.MeasureString(text, tiny).Width;
                var x = Math.Clamp(q.X + markerRadius + 4, 3, Math.Max(3, Side - width - 3));
                var y = Math.Clamp(q.Y - 24, Header + 1, Header + Side - 14);
                var bounds = new RectangleF(x - 2, y - 1, width + 4, 14);
                if (!placed.Any(other => other.IntersectsWith(bounds)))
                {
                    Text(g, text, tiny, Palette.Warn, x, y);
                    placed.Add(bounds); // full names/ranks remain in the list if point labels would overlap
                }
            }
            // Paint badges last, nearest on top, so adjacent name labels can never obscure a class glyph.
            using var red = new SolidBrush(Palette.Warn);
            using var ink = new SolidBrush(Palette.Background);
            using var centered = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center,
                FormatFlags = StringFormatFlags.NoWrap };
            foreach (var marker in markers.AsEnumerable().Reverse())
            {
                var q = marker.Point;
                PointF[] diamond = [new(q.X, q.Y - markerRadius), new(q.X + markerRadius, q.Y),
                    new(q.X, q.Y + markerRadius), new(q.X - markerRadius, q.Y)];
                g.FillPolygon(red, diamond);
                g.DrawString(marker.Player.RankSymbol, rankFont, ink,
                    new RectangleF(q.X - markerRadius, q.Y - markerRadius, 2 * markerRadius, 2 * markerRadius), centered);
            }
            EnemyList(g, s, small, tiny);
        }
    }

    private static void EnemyList(Graphics g, RadarSnapshot? s, Font title, Font detail)
    {
        var top = Side + Header;
        using var line = new Pen(Palette.Line);
        g.DrawLine(line, 5, top, Side - 5, top);
        var enemies = s?.Players.Where(p => p.IsEnemy == true).ToList() ?? [];
        Text(g, $"GEGNER ({enemies.Count})", title, Palette.Warn, 7, top + 3);
        if (s is null || s.OwnFaction == "Unknown")
        {
            Text(g, "Eigene Fraktion unter ⚙ wählen", detail, Palette.OutOfView, 7, top + 26);
            return;
        }
        if (enemies.Count == 0)
        {
            Text(g, "Keine zugeordneten Gegner in Sicht", detail, Palette.Muted, 7, top + 26);
            return;
        }
        var state = g.Save();
        g.SetClip(new RectangleF(5, top + 21, Side - 10, EnemyFooter - 22));
        var y = top + 24;
        foreach (var p in enemies.Take(3))
        {
            var faction = p.Faction == "Asmodian" ? "Asmodier" : p.Faction;
            var distance = p.DistanceM is { } d ? $"{(p.PositionStale || p.DistanceEstimated ? "~" : "")}{d:0} m" : "Pos. ?";
            Text(g, $"{p.Name} · {faction} · {distance}", detail, Palette.Warn, 7, y);
            var rank = p.RankName ?? (p.RankCode is { } code ? $"Rang-Code {code}" : "Rang unbekannt");
            if (p.RankCode is not null && !p.RankVerified) rank += " *";
            if (p.PositionStale && p.PositionAgeMs is { } age) rank += $" · Pos. {age / 1000}s alt";
            Text(g, rank, detail, Palette.Muted, 7, y + 12);
            y += 26;
        }
        g.Restore(state);
    }

    /// <summary>Scales the alpha of the radar (header and map) and of the enemy list below it to the given percentages.</summary>
    public static void ApplyOpacity(Bitmap frame, float scale, int radarPct, int listPct)
    {
        var listTop = (int)Math.Round((Side + Header) * scale);
        var data = frame.LockBits(new Rectangle(Point.Empty, frame.Size), ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
        try
        {
            var row = new byte[frame.Width * 4];
            for (var y = 0; y < frame.Height; y++)
            {
                var pct = y < listTop ? radarPct : listPct;
                var line = data.Scan0 + y * data.Stride;
                Marshal.Copy(line, row, 0, row.Length);
                for (var i = 3; i < row.Length; i += 4) row[i] = (byte)(row[i] * pct / 100);
                Marshal.Copy(row, 0, line, row.Length);
            }
        }
        finally
        {
            frame.UnlockBits(data);
        }
    }

    internal sealed record MeView(double X, double Y, long AgeMs, double Ring);

    /// <summary>Our position: the later of real fix and ring estimate (as in the web UI).</summary>
    internal static MeView? Me(RadarSnapshot? s)
    {
        if (s is null) return null;
        if (s.Ring is { } r && (s.Self is null || r.TimeMs > s.Self.TimeMs)) return new MeView(r.X, r.Y, r.AgeMs, r.Uncertainty);
        return s.Self is { } f ? new MeView(f.X, f.Y, f.AgeMs, 0) : null;
    }

    private static bool Inside(PointF p, float cx, float cy, float r) => (p.X - cx) * (p.X - cx) + (p.Y - cy) * (p.Y - cy) <= r * r;

    /// <summary>Square for "same height", triangle up / down for above / below us.</summary>
    private static void Marker(Graphics g, float x, float y, float s, string kind, Color color, bool filled)
    {
        PointF[] pts = kind switch
        {
            "up" => [new(x, y - s), new(x + s, y + s * 0.8f), new(x - s, y + s * 0.8f)],
            "down" => [new(x, y + s), new(x + s, y - s * 0.8f), new(x - s, y - s * 0.8f)],
            _ => [new(x - s * 0.8f, y - s * 0.8f), new(x + s * 0.8f, y - s * 0.8f), new(x + s * 0.8f, y + s * 0.8f), new(x - s * 0.8f, y + s * 0.8f)],
        };
        if (filled)
        {
            using var brush = new SolidBrush(color);
            g.FillPolygon(brush, pts);
        }
        else
        {
            using var pen = new Pen(color, 2);
            g.DrawPolygon(pen, pts);
        }
    }

    private static void Text(Graphics g, string text, Font font, Color color, float x, float y, bool right = false, bool center = false)
    {
        using var brush = new SolidBrush(color);
        var w = g.MeasureString(text, font).Width;
        if (right) x -= w;
        else if (center) x -= w / 2;
        g.DrawString(text, font, brush, x, y);
    }

    /// <summary>One frame as PNG (for checking the layout without a game).</summary>
    public static void SavePng(string path, RadarSnapshot? s, int rangeM = 120, float scale = 1.5f)
    {
        var size = Measure(scale);
        using var bmp = new Bitmap(size.Width, size.Height);
        using (var g = Graphics.FromImage(bmp)) Render(g, size, s, scale, rangeM);
        bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
    }
}
