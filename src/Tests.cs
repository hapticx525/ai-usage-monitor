using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

namespace UsageMonitor
{
    // Run with: UsageMonitor.exe --test   (writes test-result.txt next to the exe)
    static class Tests
    {
        static readonly List<string> log = new List<string>();
        static int bad;

        static void Is(string name, object got, object want)
        {
            bool ok = Equals(got, want);
            if (!ok) bad++;
            log.Add((ok ? "ok    " : "FAIL  ") + name + (ok ? "" : "  got=" + got + "  want=" + want));
        }

        public static int Run()
        {
            var now = new DateTime(2026, 12, 31, 1, 40, 0);
            var s = ClaudeSource.Parse("You are currently using your subscription\n\nCurrent session: 58% used \u00b7 resets 2am (Europe/London)\n"
                + "Current week (all models): 58% used \u00b7 resets Dec 31, 4pm (Europe/London)\nCurrent week (Fable): 4% used \u00b7 resets Jan 2 at 4:30pm (Europe/London)\n\nLast 24h: 91% of your usage", now);
            Is("claude state", s.State, FetchState.Ok);
            Is("claude rows", s.Windows.Count, 3);
            Is("5h percent", s.Windows[0].Percent, 58.0);
            Is("5h reset", s.Windows[0].ResetsAt, new DateTime(2026, 12, 31, 2, 0, 0));
            Is("week reset", s.Windows[1].ResetsAt, new DateTime(2026, 12, 31, 16, 0, 0));
            Is("model row label", s.Windows[2].Label, "Weekly \u00b7 Fable");
            Is("model row not on strip", s.Windows[2].Main, false);
            Is("reset crosses the year", s.Windows[2].ResetsAt, new DateTime(2027, 1, 2, 16, 30, 0));
            Is("time only, tomorrow", ClaudeSource.ParseReset("12:30am (X)", now), new DateTime(2027, 1, 1, 0, 30, 0));
            Is("noon", ClaudeSource.ParseReset("12pm", now), new DateTime(2026, 12, 31, 12, 0, 0));
            Is("odd reset text", ClaudeSource.ParseReset("soon", now), null);
            Is("no reset part", ClaudeSource.Parse("Current session: 0% used", now).Windows[0].Percent, 0.0);
            Is("logged out", ClaudeSource.Parse("Failed to authenticate: OAuth session expired and could not be refreshed", now).State, FetchState.NeedLogin);
            Is("garbage", ClaudeSource.Parse("hello", now).State, FetchState.Error);

            Is("codex weekly only", Codex("{\"id\":2,\"result\":{\"rateLimits\":{\"planType\":\"prolite\",\"primary\":{\"usedPercent\":35,\"windowDurationMins\":10080,\"resetsAt\":1799204260},\"secondary\":null}}}").Windows.Count, 1);
            var two = Codex("{\"id\":2,\"result\":{\"rateLimits\":{\"primary\":{\"usedPercent\":35,\"windowDurationMins\":10080,\"resetsAt\":1799204260},\"secondary\":{\"usedPercent\":7,\"windowDurationMins\":300,\"resetsAt\":1799204260}}}}");
            Is("codex 5h comes first", two.Windows[0].Short, "5h");
            Is("codex logged out", Codex("{\"id\":2,\"error\":{\"code\":-1,\"message\":\"authentication required\"}}").State, FetchState.NeedLogin);
            Is("codex no reply", CodexSource.Parse(null, now).State, FetchState.Error);

            ClaudeSource.Remember(ClaudeSource.Parse("Current session: 58% used \u00b7 resets Dec 31, 2am (X)", now));
            var back = ClaudeSource.Remembered();
            Is("remembers percent", back.Windows.Count == 1 ? back.Windows[0].Percent : -1, 58.0);
            Is("remembers reset time", back.Windows.Count == 1 ? back.Windows[0].ResetsAt : null, new DateTime(2026, 12, 31, 2, 0, 0));

            var t0 = new DateTime(2026, 12, 31, 1, 0, 0);
            string dir = Path.Combine(Path.GetTempPath(), "usage-monitor-test"); Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, "a.jsonl"); File.WriteAllText(file, ""); File.SetLastWriteTime(file, t0.AddMinutes(-5));
            var known = new Snapshot { State = FetchState.Ok, At = t0 };
            Is("not used since: skip", Activity.Worth(known, t0, dir, t0.AddMinutes(20)), false);
            Is("an hour later: check", Activity.Worth(known, t0, dir, t0.AddMinutes(60)), true);
            known.Windows.Add(new LimitWindow { ResetsAt = t0.AddMinutes(10) });
            Is("before the reset: skip", Activity.Worth(known, t0, dir, t0.AddMinutes(5)), false);
            Is("after the reset: check", Activity.Worth(known, t0, dir, t0.AddMinutes(20)), true);
            known.Windows.Clear(); File.SetLastWriteTime(file, t0.AddMinutes(3));
            Is("used since: check", Activity.Worth(known, t0, dir, t0.AddMinutes(5)), true);
            Is("folder missing: check", Activity.Worth(known, t0, dir + "-none", t0.AddMinutes(5)), true);
            Directory.Delete(dir, true);

            // taskbar measured on the real PC: widgets, start+search+apps, clock area
            var used = new List<int[]> { new[] { 6, 158 }, new[] { 518, 1403 }, new[] { 1662, 1920 } };
            var gaps = Taskbar.Free(used, 0, 1920, 1662);
            Is("gap by the clock first", gaps[0][0] + "-" + gaps[0][1], "1403-1662");
            bool sm;
            Is("full bar fits by the clock", StripWindow.Place(gaps, 200, 110, out sm), (int?)1456); Is("full size", sm, false);
            used[1][1] = 1500; gaps = Taskbar.Free(used, 0, 1920, 1662);
            Is("more apps: small bar", StripWindow.Place(gaps, 200, 110, out sm), (int?)1546); Is("small size", sm, true);
            used[1][1] = 1600; gaps = Taskbar.Free(used, 0, 1920, 1662);
            Is("no room by the clock: other gap", StripWindow.Place(gaps, 200, 110, out sm), (int?)312);
            used[1][0] = 160; gaps = Taskbar.Free(used, 0, 1920, 1662);
            Is("full taskbar: hide", StripWindow.Place(gaps, 200, 110, out sm), null);

            log.Add(bad == 0 ? "ALL OK (" + log.Count + ")" : bad + " FAILED");
            File.WriteAllLines(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "test-result.txt"), log);
            return bad;
        }

        static Snapshot Codex(string json)
        {
            return CodexSource.Parse(new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(json), DateTime.Now);
        }
    }
}
