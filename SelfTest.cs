using Microsoft.Win32;
using System.Runtime.InteropServices;

namespace EdgeMeter;

internal static class SelfTest
{
    [DllImport("user32.dll")]
    static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    static extern int GetWindowLong(IntPtr window, int index);

    static IntPtr Coordinates(int x, int y) => (IntPtr)((y << 16) | (x & 0xffff));

    static void CheckGrips(MeterWindow window, bool vertical)
    {
        if (window.Grips.Count != 2) throw new Exception("Missing end grips");
        for (int i = 0; i < 2; i++)
        {
            var grip = window.Grips[i];
            var expected = vertical
                ? new Rectangle(window.Left, i == 0 ? window.Top : window.Bottom - 10, window.Width, 10)
                : new Rectangle(i == 0 ? window.Left : window.Right - 10, window.Top, 10, window.Height);
            if (grip.Bounds != expected || grip.Visible != window.Visible)
                throw new Exception($"Grip layout mismatch: {grip.Bounds}, expected {expected}, visible={grip.Visible}");
            if ((GetWindowLong(grip.Handle, -20) & 0x20) != 0)
                throw new Exception("Grip is click-through");
        }
        if ((GetWindowLong(window.Handle, -20) & 0x20) == 0)
            throw new Exception("Meter body lost click-through");
    }

    static void TestGripInteraction(MeterWindow window, bool vertical)
    {
        CheckGrips(window, vertical);
        foreach (var grip in window.Grips)
        {
            var before = window.Bounds;
            SendMessage(grip.Handle, 0x0201, (IntPtr)1, Coordinates(5, 5));
            SendMessage(grip.Handle, 0x0200, (IntPtr)1, Coordinates(-35, 35));
            SendMessage(grip.Handle, 0x0202, IntPtr.Zero, Coordinates(5, 5));
            var expected = Placement.Snap(new Rectangle(before.X - 40, before.Y + 30, before.Width, before.Height),
                Screen.FromRectangle(before).WorkingArea, (int)Math.Round(16 * window.DeviceDpi / 96.0));
            if (window.Location != expected || grip.Capture)
                throw new Exception($"Grip drag failed: {window.Location}, expected {expected}");
            CheckGrips(window, vertical);
            SendMessage(grip.Handle, 0x0204, (IntPtr)2, Coordinates(5, 5));
            SendMessage(grip.Handle, 0x0205, IntPtr.Zero, Coordinates(5, 5));
            Application.DoEvents();
            if (window.ContextMenuStrip?.Visible != true || window.ContextMenuStrip.Items.Count == 0)
                throw new Exception("Right-click on grip did not open menu");
            window.ContextMenuStrip.Close();
        }
    }

