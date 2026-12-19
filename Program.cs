using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace EdgeMeter;

internal static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        if (args.Contains("--self-test"))
        {
            SelfTest.Run(args.Contains("--package-test"));
            return;
        }
        using var single = new Mutex(true, "Local\\EdgeMeter.Desktop", out bool first);
        if (!first) return;
        AppLog.Write("Started");
        Application.ThreadException += (_, e) => AppLog.Write("UI exception: " + e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => AppLog.Write("Fatal exception: " + e.ExceptionObject);
        Application.ApplicationExit += (_, _) => AppLog.Write("ApplicationExit");
        AppDomain.CurrentDomain.ProcessExit += (_, _) => AppLog.Write("ProcessExit");
        try { Application.Run(new MeterWindow()); }
        catch (Exception e) { AppLog.Write("Startup exception: " + e); }
    }
}

internal static class AppLog
{
    public static void Write(string message)
    {
        try
        {
            var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EdgeMeter");
            Directory.CreateDirectory(folder);
            var path = Path.Combine(folder, "app.log");
            if (File.Exists(path) && new FileInfo(path).Length > 1_000_000)
                File.Move(path, path + ".old", true);
            File.AppendAllText(path, $"{DateTimeOffset.Now:O} [{Environment.ProcessId}] {message}{Environment.NewLine}");
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

internal sealed class Preferences
{
    public string Edge { get; set; } = "Right";
    public int Monitor { get; set; }
    public int Length { get; set; } = 360;
    public int Thickness { get; set; } = 22;
    public double Opacity { get; set; } = .85;
    public bool ClickThrough { get; set; } = true;
    public bool Mono { get; set; }
    public int? X { get; set; }
    public int? Y { get; set; }
    static string FilePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EdgeMeter", "settings.json");
    public static Preferences Load()
    {
        try
        {
            var p = JsonSerializer.Deserialize<Preferences>(File.ReadAllText(FilePath)) ?? new();
            if (!new[] { "Left", "Right", "Top", "Bottom" }.Contains(p.Edge)) p.Edge = "Right";
            p.Length = Math.Clamp(p.Length, 160, 900);
            p.Thickness = Math.Clamp(p.Thickness, 16, 40);
            p.Opacity = double.IsFinite(p.Opacity) ? Math.Clamp(p.Opacity, .3, 1) : .85;
            return p;
        }
        catch { return new(); }
    }
    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

internal sealed class MeterWindow : Form
{
    readonly Preferences preferences;
    readonly bool testing;
    readonly PeakReader audio = new();
    readonly System.Windows.Forms.Timer timer = new() { Interval = 33 };
    readonly NotifyIcon tray;
    readonly Icon appIcon;
    readonly ContextMenuStrip menu = new();
    readonly MeterGrip[] grips;
    internal IReadOnlyList<MeterGrip> Grips => grips;
    readonly float[] levels = new float[2];
    readonly float[] peaks = new float[2];
    readonly int[] hold = new int[2];
    int frames;
    bool available;
    bool moveMode;
    bool dragging;
    Point dragPointer;
    Point dragOrigin;
    bool hotkeyRegistered;
    const int ToggleHotkeyId = 0x564D;
    [DllImport("user32.dll", SetLastError = true)]
    static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")]
    static extern bool UnregisterHotKey(IntPtr window, int id);
    protected override bool ShowWithoutActivation => true;
    protected override CreateParams CreateParams
    {
        get
        {
            var p = base.CreateParams;
            p.ExStyle |= 0x08000000 | 0x80; // No activation, tool window.
            if (preferences != null && preferences.ClickThrough && !moveMode) p.ExStyle |= 0x20 | 0x80000;
            return p;
        }
    }

    public MeterWindow(Preferences? settings = null, bool testing = false)
    {
        preferences = settings ?? Preferences.Load();
        this.testing = testing;
        Text = "Edge Meter";
        StartPosition = FormStartPosition.Manual;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        BackColor = Color.FromArgb(12, 18, 23);
        using (var stream = typeof(MeterWindow).Assembly.GetManifestResourceStream("EdgeMeter.AppIcon")
            ?? throw new InvalidOperationException("App icon resource is missing"))
        using (var source = new Icon(stream))
            appIcon = (Icon)source.Clone();
        Icon = appIcon;
        tray = new NotifyIcon { Icon = appIcon, Text = "Edge Meter · 起動中", Visible = true, ContextMenuStrip = menu };
        tray.DoubleClick += (_, _) => { Visible = true; ApplyPlacement(); };
        menu.Opening += (_, e) => { BuildMenu(); e.Cancel = false; };
        ContextMenuStrip = menu;
        grips = [new MeterGrip(this, menu), new MeterGrip(this, menu)];
        ApplyPlacement();
        timer.Tick += (_, _) => TickMeter();
        timer.Start();
        Microsoft.Win32.SystemEvents.DisplaySettingsChanged += DisplaysChanged;
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (!testing)
        {
            hotkeyRegistered = RegisterHotKey(Handle, ToggleHotkeyId, 0x0001 | 0x0002 | 0x4000, (uint)Keys.V);
            AppLog.Write(hotkeyRegistered ? "Hotkey registered: Ctrl+Alt+V" : $"Hotkey registration failed: {Marshal.GetLastWin32Error()}");
        }
    }

    protected override void OnHandleDestroyed(EventArgs e)
    {
        if (hotkeyRegistered) UnregisterHotKey(Handle, ToggleHotkeyId);
        hotkeyRegistered = false;
        base.OnHandleDestroyed(e);
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        if (!testing && !hotkeyRegistered)
            tray.ShowBalloonTip(5000, "Edge Meter", "Ctrl+Alt+Vを登録できませんでした。他のアプリの割り当てを確認してください。通知領域から表示を切り替えられます。", ToolTipIcon.Warning);
    }

    protected override void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        SyncGrips();
    }
    protected override void OnLocationChanged(EventArgs e)
    {
        base.OnLocationChanged(e);
        SyncGrips();
    }
    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        SyncGrips();
    }

    void SyncGrips()
    {
        if (grips == null || Disposing || IsDisposed || !IsHandleCreated) return;
        bool vertical = preferences.Edge is "Left" or "Right";
        int cap = 10;
        for (int i = 0; i < grips.Length; i++)
        {
            var grip = grips[i];
            var bounds = vertical
                ? new Rectangle(Left, i == 0 ? Top : Bottom - cap, Width, cap)
                : new Rectangle(i == 0 ? Left : Right - cap, Top, cap, Height);
            grip.Bounds = bounds;
            grip.Opacity = Opacity;
            grip.SetAppearance(vertical, i == 1, available);
            if (Visible)
            {
                if (!grip.Visible) grip.Show(this);
                // First show can apply the destination monitor's DPI scaling.
                grip.Bounds = bounds;
            }
            else grip.Hide();
        }
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0312 && m.WParam == (IntPtr)ToggleHotkeyId)
        {
            ToggleVisibility();
            return;
        }
        base.WndProc(ref m);
    }

    void ToggleVisibility()
    {
        if (Visible)
        {
            Capture = false;
            if (moveMode) SetMoveMode(false);
            Hide();
        }
        else Show();
    }

    void DisplaysChanged(object? sender, EventArgs e)
    {
        if (IsHandleCreated && !IsDisposed) BeginInvoke((Action)ApplyPlacement);
    }

    void ApplyPlacement()
    {
        var screens = Screen.AllScreens;
        var bounds = screens[Math.Clamp(preferences.Monitor, 0, screens.Length - 1)].WorkingArea;
        Size = DesiredSize(bounds);
        if (preferences.X is int x && preferences.Y is int y)
        {
            var saved = new Rectangle(x, y, Width, Height);
            Location = Placement.Clamp(saved, Screen.FromRectangle(saved).WorkingArea);
        }
        else Location = preferences.Edge switch
        {
            "Left" => new(bounds.Left, bounds.Top + (bounds.Height - Height) / 2),
            "Top" => new(bounds.Left + (bounds.Width - Width) / 2, bounds.Top),
            "Bottom" => new(bounds.Left + (bounds.Width - Width) / 2, bounds.Bottom - Height),
            _ => new(bounds.Right - Width, bounds.Top + (bounds.Height - Height) / 2)
        };
        Opacity = preferences.Opacity;
        SyncGrips();
        Invalidate();
    }

    Size DesiredSize(Rectangle area)
    {
        bool vertical = preferences.Edge is "Left" or "Right";
        int thickness = preferences.Mono ? preferences.Thickness / 2 : preferences.Thickness;
        int length = Math.Min(preferences.Length, vertical ? area.Height : area.Width);
        return vertical ? new(thickness, length) : new(length, thickness);
    }

    internal void ResizeMeter(int? length = null, bool? mono = null)
    {
        var before = Bounds;
        if (length.HasValue) preferences.Length = length.Value;
        if (mono.HasValue) preferences.Mono = mono.Value;
        var area = Screen.FromRectangle(before).WorkingArea;
        Bounds = Placement.ResizeFromBottom(before, DesiredSize(area), area);
        // Keep later settings changes/restarts consistent if the screen limited growth.
        preferences.Length = preferences.Edge is "Left" or "Right" ? Height : Width;
        SavePosition();
        Invalidate();
    }

    internal void SetMoveMode(bool enabled)
    {
        moveMode = enabled;
        Cursor = enabled ? Cursors.SizeAll : Cursors.Default;
        RecreateHandle();
        if (enabled) Visible = true;
        SyncGrips();
        Invalidate();
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;
        BeginDrag(PointToScreen(e.Location));
        Capture = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        ContinueDrag(PointToScreen(e.Location));
    }

    internal void BeginDrag(Point pointer)
    {
        dragging = true;
        dragPointer = pointer;
        dragOrigin = Location;
    }

    internal void ContinueDrag(Point pointer)
    {
        if (!dragging) return;
        var target = new Rectangle(dragOrigin.X + pointer.X - dragPointer.X,
            dragOrigin.Y + pointer.Y - dragPointer.Y, Width, Height);
        var area = Screen.FromPoint(pointer).WorkingArea;
        Location = Placement.Snap(target, area, (int)Math.Round(16 * DeviceDpi / 96.0));
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.Button != MouseButtons.Left) return;
        FinishDrag();
        Capture = false;
    }

