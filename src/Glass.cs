using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using GDI = System.Drawing;

namespace UsageMonitor
{
    // Live blurred glass behind the card, with light rims drawn on top.
    static class Glass
    {
        const double Radius = 8;    // the corner size Windows 11 cuts the blur to
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int a, ref int v, int n);

        [StructLayout(LayoutKind.Sequential)] struct Accent { public int State, Flags; public uint Color; public int Anim; }
        [StructLayout(LayoutKind.Sequential)] struct AttrData { public int Attr; public IntPtr Data; public int Size; }
        [StructLayout(LayoutKind.Sequential)] struct Margins { public int L, R, T, B; }
        [DllImport("user32.dll")] static extern int SetWindowCompositionAttribute(IntPtr h, ref AttrData d);
        [DllImport("dwmapi.dll")] static extern int DwmExtendFrameIntoClientArea(IntPtr h, ref Margins m);
        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr h, int id, uint mod, uint vk);

        public static void Apply(Window w)
        {
            IntPtr h = new WindowInteropHelper(w).Handle;
            HwndSource.FromHwnd(h).CompositionTarget.BackgroundColor = Colors.Transparent;
            var m = new Margins { L = -1, R = -1, T = -1, B = -1 };
            DwmExtendFrameIntoClientArea(h, ref m);
            int round = 2; DwmSetWindowAttribute(h, 33, ref round, 4);
            // 4 = acrylic blur; color is AABBGGRR, a light dark tint so white text stays readable
            var a = new Accent { State = 4, Flags = 0, Color = 0x8C261C16 };
            IntPtr p = Marshal.AllocHGlobal(Marshal.SizeOf(a));
            try
            {
                Marshal.StructureToPtr(a, p, false);
                var d = new AttrData { Attr = 19, Data = p, Size = Marshal.SizeOf(a) };
                SetWindowCompositionAttribute(h, ref d);
            }
            finally { Marshal.FreeHGlobal(p); }
        }

        static LinearGradientBrush Grad(double angle, params object[] stops)
        {
            var g = new GradientStopCollection();
            for (int i = 0; i < stops.Length; i += 2) g.Add(new GradientStop(Ui.C((string)stops[i]), Convert.ToDouble(stops[i + 1])));
            return new LinearGradientBrush(g, angle);
        }

        public static FrameworkElement Pane(UIElement body)
        {
            var g = new Grid();
            // body of the glass: brighter at the top, a soft glow coming back up from the bottom
            g.Children.Add(new Border { CornerRadius = new CornerRadius(Radius), Background = Grad(90, "#2EFFFFFF", 0, "#0DFFFFFF", 0.22, "#05FFFFFF", 0.6, "#1FFFFFFF", 1) });
            // light caught in the top-left corner
            g.Children.Add(new Border
            {
                CornerRadius = new CornerRadius(Radius),
                Background = new RadialGradientBrush(Ui.C("#38FFFFFF"), Ui.C("#00FFFFFF")) { Center = new Point(0.12, 0), GradientOrigin = new Point(0.12, 0), RadiusX = 0.75, RadiusY = 0.45 }
            });
            // thick edge: a wide soft rim inside a thin bright one
            g.Children.Add(new Border { CornerRadius = new CornerRadius(Radius - 1), Margin = new Thickness(1), BorderThickness = new Thickness(4), BorderBrush = Grad(55, "#40FFFFFF", 0, "#08FFFFFF", 0.35, "#08FFFFFF", 0.65, "#33FFFFFF", 1) });
            g.Children.Add(new Border { CornerRadius = new CornerRadius(Radius), BorderThickness = new Thickness(1.4), BorderBrush = Grad(55, "#E6FFFFFF", 0, "#4DFFFFFF", 0.3, "#40FFFFFF", 0.7, "#B3FFFFFF", 1) });
            g.Children.Add(new Border { Padding = new Thickness(22, 16, 22, 18), Child = body, Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 5, ShadowDepth = 0, Opacity = 0.55 } });
            return g;
        }

        public static void Hotkey(Window w, Action act)
        {
            IntPtr h = new WindowInteropHelper(w).EnsureHandle();
            if (!RegisterHotKey(h, 1, 0x4003, 0x55)) return;    // Ctrl+Alt+U, no auto-repeat
            HwndSource.FromHwnd(h).AddHook(delegate(IntPtr hw, int msg, IntPtr wp, IntPtr lp, ref bool handled)
            {
                if (msg == 0x0312 && wp.ToInt32() == 1) { handled = true; act(); }
                return IntPtr.Zero;
            });
        }

        // Design check: sample numbers over a colorful and over a white background, saved as pictures.
        public static int Demo(string dir)
        {
            Directory.CreateDirectory(dir);
            var now = DateTime.Now;
            var a = new Snapshot { State = FetchState.Ok, At = now };
            a.Windows.Add(new LimitWindow { Label = "5-hour", Percent = 82, Minutes = 300, Main = true, ResetsAt = now.AddMinutes(95) });
            a.Windows.Add(new LimitWindow { Label = "Weekly", Percent = 58, Minutes = 10080, Main = true, ResetsAt = now.AddHours(38) });
            a.Windows.Add(new LimitWindow { Label = "Weekly \u00b7 Fable", Percent = 4, Minutes = 10080, ResetsAt = now.AddHours(38) });
            var b = new Snapshot { State = FetchState.Ok, At = now.AddMinutes(-2), Plan = "Pro Lite" };
            b.Windows.Add(new LimitWindow { Label = "Weekly", Percent = 35, Minutes = 10080, Main = true, ResetsAt = now.AddDays(4.3) });

            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var r = SystemParameters.WorkArea;
            var back = new Window { WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, ShowActivated = false, Topmost = true, Width = 440, Height = 520, Left = r.Right - 460, Top = r.Bottom - 540 };
            back.Background = Grad(35, "#FF1B3BFF", 0, "#FF1B3BFF", 0.2, "#FFFF7A3D", 0.21, "#FFFF7A3D", 0.4, "#FF0B0B12", 0.41, "#FF0B0B12", 0.6, "#FF19C7A5", 0.61, "#FF19C7A5", 0.8, "#FFFFFFFF", 0.81, "#FFFFFFFF", 1);
            var c = new CardWindow { Topmost = true, Left = r.Right - 412, Top = r.Bottom - 500 };
            int step = 0;
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            t.Tick += delegate
            {
                using (var bmp = new GDI.Bitmap(440, 520))
                using (var g = GDI.Graphics.FromImage(bmp))
                {
                    g.CopyFromScreen((int)back.Left, (int)back.Top, 0, 0, bmp.Size);
                    bmp.Save(Path.Combine(dir, step == 0 ? "glass-color.png" : "glass-white.png"));
                }
                if (step++ == 0) back.Background = Brushes.White; else app.Shutdown();
            };
            app.Startup += delegate { back.Show(); c.Render(a, b, false); c.Show(); t.Start(); };
            app.Run();
            return 0;
        }
    }
}