    public static void Run(bool verifyPackage = false)
    {
        var lines = new List<string>();
        try
        {
            if (verifyPackage)
            {
                var appDirectory = Path.GetFullPath(AppContext.BaseDirectory).TrimEnd(Path.DirectorySeparatorChar);
                var root = Path.GetDirectoryName(appDirectory)!;
                if (Path.GetFileName(appDirectory) != "app" ||
                    !string.Equals(Environment.ProcessPath, Path.Combine(root, "EdgeMeter.exe"), StringComparison.OrdinalIgnoreCase))
                    throw new Exception("Packaged EXE did not load the app subdirectory directly");
                if (File.Exists(Path.Combine(appDirectory, "EdgeMeter.exe")))
                    throw new Exception("Redundant executable in app directory");
                using var configuration = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(appDirectory, "EdgeMeter.runtimeconfig.json")));
                bool bundled = configuration.RootElement.GetProperty("runtimeOptions").TryGetProperty("includedFrameworks", out _);
                foreach (var culture in new[] { "ja", "de" })
                foreach (var name in new[] { "System.Windows.Forms", "System.Windows.Forms.Primitives", "System.Windows.Forms.Design", "Microsoft.VisualBasic.Forms" })
                {
                    var satellite = System.Reflection.Assembly.Load(name).GetSatelliteAssembly(System.Globalization.CultureInfo.GetCultureInfo(culture));
                    if (bundled)
                    {
                        var expected = Path.Combine(appDirectory, "languages", culture, name + ".resources.dll");
                        if (!string.Equals(satellite.Location, expected, StringComparison.OrdinalIgnoreCase))
                            throw new Exception("Satellite loaded from incorrect location: " + satellite.Location);
                    }
                    else if (satellite.Location.StartsWith(appDirectory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                        throw new Exception("Framework-dependent package unexpectedly includes runtime resources");
                }
                lines.Add(bundled
                    ? "PASS: root executable, app subdirectory, startup entry path, and relocated Japanese/German resources"
                    : "PASS: root executable, app subdirectory, startup entry path, and shared .NET runtime Japanese/German resources");
            }
            if (MeterPaint.Normalize(0) != 0 || MeterPaint.Normalize(1) != 1 || Math.Abs(MeterPaint.Normalize(.1f) - 2f / 3) > .001)
                throw new Exception("dB conversion failed");
            lines.Add("PASS: -60 to 0 dBFS conversion");
            var area = new Rectangle(-1920, 0, 1920, 1040);
            void Check(Point actual, Point expected)
            {
                if (actual != expected) throw new Exception($"Placement: expected {expected}, got {actual}");
            }
            Check(Placement.Snap(new(-1910, 300, 22, 360), area, 16), new(-1920, 300));
            Check(Placement.Snap(new(-30, 300, 22, 360), area, 16), new(-22, 300));
            Check(Placement.Snap(new(-1000, 12, 22, 360), area, 16), new(-1000, 0));
            Check(Placement.Snap(new(-1000, 670, 22, 360), area, 16), new(-1000, 680));
            Check(Placement.Snap(new(-1000, 300, 22, 360), area, 16), new(-1000, 300));
            Check(Placement.Snap(new(-1900, 300, 22, 360), area, 16), new(-1900, 300));
            Check(Placement.Snap(new(-1910, 10, 22, 360), area, 16), new(-1920, 0));
            Check(Placement.Clamp(new(9000, 9000, 22, 360), area), new(-22, 680));
            Check(Placement.Snap(new(-370, 1020, 360, 22), area, 16), new(-360, 1018));
            lines.Add("PASS: four-edge/corner snapping, free movement, horizontal layout, negative monitor coordinates, offscreen recovery");
            var resized = Placement.ResizeFromBottom(new(-22, 300, 22, 360), new(11, 540), area);
            if (resized.Bottom != 660 || resized.Right != 0 || resized.Width != 11 || resized.Height != 540)
                throw new Exception("Bottom/right anchors changed during resize");
            var limited = Placement.ResizeFromBottom(new(-22, 0, 22, 220), new(22, 540), area);
            if (limited.Bottom != 220 || limited.Top != 0)
                throw new Exception("Screen limits moved bottom anchor");
            var horizontal = Placement.ResizeFromBottom(new(-360, 1018, 360, 22), new(540, 11), area);
            if (horizontal.Bottom != 1040 || horizontal.Right != 0 || horizontal.Height != 11)
                throw new Exception("Horizontal mono anchors changed");
            lines.Add("PASS: bottom anchor, right-edge anchor, screen-limited growth, horizontal mono geometry");

            string registryTestKey = @"Software\EdgeMeter\SelfTest-" + Guid.NewGuid().ToString("N");
            try
            {
                var startup = new StartupRegistration(registryTestKey, @"C:\Program Files\VU メーター\EdgeMeter.exe");
                if (startup.IsEnabled) throw new Exception("Startup enabled unexpectedly");
                startup.SetEnabled(true);
                if (!startup.IsEnabled) throw new Exception("Startup enable failed");
                using (var key = Registry.CurrentUser.OpenSubKey(registryTestKey))
                    if ((string?)key?.GetValue("EdgeMeter") != "\"C:\\Program Files\\VU メーター\\EdgeMeter.exe\"")
                        throw new Exception("Startup executable path not quoted correctly");
                startup.SetEnabled(false);
                if (startup.IsEnabled) throw new Exception("Startup disable failed");
            }
            finally { Registry.CurrentUser.DeleteSubKey(registryTestKey, false); }
            lines.Add("PASS: startup enable/disable and quoted Unicode path using isolated test registry key");
            Directory.CreateDirectory("test-output");
            foreach (bool mono in new[] { false, true })
            foreach (bool vertical in new[] { true, false })
            {
                int thickness = mono ? 11 : 22;
                using var bitmap = new Bitmap(vertical ? thickness : 360, vertical ? 360 : thickness);
                using var g = Graphics.FromImage(bitmap);
                MeterPaint.Draw(g, bitmap.Size, vertical, new[] { .86f, .72f }, new[] { .97f, .83f }, true, mono);
                bitmap.Save($"test-output/{(mono ? "mono-" : "")}{(vertical ? "vertical" : "horizontal")}.png");
            }
            using (var left = new Bitmap(11, 360))
            using (var right = new Bitmap(11, 360))
            {
                using (var g = Graphics.FromImage(left)) MeterPaint.Draw(g, left.Size, true, [0, 1], [0, 1], true, true);
                using (var g = Graphics.FromImage(right)) MeterPaint.Draw(g, right.Size, true, [1, 0], [1, 0], true, true);
                for (int y = 0; y < left.Height; y++)
                for (int x = 0; x < left.Width; x++)
                    if (left.GetPixel(x, y) != right.GetPixel(x, y)) throw new Exception("Mono output depends on channel order");
                if (left.GetPixel(4, 340).G < 150) throw new Exception("Mono failed to display right-only audio");
            }
            lines.Add("PASS: stereo/mono rendering in both orientations and mono detection of either channel");
            using var reader = new PeakReader();
            var values = reader.Read();
            if (values == null) throw new Exception("No default playback endpoint available");
            if (values.Any(v => !float.IsFinite(v) || v < 0 || v > 1)) throw new Exception("Invalid peak values");
            lines.Add($"PASS: Core Audio endpoint read ({values[0]:F4}, {values[1]:F4})");
            var settings = new Preferences();
            using var window = new MeterWindow(settings, testing: true);
            window.Show();
            Application.DoEvents();
            if (!window.TopMost || window.ShowInTaskbar || window.Width != 22 && window.Height != 22)
                throw new Exception("Unexpected window configuration");
            TestGripInteraction(window, true);
            // Return to the right edge for the resize anchoring checks below.
            window.Left = Screen.FromControl(window).WorkingArea.Right - window.Width;
            lines.Add("PASS: native mouse drag and right-click menu on both grips with body click-through enabled");
            var beforeResize = window.Bounds;
            window.ResizeMeter(length: 220);
            if (window.Bottom != beforeResize.Bottom) throw new Exception("Window resize moved bottom");
            int stereoWidth = window.Width;
            int originalRight = window.Right;
            window.ResizeMeter(mono: true);
            if (window.Width != stereoWidth / 2 || window.Bottom != beforeResize.Bottom || window.Right != originalRight)
                throw new Exception($"Mono geometry is incorrect: width={window.Width}, expected={stereoWidth / 2}, bottom={window.Bottom}, expected={beforeResize.Bottom}, right={window.Right}, expected={originalRight}, bounds={window.Bounds}");
            CheckGrips(window, true);
            window.ResizeMeter(mono: false);
            if (window.Width != stereoWidth || window.Bottom != beforeResize.Bottom)
                throw new Exception("Stereo restore moved bottom");
            if (settings.X != window.Left || settings.Y != window.Top)
                throw new Exception("Resized location was not captured for persistence");
            lines.Add("PASS: live window bottom-fixed resizing, half-width mono, and position capture");
            var beforeToggle = window.Bounds;
            SendMessage(window.Handle, 0x0312, (IntPtr)0x564D, IntPtr.Zero);
            if (window.Visible) throw new Exception("Hotkey did not hide window");
            if (window.Grips.Any(g => g.Visible)) throw new Exception("Grips remain visible after hiding meter");
            SendMessage(window.Handle, 0x0312, (IntPtr)0x564D, IntPtr.Zero);
            if (!window.Visible || window.Bounds != beforeToggle) throw new Exception("Hotkey show changed position");
            window.SetMoveMode(true);
            SendMessage(window.Handle, 0x0312, (IntPtr)0x564D, IntPtr.Zero);
            if (window.Visible) throw new Exception("Hotkey did not hide in move mode");
            SendMessage(window.Handle, 0x0312, (IntPtr)0x564D, IntPtr.Zero);
            if (!window.Visible || window.Bounds != beforeToggle) throw new Exception("Hotkey failed after handle recreation");
            CheckGrips(window, true);
            lines.Add("PASS: native hotkey-message hide/show and handle recreation without position changes");
            using (var horizontalWindow = new MeterWindow(new Preferences { Edge = "Top", Mono = true }, testing: true))
            {
                horizontalWindow.Show();
                Application.DoEvents();
                TestGripInteraction(horizontalWindow, false);
                horizontalWindow.Close();
            }
            lines.Add("PASS: horizontal mono grip placement, dragging, and right-click menus");
            // Exercise the actual UI timer across multiple endpoint re-probes.
            var until = Environment.TickCount64 + 6500;
            while (Environment.TickCount64 < until)
            {
                Application.DoEvents();
                Thread.Sleep(15);
                if (window.IsDisposed) throw new Exception("Window closed unexpectedly");
            }
            if (reader.Read() == null) throw new Exception("Endpoint unavailable after re-probe");
            lines.Add("PASS: UI timer and repeated endpoint probes for 6.5 seconds");
            window.Close();
            lines.Add("PASS: window creation and disposal");
        }
        catch (Exception e)
        {
            lines.Add("FAIL: " + e);
            Environment.ExitCode = 1;
        }
        Directory.CreateDirectory("test-output");
        File.WriteAllLines("test-output/results.txt", lines);
    }
}