    protected override void OnMouseCaptureChanged(EventArgs e)
    {
        base.OnMouseCaptureChanged(e);
        if (!Capture) FinishDrag();
    }

    internal void FinishDrag()
    {
        if (!dragging) return;
        dragging = false;
        if (Disposing || IsDisposed) return;
        SavePosition();
        if (moveMode) BeginInvoke((Action)(() => { if (!IsDisposed) SetMoveMode(false); }));
    }

    void SavePosition()
    {
        preferences.X = Left;
        preferences.Y = Top;
        preferences.Monitor = Array.IndexOf(Screen.AllScreens, Screen.FromControl(this));
        if (!testing) preferences.Save();
    }

    void Change(Action action, bool styles = false)
    {
        action();
        if (styles) RecreateHandle();
        ApplyPlacement();
        if (!testing) preferences.Save();
    }

    void BuildMenu()
    {
        while (menu.Items.Count > 0) menu.Items[0].Dispose();
        menu.Items.Add(new ToolStripMenuItem(available ? "● 再生音を検出中" : "○ 再生デバイスを待機中") { Enabled = false });
        menu.Items.Add(new ToolStripMenuItem("表示／非表示（Ctrl+Alt+V）", null, (_, _) => ToggleVisibility()));
        if (!hotkeyRegistered && !testing)
            menu.Items.Add(new ToolStripMenuItem("ショートカット登録失敗（他のアプリと競合）") { Enabled = false });
        menu.Items.Add(new ToolStripMenuItem("移動モード（ドラッグで配置）", null, (_, _) => SetMoveMode(!moveMode)) { Checked = moveMode });
        var edge = new ToolStripMenuItem("画面の端");
        foreach (var (value, label) in new[] { ("Left", "左"), ("Right", "右"), ("Top", "上"), ("Bottom", "下") })
            edge.DropDownItems.Add(new ToolStripMenuItem(label, null, (_, _) => Change(() => { preferences.Edge = value; preferences.X = preferences.Y = null; })) { Checked = preferences.X == null && preferences.Edge == value });
        menu.Items.Add(edge);
        var monitor = new ToolStripMenuItem("モニター");
        for (int i = 0; i < Screen.AllScreens.Length; i++)
        {
            int index = i;
            monitor.DropDownItems.Add(new ToolStripMenuItem($"モニター {i + 1}", null, (_, _) => Change(() => { preferences.Monitor = index; preferences.X = preferences.Y = null; })) { Checked = preferences.Monitor == i });
        }
        menu.Items.Add(monitor);
        var length = new ToolStripMenuItem("長さ");
        foreach (int size in new[] { 220, 360, 540 })
            length.DropDownItems.Add(new ToolStripMenuItem($"{size}px", null, (_, _) => ResizeMeter(length: size)) { Checked = preferences.Length == size });
        menu.Items.Add(length);
        menu.Items.Add(new ToolStripMenuItem("モノラル（幅1/2）", null, (_, _) => ResizeMeter(mono: !preferences.Mono)) { Checked = preferences.Mono });
        var opacity = new ToolStripMenuItem("不透明度");
        foreach (double amount in new[] { .45, .65, .85, 1.0 })
            opacity.DropDownItems.Add(new ToolStripMenuItem($"{amount:P0}", null, (_, _) => Change(() => preferences.Opacity = amount)) { Checked = Math.Abs(preferences.Opacity - amount) < .01 });
        menu.Items.Add(opacity);
        menu.Items.Add(new ToolStripMenuItem("クリック透過", null, (_, _) => Change(() => preferences.ClickThrough = !preferences.ClickThrough, true)) { Checked = preferences.ClickThrough });
        var startup = new ToolStripMenuItem("Windows起動時に起動");
        try { startup.Checked = new StartupRegistration().IsEnabled; }
        catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            startup.Enabled = false;
            AppLog.Write("Startup setting read failed: " + e);
        }
        startup.Click += (_, _) =>
        {
            try
            {
                var registration = new StartupRegistration();
                registration.SetEnabled(!registration.IsEnabled);
            }
            catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
                AppLog.Write("Startup setting failed: " + e);
                MessageBox.Show("自動起動の設定を変更できませんでした。\n" + e.Message, "Edge Meter", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        };
        menu.Items.Add(startup);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("終了", null, (_, _) => Close()));
    }

    void TickMeter()
    {
        var input = audio.Read();
        available = input != null;
        foreach (var grip in grips) grip.SetAppearance(preferences.Edge is "Left" or "Right", grip == grips[1], available);
        for (int i = 0; i < 2; i++)
        {
            float target = MeterPaint.Normalize(input?[i] ?? 0);
            levels[i] = target >= levels[i] ? target : Math.Max(target, levels[i] - .025f);
            if (target >= peaks[i]) { peaks[i] = target; hold[i] = 24; }
            else if (hold[i] > 0) hold[i]--;
            else peaks[i] = Math.Max(levels[i], peaks[i] - .015f);
        }
        if (++frames % 60 == 0) tray.Text = available ? $"Edge Meter · {(preferences.Mono ? "MONO" : "L/R")} · Ctrl+Alt+V 表示切替" : "Edge Meter · 再生デバイスを待機中";
        if (frames % 900 == 0) AppLog.Write($"Running; audio={available}");
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        MeterPaint.Draw(e.Graphics, ClientSize, preferences.Edge is "Left" or "Right", levels, peaks, available, preferences.Mono);
        if (moveMode)
        {
            using var border = new Pen(Color.FromArgb(180, 230, 255));
            e.Graphics.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
        }
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= DisplaysChanged;
            foreach (var grip in grips) grip.Dispose();
            timer.Dispose(); tray.Dispose(); menu.Dispose(); audio.Dispose();
        }
        base.Dispose(disposing);
        if (disposing) appIcon?.Dispose();
    }
}

