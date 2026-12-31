using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using WF = System.Windows.Forms;
using GDI = System.Drawing;

[assembly: AssemblyTitle("Usage Monitor")]
[assembly: AssemblyVersion("1.1.0.0")]

namespace UsageMonitor
{
    public class Settings
    {
        public double X = double.NaN, Y = double.NaN;
        public bool Card = true, Strip = false, TopMost = false;

        static string FilePath { get { return System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.json"); } }

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(FilePath));
                if (d.ContainsKey("x")) s.X = Convert.ToDouble(d["x"]);
                if (d.ContainsKey("y")) s.Y = Convert.ToDouble(d["y"]);
                s.Card = (bool)d["card"]; s.Strip = (bool)d["strip"]; s.TopMost = (bool)d["topMost"];
            }
            catch (Exception) { }
            return s;
        }

        public void Save()
        {
            var d = new Dictionary<string, object> { { "card", Card }, { "strip", Strip }, { "topMost", TopMost } };
            if (!double.IsNaN(X)) { d["x"] = X; d["y"] = Y; }
            try { File.WriteAllText(FilePath, new JavaScriptSerializer().Serialize(d)); } catch (Exception) { }
        }
    }

    static class Ui
    {
        public static readonly FontFamily Font = new FontFamily("Segoe UI Variable Display, Segoe UI, Microsoft YaHei UI");
        public static readonly Color Claude = C("#E08A6B"), Codex = C("#6FB1FF"), Warn = C("#F5B84B"), Bad = C("#FF6B6B");
        public static readonly Color Text = C("#FFFFFF"), Dim = C("#E2E4EB"), Track = C("#40FFFFFF");

        public static Color C(string hex) { return (Color)ColorConverter.ConvertFromString(hex); }
        public static SolidColorBrush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
        public static Color Level(double pct, Color normal) { return pct >= 90 ? Bad : pct >= 75 ? Warn : normal; }

        public static TextBlock T(string text, double size, Color color, bool bold)
        {
            return new TextBlock
            {
                Text = text, FontSize = size, Foreground = B(color), FontFamily = Font,
                FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, VerticalAlignment = VerticalAlignment.Center
            };
        }

        public static FrameworkElement Bar(double pct, double pace, Color color, double width, double height)
        {
            var c = new Canvas { Width = width, Height = height + 4 };
            var track = new Border { Width = width, Height = height, CornerRadius = new CornerRadius(height / 2), Background = B(Track) };
            Canvas.SetTop(track, 2); c.Children.Add(track);
            if (pct > 0)
            {
                var light = Color.FromRgb((byte)Math.Min(255, color.R + 25), (byte)Math.Min(255, color.G + 25), (byte)Math.Min(255, color.B + 25));
                var fill = new Border
                {
                    Width = Math.Max(height, width * Math.Min(100, pct) / 100), Height = height, CornerRadius = new CornerRadius(height / 2),
                    Background = new LinearGradientBrush(color, light, 0)
                };
                Canvas.SetTop(fill, 2); c.Children.Add(fill);
            }
            if (pace > 0.01 && pace < 0.99)
            {
                var tick = new Rectangle { Width = 2, Height = height + 4, RadiusX = 1, RadiusY = 1, Fill = B(Text), Opacity = 0.75 };
                Canvas.SetLeft(tick, width * pace - 1); c.Children.Add(tick);
            }
            return c;
        }

        public static string Left(LimitWindow w, DateTime now)
        {
            if (w.ResetsAt == null) return string.IsNullOrEmpty(w.ResetText) ? "Not started yet" : "Resets " + w.ResetText;
            TimeSpan t = w.ResetsAt.Value - now;
            if (t.TotalSeconds <= 0) return "Just reset, updating soon";
            if (t.TotalDays >= 1) return "Resets in " + (int)t.TotalDays + "d " + t.Hours + "h";
            if (t.TotalHours >= 1) return "Resets in " + (int)t.TotalHours + "h " + t.Minutes + "m";
            return "Resets in " + Math.Max(1, (int)Math.Ceiling(t.TotalMinutes)) + "m";
        }

        public static double Pace(LimitWindow w, DateTime now)
        {
            if (w.ResetsAt == null || w.Minutes <= 0) return 0;
            return Math.Max(0, Math.Min(1, 1 - (w.ResetsAt.Value - now).TotalMinutes / w.Minutes));
        }

        public static string Ago(DateTime at, DateTime now)
        {
            double m = (now - at).TotalMinutes;
            return m < 1 ? "Just now" : m < 60 ? (int)m + "m ago" : (int)(m / 60) + "h ago";
        }
    }

    static class Native
    {
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindow(string c, string n);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr p, IntPtr a, string c, string n);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int ht, uint f);
        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr h, int i, int v);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
        [DllImport("user32.dll")] public static extern bool DestroyIcon(IntPtr h);
        [StructLayout(LayoutKind.Sequential)] struct LASTINPUT { public uint Size, Time; }
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUT i);

        public delegate void WinEvent(IntPtr hook, uint ev, IntPtr h, int obj, int child, uint thread, uint time);
        [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, WinEvent f, uint pid, uint tid, uint flags);
        [DllImport("kernel32.dll")] static extern bool SetProcessWorkingSetSize(IntPtr p, IntPtr min, IntPtr max);

        // Hand memory that is no longer needed back to Windows.
        public static void Trim()
        {
            GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
            using (var p = Process.GetCurrentProcess()) SetProcessWorkingSetSize(p.Handle, new IntPtr(-1), new IntPtr(-1));
        }

        public static bool IsDesktop(IntPtr h)
        {
            var name = new System.Text.StringBuilder(64); GetClassName(h, name, 64);
            return name.ToString() == "Progman" || name.ToString() == "WorkerW";
        }

        public static double IdleMinutes()
        {
            var i = new LASTINPUT(); i.Size = (uint)Marshal.SizeOf(i);
            return GetLastInputInfo(ref i) ? unchecked((uint)Environment.TickCount - i.Time) / 60000.0 : 0;
        }

        // Keep a window off Alt+Tab and stop it taking focus.
        public static void Quiet(Window w)
        {
            IntPtr h = new WindowInteropHelper(w).Handle;
            SetWindowLong(h, -20, GetWindowLong(h, -20) | 0x80 | 0x08000000);
        }

        public static bool FullScreenApp()
        {
            IntPtr h = GetForegroundWindow(); RECT r;
            if (h == IntPtr.Zero || !GetWindowRect(h, out r)) return false;
            var name = new System.Text.StringBuilder(64); GetClassName(h, name, 64);
            string n = name.ToString();
            if (n == "Progman" || n == "WorkerW" || n.StartsWith("Shell_") || n == "XamlExplorerHostIslandWindow" || n == "Windows.UI.Core.CoreWindow") return false;
            var b = WF.Screen.PrimaryScreen.Bounds;
            return r.L <= b.Left && r.T <= b.Top && r.R >= b.Right && r.B >= b.Bottom;
        }
    }

    public class CardWindow : Window
    {
        const double W = 300;
        readonly StackPanel body = new StackPanel();
        public Action OnRefresh, OnHide, OnMoved, OnMenu;

        public CardWindow()
        {
            Title = "Usage Monitor"; WindowStyle = WindowStyle.None; Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false; SizeToContent = SizeToContent.WidthAndHeight;
            Content = Glass.Pane(body);
            MouseLeftButtonDown += delegate { try { DragMove(); } catch (InvalidOperationException) { } if (OnMoved != null) OnMoved(); };
            MouseRightButtonUp += delegate { if (OnMenu != null) OnMenu(); };
            SourceInitialized += delegate { Native.Quiet(this); Glass.Apply(this); };
        }

        FrameworkElement Btn(string glyph, string tip, Action act)
        {
            var t = new TextBlock { Text = glyph, FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 12, Foreground = Ui.B(Ui.Dim) };
            var b = new Border { Padding = new Thickness(6), Margin = new Thickness(2, 0, 0, 0), CornerRadius = new CornerRadius(6), Background = Brushes.Transparent, Child = t, ToolTip = tip, Cursor = Cursors.Hand };
            b.MouseEnter += delegate { b.Background = Ui.B(Ui.C("#22FFFFFF")); };
            b.MouseLeave += delegate { b.Background = Brushes.Transparent; };
            b.MouseLeftButtonDown += delegate(object o, MouseButtonEventArgs e) { e.Handled = true; if (act != null) act(); };
            return b;
        }

        static DockPanel Row(UIElement left, UIElement right)
        {
            var d = new DockPanel { Width = W, LastChildFill = false };
            DockPanel.SetDock(left, Dock.Left); DockPanel.SetDock(right, Dock.Right);
            d.Children.Add(left); d.Children.Add(right);
            return d;
        }

        public void Render(Snapshot claude, Snapshot codex, bool busy)
        {
            DateTime now = DateTime.Now;
            body.Children.Clear();
            var btns = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, -6, 0) };
            btns.Children.Add(Btn("\uE72C", "Refresh now", OnRefresh));
            btns.Children.Add(Btn("\uE8BB", "Close (Ctrl+Alt+U opens it again)", OnHide));
            body.Children.Add(Row(Ui.T(busy ? "Updating…" : "AI usage", 13, Ui.Dim, false), btns));
            Section("Claude Code", claude, Ui.Claude, now, true);
            body.Children.Add(new Border { Height = 1, Background = Ui.B(Ui.C("#18FFFFFF")), Margin = new Thickness(0, 14, 0, 2) });
            Section("Codex", codex, Ui.Codex, now, false);
        }

        void Section(string name, Snapshot s, Color color, DateTime now, bool isClaude)
        {
            var head = new StackPanel { Orientation = Orientation.Horizontal };
            head.Children.Add(new Ellipse { Width = 9, Height = 9, Fill = Ui.B(color), Margin = new Thickness(0, 1, 8, 0) });
            head.Children.Add(Ui.T(name, 16, Ui.Text, true));
            if (s.Plan != "") { var p = Ui.T(s.Plan, 12, Ui.Dim, false); p.Margin = new Thickness(8, 2, 0, 0); head.Children.Add(p); }
            var row = Row(head, Ui.T(s.State == FetchState.Loading ? (isClaude ? "Loading… about 2 min" : "Loading…") : Ui.Ago(s.At, now), 11, Ui.Dim, false));
            row.Margin = new Thickness(0, 10, 0, 0);
            body.Children.Add(row);

            foreach (var w in s.Windows)
            {
                Color c = Ui.Level(w.Percent, color);
                var label = Ui.T(w.Label, 13, Ui.Text, false);
                var pct = Ui.T(Math.Round(w.Percent) + "%", w.Main ? 22 : 14, w.Percent >= 75 ? c : Ui.Text, true);
                var r = Row(label, pct); r.Margin = new Thickness(0, w.Main ? 8 : 10, 0, 2);
                label.VerticalAlignment = VerticalAlignment.Bottom; label.Margin = new Thickness(0, 0, 0, w.Main ? 3 : 0);
                body.Children.Add(r);
                double pace = Ui.Pace(w, now);
                var bar = Ui.Bar(w.Percent, pace, c, W, w.Main ? 8 : 5);
                bar.ToolTip = "Color = how much you used\nWhite line = how much time has passed (" + Math.Round(pace * 100) + "%)\nColor past the line means you are using it fast";
                body.Children.Add(bar);
                var left = Ui.T(Ui.Left(w, now), 11.5, Ui.Dim, false); left.Margin = new Thickness(0, 3, 0, 0);
                body.Children.Add(left);
            }
            if (isClaude && s.Slow && s.State == FetchState.Ok)
            {
                var f = Ui.T("Updates every 20 min", 11.5, Ui.Dim, false);
                f.Margin = new Thickness(0, 10, 0, 0); f.HorizontalAlignment = HorizontalAlignment.Left;
                f.ToolTip = "Claude reads all your local history before each answer.\nYours is long, so the app asks less often.";
                body.Children.Add(f);
            }
            if (s.State != FetchState.Ok && s.State != FetchState.Loading)
            {
                var msg = Ui.T(s.Message, 12.5, Ui.Warn, false); msg.Margin = new Thickness(0, 8, 0, 0); msg.TextWrapping = TextWrapping.Wrap; msg.MaxWidth = W;
                body.Children.Add(msg);
            }
        }
    }

    public class Controller
    {
        // Gentle on purpose: these are the only two requests this app causes.
        const double ClaudeEvery = 5, CodexEvery = 3, SlowEvery = 20, AfterError = 15;

        readonly Settings cfg = Settings.Load();
        readonly CardWindow card = new CardWindow();
        readonly StripWindow strip = new StripWindow();
        readonly WF.NotifyIcon tray = new WF.NotifyIcon();
        WF.ToolStripMenuItem miCard, miStrip, miTop, miDesk, miStart;
        Snapshot claude = ClaudeSource.Remembered(), codex = new Snapshot();
        DateTime claudeNext = DateTime.MinValue, codexNext = DateTime.MinValue, manualOk = DateTime.MinValue, claudeFrom, codexFrom, peekUntil;
        string drawnCard = "", drawnStrip = "", drawnTray = "";
        Layer layer; bool peek; Native.WinEvent onForeground;
        bool claudeBusy, codexBusy, force;
        IntPtr iconHandle = IntPtr.Zero;

        static string StartupLink { get { return System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Usage Monitor.lnk"); } }

        // At Windows start: look the way it was left, and let the PC settle before the slow Claude check.
        // Opened by hand: always show the card.
        public void Start(bool withWindows)
        {
            if (!withWindows) cfg.Card = true;
            else if (claude.Windows.Count > 0) claudeNext = DateTime.Now.AddMinutes(3);
            card.OnRefresh = Manual; card.OnHide = delegate { ShowCard(false); };
            card.OnMoved = delegate { cfg.X = card.Left; cfg.Y = card.Top; cfg.Save(); };
            strip.OnClick = delegate { Toggle(); };
            card.OnMenu = delegate { tray.ContextMenuStrip.Show(WF.Cursor.Position); };
            strip.OnMenu = delegate { tray.ContextMenuStrip.Show(WF.Cursor.Position); };

            var m = new WF.ContextMenuStrip();
            miCard = Item(m, "Show card  (Ctrl+Alt+U)", delegate { Toggle(); });
            miStrip = Item(m, "Show mini bar on the taskbar", delegate { cfg.Strip = !cfg.Strip; cfg.Save(); });
            m.Items.Add(new WF.ToolStripSeparator());
            miTop = Item(m, "Card on top of everything", delegate { cfg.TopMost = true; cfg.Save(); Place(); });
            miDesk = Item(m, "Card on the desktop only", delegate { cfg.TopMost = false; peek = false; cfg.Save(); Place(); });
            m.Items.Add(new WF.ToolStripSeparator());
            miStart = Item(m, "Start with Windows", delegate { ToggleStartup(); });
            m.Items.Add(new WF.ToolStripSeparator());
            Item(m, "Refresh now", delegate { Manual(); });
            Item(m, "Quit", delegate { tray.Visible = false; Application.Current.Shutdown(); });
            m.Opening += delegate
            {
                miCard.Checked = card.IsVisible; miStrip.Checked = cfg.Strip; miTop.Checked = cfg.TopMost; miDesk.Checked = !cfg.TopMost; miStart.Checked = File.Exists(StartupLink);
            };
            tray.ContextMenuStrip = m;
            tray.MouseClick += delegate(object o, WF.MouseEventArgs e) { if (e.Button == WF.MouseButtons.Left) Toggle(); };

            layer = new Layer(card);
            RenderAll();
            tray.Visible = true;
            // Opening the app a second time opens or closes the card.
            var d = Dispatcher.CurrentDispatcher;
            ThreadPool.RegisterWaitForSingleObject(Program.Toggle, delegate { d.BeginInvoke(new Action(delegate { Toggle(); })); }, null, -1, false);
            if (cfg.Card) { if (!withWindows) Peek(); ShowCard(true); }
            Glass.Hotkey(card, delegate { Toggle(); });
            // Switching apps is when the taskbar changes, so that is when to look. In between the app sleeps.
            Taskbar.Changed = delegate { d.BeginInvoke(new Action(DockStrip)); };
            var later = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1.2) };
            later.Tick += delegate { later.Stop(); Sink(); Taskbar.Poke(); DockStrip(); };
            onForeground = delegate { Sink(); DockStrip(); later.Stop(); later.Start(); };
            Native.SetWinEventHook(3, 3, IntPtr.Zero, onForeground, 0, 0, 0);
            var trim = new DispatcherTimer { Interval = TimeSpan.FromSeconds(12) };
            trim.Tick += delegate { trim.Stop(); Native.Trim(); };
            trim.Start();
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            t.Tick += delegate { Tick(); };
            t.Start();
            Tick();
        }

        static WF.ToolStripMenuItem Item(WF.ContextMenuStrip m, string text, EventHandler h)
        {
            var i = new WF.ToolStripMenuItem(text); i.Click += h; m.Items.Add(i); return i;
        }

        void Place() { if (cfg.TopMost || peek) layer.OnTop(); else layer.OnDesktop(); }
        void Peek() { peek = !cfg.TopMost; peekUntil = DateTime.Now.AddSeconds(10); }

        // On the desktop layer, opening the card brings it to the front for a moment, then it goes back.
        void Toggle()
        {
            if (cfg.TopMost) { ShowCard(!card.IsVisible); return; }
            if (card.IsVisible && peek) { peek = false; Place(); }
            else if (card.IsVisible && !layer.Covered()) ShowCard(false);
            else { Peek(); ShowCard(true); }
        }

        void Sink() { if (!cfg.TopMost && !peek && card.IsVisible) layer.OnDesktop(); }
        void DockStrip() { strip.Dock(cfg.Strip && !Native.FullScreenApp()); }

        void ShowCard(bool on)
        {
            if (on)
            {
                drawnCard = ""; card.Show(); DrawCard(); Place(); card.UpdateLayout();
                Rect a = SystemParameters.WorkArea;
                bool off = double.IsNaN(cfg.X)
                    || cfg.X < SystemParameters.VirtualScreenLeft - 20 || cfg.X > SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 80
                    || cfg.Y < SystemParameters.VirtualScreenTop - 20 || cfg.Y > SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - 80;
                card.Left = off ? a.Right - card.ActualWidth - 12 : cfg.X;
                card.Top = off ? a.Bottom - card.ActualHeight - 12 : cfg.Y;
            }
            else { peek = false; card.Hide(); }
            cfg.Card = on; cfg.Save();
        }

        void Manual()
        {
            if (DateTime.Now < manualOk) return;      // at most one manual refresh a minute
            manualOk = DateTime.Now.AddMinutes(1);
            claudeNext = codexNext = DateTime.MinValue; force = true;
            Tick();
            force = false;
        }

        static void Link(string file, string args)
        {
            string exe = Assembly.GetExecutingAssembly().Location;
            dynamic sh = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic l = sh.CreateShortcut(file);
            l.TargetPath = exe; l.Arguments = args; l.WorkingDirectory = System.IO.Path.GetDirectoryName(exe); l.Description = "AI usage: Claude and Codex"; l.Save();
        }

        // Desktop icon and start with Windows. Writes what it did to install.txt.
        public static int Install()
        {
            string desk = System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Usage Monitor.lnk"), o;
            try { Link(desk, ""); Link(StartupLink, "--startup"); o = "desktop " + File.Exists(desk) + "  " + desk + "\r\nstartup " + File.Exists(StartupLink) + "  " + StartupLink; }
            catch (Exception e) { o = "failed: " + e.Message; }
            File.WriteAllText(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "install.txt"), o);
            return 0;
        }

        void ToggleStartup()
        {
            try
            {
                if (File.Exists(StartupLink)) { File.Delete(StartupLink); return; }
                Link(StartupLink, "--startup");
            }
            catch (Exception e) { MessageBox.Show("Could not change the startup setting: " + e.Message); }
        }

        DateTime Next(Snapshot s, double normal)
        {
            DateTime now = DateTime.Now, n;
            if (s.State != FetchState.Ok) return now.AddMinutes(AfterError);
            n = now.AddMinutes(s.Slow ? SlowEvery : normal);
            foreach (var w in s.Windows)
                if (w.ResetsAt != null && w.ResetsAt.Value > now && w.ResetsAt.Value.AddSeconds(30) < n) n = w.ResetsAt.Value.AddSeconds(30);
            return n;
        }

        // Keep the last good numbers on screen when one refresh fails.
        static Snapshot Merge(Snapshot old, Snapshot fresh)
        {
            if (fresh.State == FetchState.Error && old.Windows.Count > 0) { fresh.Windows = old.Windows; fresh.Plan = old.Plan; fresh.At = old.At; }
            return fresh;
        }

        void Fetch(Func<Snapshot> get, Action<Snapshot> done)
        {
            var d = Dispatcher.CurrentDispatcher;
            var th = new Thread(delegate()
            {
                Snapshot s;
                try { s = get(); } catch (Exception e) { s = new Snapshot { State = FetchState.Error, Message = "Could not read: " + e.Message, At = DateTime.Now }; }
                d.BeginInvoke(new Action(delegate { done(s); RenderAll(); Native.Trim(); }));
            });
            th.IsBackground = true; th.Start();
        }

        void Tick()
        {
            DateTime now = DateTime.Now;
            // Nobody is looking when the PC has been left alone, so nothing is checked until someone is back.
            bool here = Native.IdleMinutes() < 10;
            if (here && !claudeBusy && now >= claudeNext)
            {
                if (force || Activity.Worth(claude, claudeFrom, Activity.Claude, now))
                {
                    claudeBusy = true; claudeFrom = now;
                    Fetch(ClaudeSource.Fetch, delegate(Snapshot s) { claudeBusy = false; claude = Merge(claude, s); ClaudeSource.Remember(s); claudeNext = Next(s, ClaudeEvery); });
                }
                else claudeNext = now.AddMinutes(ClaudeEvery);
            }
            if (here && !codexBusy && now >= codexNext)
            {
                if (force || Activity.Worth(codex, codexFrom, Activity.Codex, now))
                {
                    codexBusy = true; codexFrom = now;
                    Fetch(CodexSource.Fetch, delegate(Snapshot s) { codexBusy = false; codex = Merge(codex, s); codexNext = Next(s, CodexEvery); });
                }
                else codexNext = now.AddMinutes(CodexEvery);
            }
            if (peek && card.IsMouseOver) peekUntil = now.AddSeconds(4);
            if (peek && now > peekUntil) { peek = false; Place(); }
            RenderAll();
            Sink();
            DockStrip();
        }

        // Everything a window shows, as text. Windows are only redrawn when this changes.
        static string Look(Snapshot s, bool ago)
        {
            DateTime now = DateTime.Now;
            return s.State + s.Message + s.Plan + s.Slow + (ago ? Ui.Ago(s.At, now) : "") + string.Join("|", s.Windows.Select(w => w.Label + Math.Round(w.Percent) + Ui.Left(w, now)).ToArray());
        }

        void DrawCard()
        {
            string look = Look(claude, true) + Look(codex, true) + (claudeBusy || codexBusy);
            if (!card.IsVisible || look == drawnCard) return;
            drawnCard = look; card.Render(claude, codex, claudeBusy || codexBusy);
        }

        void RenderAll()
        {
            DrawCard();
            string look = Look(claude, false) + Look(codex, false);
            if (cfg.Strip && look != drawnStrip) { drawnStrip = look; strip.Render(claude, codex); }
            string tip = Line("Claude", claude) + "\n" + Line("Codex", codex);
            if (tip == drawnTray) return;
            drawnTray = tip;
            tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;
            DrawTray();
        }

        static string Line(string n, Snapshot s)
        {
            var p = s.Windows.Where(w => w.Main).Select(w => w.Short + " " + Math.Round(w.Percent) + "%").ToArray();
            return n + "  " + (p.Length > 0 ? string.Join("  ", p) : s.State == FetchState.NeedLogin ? "not signed in" : "…");
        }

        // Two small columns: Claude on the left, Codex on the right, each as full as its tightest limit.
        void DrawTray()
        {
            using (var bmp = new GDI.Bitmap(32, 32))
            using (var g = GDI.Graphics.FromImage(bmp))
            {
                Column(g, 3, claude, Ui.Claude); Column(g, 18, codex, Ui.Codex);
                IntPtr h = bmp.GetHicon();
                tray.Icon = GDI.Icon.FromHandle(h);
                if (iconHandle != IntPtr.Zero) Native.DestroyIcon(iconHandle);
                iconHandle = h;
            }
        }

        static void Column(GDI.Graphics g, int x, Snapshot s, Color c)
        {
            double pct = s.Windows.Where(w => w.Main).Select(w => w.Percent).DefaultIfEmpty(0).Max();
            Color k = Ui.Level(pct, c);
            using (var bg = new GDI.SolidBrush(GDI.Color.FromArgb(110, 150, 150, 160))) g.FillRectangle(bg, x, 2, 11, 28);
            int h = (int)Math.Round(28 * Math.Min(100, pct) / 100);
            using (var f = new GDI.SolidBrush(GDI.Color.FromArgb(k.R, k.G, k.B))) g.FillRectangle(f, x, 30 - h, 11, h);
        }
    }

    public static class Program
    {
        public static readonly EventWaitHandle Toggle = new EventWaitHandle(false, EventResetMode.AutoReset, "UsageMonitor.Toggle");

        [STAThread]
        public static int Main(string[] args)
        {
            if (args.Length == 2 && args[0] == "--glass") return Glass.Demo(args[1]);
            if (args.Length == 1 && args[0] == "--test") return Tests.Run();
            if (args.Length == 1 && args[0] == "--install") return Controller.Install();
            if (args.Length == 1 && args[0] == "--check") return Check();
            if (args.Length == 1 && args[0] == "--bar") return Bar();
            if (args.Length == 2 && args[0] == "--barshot") { StripWindow.Samples(args[1]); return 0; }
            bool first;
            using (var mutex = new Mutex(true, "UsageMonitor.SingleInstance", out first))
            {
                if (!first) { if (args.Length == 0) Toggle.Set(); return 0; }
                if (Environment.GetEnvironmentVariable("UM_GPU") == null) RenderOptions.ProcessRenderMode = RenderMode.SoftwareOnly;    // a still picture needs no graphics memory
                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                var c = new Controller();
                app.Startup += delegate { c.Start(args.Length == 1 && args[0] == "--startup"); };
                return app.Run();
            }
        }

        // Writes the free taskbar space the app sees to bar.txt.
        static int Bar()
        {
            string o;
            var t = Stopwatch.StartNew();
            try { var b = Taskbar.Read(); o = b == null ? "no answer" : "top " + b.Top + " height " + b.Height + " gaps " + string.Join(" ", b.Gaps.Select(g => g[0] + "-" + g[1]).ToArray()); }
            catch (Exception e) { o = e.ToString(); }
            File.WriteAllText(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "bar.txt"), o + "\r\n" + t.ElapsedMilliseconds + " ms, full screen app: " + Native.FullScreenApp());
            return 0;
        }

        // Reads both sources once and writes what came back to check.txt.
        static int Check()
        {
            var o = new List<string>();
            foreach (var get in new Func<Snapshot>[] { ClaudeSource.Fetch, CodexSource.Fetch })
            {
                var t = Stopwatch.StartNew(); var s = get();
                o.Add(s.State + "  " + s.Message + "  (" + t.ElapsedMilliseconds + " ms)");
                foreach (var w in s.Windows) o.Add("   " + w.Label + "  " + w.Percent + "%  reset " + w.ResetsAt);
            }
            o.Add("raw: " + ClaudeSource.LastText);
            File.WriteAllLines(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "check.txt"), o);
            return 0;
        }
    }
}
