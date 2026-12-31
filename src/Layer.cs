using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace UsageMonitor
{
    // Decides what the card sits above: everything, or only the desktop.
    public class Layer
    {
        [StructLayout(LayoutKind.Sequential)] struct POS { public IntPtr Hwnd, After; public int X, Y, W, H; public uint Flags; }
        [StructLayout(LayoutKind.Sequential)] struct PT { public int X, Y; }
        delegate bool Each(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(Each f, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(PT p);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint f);
        static readonly IntPtr Bottom = new IntPtr(1);

        readonly Window w; readonly IntPtr h;
        bool desktop; IntPtr after = Bottom;

        public Layer(Window window)
        {
            w = window; h = new WindowInteropHelper(w).EnsureHandle();
            HwndSource.FromHwnd(h).AddHook(delegate(IntPtr hw, int msg, IntPtr wp, IntPtr lp, ref bool handled)
            {
                // Windows or a drag may try to raise the card; on the desktop layer it stays where it belongs.
                if (msg == 0x46 && desktop)
                {
                    var p = (POS)Marshal.PtrToStructure(lp, typeof(POS));
                    if ((p.Flags & 4) == 0) { p.After = after; Marshal.StructureToPtr(p, lp, false); }
                }
                return IntPtr.Zero;
            });
        }

        public void OnTop() { desktop = false; w.Topmost = true; }

        // Behind every app and directly above the desktop, also after "show desktop" (Win+D) has raised the desktop.
        public void OnDesktop()
        {
            if (w.Topmost) { desktop = false; w.Topmost = false; }
            IntPtr above = IntPtr.Zero, desk = IntPtr.Zero;
            EnumWindows(delegate(IntPtr x, IntPtr l)
            {
                Native.RECT r;
                if (IsWindowVisible(x) && Native.IsDesktop(x) && Native.GetWindowRect(x, out r) && r.R - r.L >= SystemParameters.PrimaryScreenWidth) { desk = x; return false; }
                above = x; return true;
            }, IntPtr.Zero);
            desktop = true;
            if (above == h) return;         // already in place
            after = desk == IntPtr.Zero || above == IntPtr.Zero ? Bottom : above;
            Native.SetWindowPos(h, after, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
        }

        // True when another window hides part of the card.
        public bool Covered()
        {
            Native.RECT r; if (!Native.GetWindowRect(h, out r)) return false;
            int mx = (r.L + r.R) / 2, my = (r.T + r.B) / 2;
            foreach (var p in new[] { new PT { X = mx, Y = my }, new PT { X = r.L + 20, Y = r.T + 20 }, new PT { X = r.R - 20, Y = r.T + 20 }, new PT { X = r.L + 20, Y = r.B - 20 }, new PT { X = r.R - 20, Y = r.B - 20 } })
                if (GetAncestor(WindowFromPoint(p), 2) != h) return true;
            return false;
        }
    }

    // Tells whether Claude or Codex was used on this PC, from file dates only. The files are never opened.
    public static class Activity
    {
        static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        public static readonly string Claude = Path.Combine(Home, ".claude\\projects"), Codex = Path.Combine(Home, ".codex\\sessions");

        public static bool Since(string dir, DateTime t)
        {
            try
            {
                foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*.jsonl", SearchOption.AllDirectories)) if (f.LastWriteTime >= t) return true;
                return false;
            }
            catch (Exception) { return true; }      // not sure: check as usual
        }

        // A check is worth it after local use, after a limit reset, or once an hour for use on other devices.
        public static bool Worth(Snapshot s, DateTime lastStart, string dir, DateTime now)
        {
            if (s.State != FetchState.Ok || (now - lastStart).TotalMinutes >= 60) return true;
            foreach (var w in s.Windows) if (w.ResetsAt != null && w.ResetsAt.Value > s.At && w.ResetsAt.Value <= now) return true;
            return Since(dir, lastStart);
        }
    }
}