internal static class MeterPaint
{
    public static float Normalize(float amplitude) => amplitude <= .001f ? 0 : Math.Clamp((20 * MathF.Log10(amplitude) + 60) / 60, 0, 1);
    public static void Draw(Graphics g, Size size, bool vertical, float[] levels, float[] peaks, bool available, bool mono = false)
    {
        g.Clear(Color.FromArgb(12, 18, 23));
        var state = g.Save();
        if (!vertical) { g.TranslateTransform(0, size.Height); g.RotateTransform(-90); }
        float width = vertical ? size.Width : size.Height;
        float height = vertical ? size.Height : size.Width;
        int channels = mono ? 1 : 2;
        float margin = mono ? 2 : 3;
        float lane = (width - margin * 2 - (channels - 1) * 3) / channels;
        const int count = 48;
        float step = (height - 20) / count;
        for (int channel = 0; channel < channels; channel++)
        {
            float x = margin + channel * (lane + 3);
            float level = mono ? Math.Max(levels[0], levels[1]) : levels[channel];
            float peak = mono ? Math.Max(peaks[0], peaks[1]) : peaks[channel];
            for (int segment = 0; segment < count; segment++)
            {
                float value = (segment + 1f) / count;
                Color color = value > .95f ? Color.FromArgb(255, 81, 103) : value > .8f ? Color.FromArgb(255, 193, 77) : Color.FromArgb(55, 222, 167);
                using var brush = new SolidBrush(level >= value ? color : Color.FromArgb(29, 43, 47));
                g.FillRectangle(brush, x, height - 10 - (segment + 1) * step, lane, Math.Max(1, step - 2));
            }
            if (peak > 0)
            {
                using var peakBrush = new SolidBrush(Color.FromArgb(230, 244, 243));
                g.FillRectangle(peakBrush, x, height - 10 - peak * (height - 20), lane, 2);
            }
        }
        using var status = new SolidBrush(available ? Color.FromArgb(55, 222, 167) : Color.FromArgb(255, 193, 77));
        g.FillEllipse(status, width / 2 - 1.5f, height - 6, 3, 3);
        g.Restore(state);
    }
}
