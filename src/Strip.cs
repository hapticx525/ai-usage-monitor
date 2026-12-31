using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;

namespace UsageMonitor
{
    // The mini bar on the taskbar. It only ever sits in an empty gap: it shrinks when the gap is small
    // and hides when there is none, so it never covers an app icon.
    public class StripWindow : Window
    {
        const int Edge = 6;     // space kept free on both sides, in pixels
        readonly StackPanel full = Row(), small = Row();
        readonly Border pane;
        public Action OnClick, OnMenu;

        static StackPanel Row() { return new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; }

        public StripWindow()
        {
            Title = "Usage Monitor strip"; WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = Brushes.Transparent;
            ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false; Topmost = true; SizeToContent = SizeToContent.WidthAndHeight;
            Left = -5000;       // placed by Dock before anyone sees it
            pane = new Border { Height = 38, CornerRadius = new CornerRadius(8), Padding = new Thickness(9, 0, 9, 0), BorderThickness = new Thickness(1), Child = full, Cursor = Cursors.Hand };
            Paint(false);
            TextOptions.SetTextFormattingMode(pane, TextFormattingMode.Display);    // sharp at this small size
            pane.UseLayoutRounding = true;
            Content = pane;
            MouseEnter += delegate { Paint(true); };
            MouseLeave += delegate { Paint(false); };
            MouseLeftButtonUp += delegate { if (OnClick != null) OnClick(); };
            MouseRightButtonUp += delegate { if (OnMenu != null) OnMenu(); };
            SourceInitialized += delegate { Native.Quiet(this); };
        }

        void Paint(bool hover)
        {
            // Clear glass on a dark taskbar; on a light one it needs a dark base so the white text can be read.
            object light = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0);
            pane.Background = light is int && (int)light == 1 ? (Brush)Ui.B(Ui.C(hover ? "#F0383A44" : "#E02A2C35"))
                : new LinearGradientBrush(Ui.C(hover ? "#40FFFFFF" : "#26FFFFFF"), Ui.C(hover ? "#22FFFFFF" : "#0FFFFFFF"), 90);
            pane.BorderBrush = new LinearGradientBrush(Ui.C("#59FFFFFF"), Ui.C("#1AFFFFFF"), 90);
        }

        public void Render(Snapshot claude, Snapshot codex)
        {
            full.Children.Clear(); small.Children.Clear();
            Part("Claude", claude, Ui.Claude);
            full.Children.Add(Line(9)); small.Children.Add(Line(7));
            Part("Codex", codex, Ui.Codex);
        }

        // Hover text goes above the taskbar, not over the bar itself.
        static void Tip(FrameworkElement e, string text)
        {
            e.ToolTip = text;
            ToolTipService.SetPlacement(e, System.Windows.Controls.Primitives.PlacementMode.Top);
            ToolTipService.SetVerticalOffset(e, -14);
        }

        // Design check: both sizes with sample numbers.
        public static void Samples(string dir)
        {
            var now = DateTime.Now;
            var a = new Snapshot { State = FetchState.Ok, At = now }; var b = new Snapshot { State = FetchState.Ok, At = now };
            a.Windows.Add(new LimitWindow { Label = "5-hour", Short = "5h", Percent = 82, Main = true }); a.Windows.Add(new LimitWindow { Label = "Weekly", Short = "Wk", Percent = 60, Main = true });
            b.Windows.Add(new LimitWindow { Label = "Weekly", Short = "Wk", Percent = 36, Main = true });
            foreach (bool sm in new[] { false, true })
            {
                var w = new StripWindow(); w.Render(a, b); w.pane.Child = sm ? w.small : w.full; w.Content = null;
                var back = new Border { Background = Ui.B(Ui.C("#0B1220")), Padding = new Thickness(6, 5, 6, 5), Child = w.pane };
                back.Measure(new Size(1000, 100)); back.Arrange(new Rect(back.DesiredSize)); back.UpdateLayout();
                var r = new System.Windows.Media.Imaging.RenderTargetBitmap((int)(back.ActualWidth * 3), (int)(back.ActualHeight * 3), 288, 288, PixelFormats.Pbgra32); r.Render(back);
                var p = new System.Windows.Media.Imaging.PngBitmapEncoder(); p.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(r));
                using (var f = System.IO.File.Create(System.IO.Path.Combine(dir, sm ? "bar-small.png" : "bar-full.png"))) p.Save(f);
            }
        }

        static Border Line(double gap) { return new Border { Width = 1, Height = 18, Background = Ui.B(Ui.C("#38FFFFFF")), Margin = new Thickness(gap, 0, gap, 0) }; }

        void Part(string name, Snapshot s, Color color)
        {
            var ws = s.Windows.Where(x => x.Main).Take(2).ToList();
            for (int i = 0; i < ws.Count; i++)
            {
                var w = ws[i];
                Color c = Ui.Level(w.Percent, color);
                string pct = Math.Round(w.Percent) + "%", tip = name + " · " + w.Label + ": " + pct + " used\n" + Ui.Left(w, DateTime.Now);

                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0), MinWidth = 25 };
                text.Children.Add(Ui.T(pct, 12, w.Percent >= 75 ? c : Ui.Text, true));
                var l = Ui.T(w.Short == "Wk" ? "7d" : w.Short, 10, Ui.Dim, false); l.Margin = new Thickness(0, -1, 0, 0); text.Children.Add(l);
                var item = Row(); Tip(item, tip); item.Background = Brushes.Transparent; item.Margin = new Thickness(i > 0 ? 9 : 0, 0, 0, 0);
                item.Children.Add(Ring(22, 3.5, w.Percent, c, null)); item.Children.Add(text);
                full.Children.Add(item);

                var r = Ring(28, 3, w.Percent, c, Math.Round(w.Percent).ToString()); Tip(r, tip); r.Margin = new Thickness(i > 0 ? 5 : 0, 0, 0, 0);
                small.Children.Add(r);
            }
            if (ws.Count > 0) return;
            foreach (var p in new[] { full, small })
            {
                var g = Row(); Tip(g, name + (s.State == FetchState.Loading ? ": loading, about 2 min" : ": " + s.Message)); g.Background = Brushes.Transparent;
                g.Children.Add(Ring(22, 3.5, 0, color, null));
                var t = Ui.T(s.State == FetchState.Loading ? "…" : s.State == FetchState.NeedLogin ? "Sign in" : "No data", 11, Ui.Dim, false); t.Margin = new Thickness(6, 0, 0, 0);
                g.Children.Add(t); p.Children.Add(g);
            }
        }

        static FrameworkElement Ring(double size, double stroke, double pct, Color color, string inside)
        {
            var g = new Grid { Width = size, Height = size, Background = Brushes.Transparent };
            // the empty part keeps a hint of the brand color, so Claude and Codex are easy to tell apart
            g.Children.Add(new Ellipse { StrokeThickness = stroke, Stroke = Ui.B(Color.FromArgb(70, color.R, color.G, color.B)) });
            double f = Math.Max(0, Math.Min(1, pct / 100)), r = (size - stroke) / 2, m = size / 2;
            if (f >= 0.995) g.Children.Add(new Ellipse { StrokeThickness = stroke, Stroke = Ui.B(color) });
            else if (f > 0)
            {
                double a = Math.PI * 2 * f;
                var fig = new PathFigure { StartPoint = new Point(m, m - r) };
                fig.Segments.Add(new ArcSegment(new Point(m + r * Math.Sin(a), m - r * Math.Cos(a)), new Size(r, r), 0, f > 0.5, SweepDirection.Clockwise, true));
                g.Children.Add(new Path { Data = new PathGeometry(new[] { fig }), Stroke = Ui.B(color), StrokeThickness = stroke, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
            }
            if (inside != null) { var t = Ui.T(inside, inside.Length > 2 ? 9 : 10.5, Ui.Text, true); t.HorizontalAlignment = HorizontalAlignment.Center; g.Children.Add(t); }
            return g;
        }

        // Picks a gap and a size. Returns null when nothing fits. All numbers are screen pixels.
        public static int? Place(IList<int[]> gaps, int fullWidth, int smallWidth, out bool useSmall)
        {
            useSmall = false;
            foreach (int[] g in gaps)       // best gap first: the one beside the clock
            {
                int room = g[1] - g[0] - 2 * Edge;
                if (room >= fullWidth) return g[1] - Edge - fullWidth;
                if (room >= smallWidth) { useSmall = true; return g[1] - Edge - smallWidth; }
            }
            return null;
        }

        public void Dock(bool wanted)
        {
            if (wanted) Taskbar.Scan();
            var bar = Taskbar.Current;
            if (!wanted || bar == null) { if (IsVisible) Hide(); return; }
            var src = PresentationSource.FromVisual(this);
            double k = src == null ? 1 : src.CompositionTarget.TransformToDevice.M11;
            double pad = pane.Padding.Left + pane.Padding.Right + 2;
            full.Measure(new Size(5000, 100)); small.Measure(new Size(5000, 100));
            bool s;
            int fw = (int)Math.Ceiling((full.DesiredSize.Width + pad) * k), sw = (int)Math.Ceiling((small.DesiredSize.Width + pad) * k);
            int? x = Place(bar.Gaps, fw, sw, out s);
            if (x == null) { if (IsVisible) Hide(); return; }
            var want = s ? small : full;
            if (pane.Child != want) pane.Child = want;
            if (!IsVisible) Show();
            // HWND_TOPMOST, no resize, no activate
            Native.SetWindowPos(new WindowInteropHelper(this).Handle, new IntPtr(-1), x.Value, bar.Top + (bar.Height - (int)Math.Round(pane.Height * k)) / 2, 0, 0, 0x0001 | 0x0010);
        }
    }

    // Finds the empty parts of the main taskbar. Only positions are read, never app names.
    public class Taskbar
    {
        public int Top, Height;
        public List<int[]> Gaps = new List<int[]>();
        string Key { get { return Top + ":" + string.Join(",", Gaps.Select(g => g[0] + "-" + g[1]).ToArray()); } }
        public static volatile Taskbar Current;
        public static Action Changed;
        static int busy; static DateTime next, last;

        // Look again soon, but never more than once a second.
        public static void Poke() { next = last.AddSeconds(1); }

        public static void Scan()
        {
            if (DateTime.Now < next || Interlocked.Exchange(ref busy, 1) == 1) return;
            last = DateTime.Now; next = last.AddSeconds(30);
            var th = new Thread(delegate()
            {
                try
                {
                    var was = Current; var now = Read();
                    if (now != null) { Current = now; if (was == null || was.Key != now.Key) { var c = Changed; if (c != null) c(); } }
                }
                catch (Exception) { }
                finally { busy = 0; }
            });
            th.SetApartmentState(ApartmentState.MTA); th.IsBackground = true; th.Start();
        }

        public static Taskbar Read()
        {
            IntPtr h = Native.FindWindow("Shell_TrayWnd", null);
            Native.RECT b, t;
            if (h == IntPtr.Zero || !Native.GetWindowRect(h, out b)) return null;
            var used = new List<int[]>();
            IntPtr tray = Native.FindWindowEx(h, IntPtr.Zero, "TrayNotifyWnd", null);
            int clock = b.R;
            if (tray != IntPtr.Zero && Native.GetWindowRect(tray, out t) && t.R > t.L) { clock = t.L; used.Add(new[] { t.L, t.R }); }
            var cache = new CacheRequest { AutomationElementMode = AutomationElementMode.None };
            cache.Add(AutomationElement.BoundingRectangleProperty);
            AutomationElement root = AutomationElement.FromHandle(h);     // must come before the cache is active
            using (cache.Activate())
                foreach (AutomationElement e in root.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)))
                {
                    Rect r = e.Cached.BoundingRectangle;
                    if (!r.IsEmpty && r.Width > 0) used.Add(new[] { (int)r.Left, (int)Math.Ceiling(r.Right) });
                }
            if (used.Count < 2) return null;    // the taskbar did not answer; keep what we knew
            return new Taskbar { Top = b.T, Height = b.B - b.T, Gaps = Free(used, b.L, b.R, clock) };
        }

        // The gap beside the clock comes first, then the others from wide to narrow.
        public static List<int[]> Free(List<int[]> used, int left, int right, int clock)
        {
            var gaps = new List<int[]>(); int at = left;
            foreach (int[] u in used.OrderBy(x => x[0]))
            {
                if (u[0] > at) gaps.Add(new[] { at, u[0] });
                at = Math.Max(at, u[1]);
            }
            if (right > at) gaps.Add(new[] { at, right });
            return gaps.OrderByDescending(g => g[1] == clock).ThenByDescending(g => g[1] - g[0]).ToList();
        }
    }
}
