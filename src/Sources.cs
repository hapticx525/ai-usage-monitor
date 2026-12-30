using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace UsageMonitor
{
    public class LimitWindow
    {
        public string Label;        // shown on the card
        public string Short;        // shown on the taskbar strip
        public double Percent;
        public DateTime? ResetsAt;  // local time
        public string ResetText;    // raw text, used when the time could not be parsed
        public double Minutes;      // window length, 0 when unknown
        public bool Main;           // appears on the taskbar strip
    }

    public enum FetchState { Loading, Ok, NeedLogin, NotInstalled, Error }

    public class Snapshot
    {
        public FetchState State = FetchState.Loading;
        public string Plan = "";
        public string Message = "";
        public DateTime At;
        public bool Slow;           // this check took long, so ask less often
        public List<LimitWindow> Windows = new List<LimitWindow>();
    }

    // Both sources only talk to the official, unmodified programs on this PC.
    // Nothing here opens a credentials file, a token or a cookie.
    public static class ClaudeSource
    {
        public static string LastText = "";   // only for --check

        public static string FindExe()
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string p = Path.Combine(home, ".local\\bin\\claude.exe");
            return File.Exists(p) ? p : Proc.OnPath("claude.exe");
        }

        // Before printing the limits, /usage reads all local session history. With gigabytes of history that
        // takes minutes, so a slow answer switches the app to rare checks.
        const int SlowSeconds = 20;
        static bool stopped;

        public static Snapshot Fetch()
        {
            string exe = FindExe();
            if (exe == null) return new Snapshot { At = DateTime.Now, State = FetchState.NotInstalled, Message = "Claude Code CLI not found" };
            var t = Stopwatch.StartNew();
            var s = Read(exe);
            s.Slow = t.Elapsed.TotalSeconds > SlowSeconds;
            return s;
        }

        static Snapshot Read(string exe)
        {
            var s = new Snapshot { At = DateTime.Now, State = FetchState.Error };
            if (stopped) { s.Message = "Paused: Claude treated the check as a question"; return s; }
            string output = Proc.Run(exe,
                "-p \"/usage\" --output-format json --no-session-persistence --strict-mcp-config --setting-sources \"\"", 480000);
            if (output == null) { s.Message = "Claude did not answer. Will try again soon."; return s; }

            string text = output;
            try
            {
                var d = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Dictionary<string, object>>(output.Trim());
                object r;
                if (d.TryGetValue("result", out r) && r != null) text = r.ToString();
                // /usage is free. If a check ever costs anything, never run it again in this session.
                if (d.TryGetValue("total_cost_usd", out r) && r != null && Convert.ToDouble(r, CultureInfo.InvariantCulture) > 0) stopped = true;
            }
            catch (Exception) { }
            LastText = text.Length > 600 ? text.Substring(0, 600) : text;
            s = Parse(text, DateTime.Now);
            // Signed out, /usage prints an empty session cost and no error, so ask the CLI directly.
            if (s.State == FetchState.Error && Regex.IsMatch(Proc.Run(exe, "auth status", 20000) ?? "", "\"loggedIn\":\\s*false"))
            {
                s.State = FetchState.NeedLogin; s.Message = "Not signed in. In a terminal, run: claude auth login";
            }
            return s;
        }

        static string LastFile { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "last-claude.json"); } }

        // Only the percentages and times on the card are kept.
        public static void Remember(Snapshot s)
        {
            if (s.State != FetchState.Ok) return;
            try { File.WriteAllText(LastFile, new JavaScriptSerializer().Serialize(s)); } catch (Exception) { }
        }

        public static Snapshot Remembered()
        {
            try
            {
                var s = new JavaScriptSerializer().Deserialize<Snapshot>(File.ReadAllText(LastFile));
                s.At = s.At.ToLocalTime();
                foreach (var w in s.Windows) if (w.ResetsAt != null) w.ResetsAt = w.ResetsAt.Value.ToLocalTime();
                return s;
            }
            catch (Exception) { return new Snapshot(); }
        }

        // Example line: "Current session: 58% used · resets Dec 31, 2am (Europe/London)"
        public static Snapshot Parse(string text, DateTime now)
        {
            var s = new Snapshot { At = now };
            foreach (Match m in Regex.Matches(text,
                @"^\s*Current (session|week)(?: \(([^)]*)\))?:\s*(\d+(?:\.\d+)?)% used(?:[^\r\n]*?resets ([^\r\n]+))?",
                RegexOptions.Multiline | RegexOptions.IgnoreCase))
            {
                bool session = m.Groups[1].Value.ToLowerInvariant() == "session";
                string scope = m.Groups[2].Value;
                bool all = scope == "" || scope.StartsWith("all", StringComparison.OrdinalIgnoreCase);
                var w = new LimitWindow();
                w.Label = session ? "5-hour" : (all ? "Weekly" : "Weekly · " + scope.Replace(" only", ""));
                w.Short = session ? "5h" : "Wk";
                w.Percent = double.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
                w.Minutes = session ? 300 : 10080;
                w.Main = session || all;
                w.ResetText = m.Groups[4].Value.Trim();
                w.ResetsAt = ParseReset(w.ResetText, now);
                s.Windows.Add(w);
            }
            if (s.Windows.Count > 0) { s.State = FetchState.Ok; return s; }
            if (Regex.IsMatch(text, "authenticat|log ?in|OAuth", RegexOptions.IgnoreCase))
            {
                s.State = FetchState.NeedLogin; s.Message = "Not signed in. In a terminal, run: claude auth login"; return s;
            }
            s.State = FetchState.Error; s.Message = "No numbers from Claude yet. Will try again soon.";
            return s;
        }

        public static DateTime? ParseReset(string t, DateTime now)
        {
            var m = Regex.Match(t ?? "",
                @"^(?:([A-Za-z]{3})[a-z]* (\d{1,2})(?:, (\d{4}))?(?:,| at)? )?(\d{1,2})(?::(\d{2}))?\s*(am|pm)",
                RegexOptions.IgnoreCase);
            if (!m.Success) return null;
            int h = int.Parse(m.Groups[4].Value) % 12;
            if (m.Groups[6].Value.ToLowerInvariant() == "pm") h += 12;
            int min = m.Groups[5].Success ? int.Parse(m.Groups[5].Value) : 0;
            DateTime r;
            if (m.Groups[1].Success)
            {
                DateTime mon;
                if (!DateTime.TryParseExact(m.Groups[1].Value, "MMM", CultureInfo.InvariantCulture, DateTimeStyles.None, out mon)) return null;
                int year = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : now.Year;
                try { r = new DateTime(year, mon.Month, int.Parse(m.Groups[2].Value), h, min, 0); }
                catch (ArgumentException) { return null; }
                // "Jan 2" read on Dec 31 belongs to next year
                if (!m.Groups[3].Success && r < now.AddDays(-30)) r = r.AddYears(1);
            }
            else
            {
                r = now.Date.AddHours(h).AddMinutes(min);
                if (r < now.AddMinutes(-2)) r = r.AddDays(1);
            }
            return r;
        }
    }

    public static class CodexSource
    {
        public static string FindExe()
        {
            string bin = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "OpenAI\\Codex\\bin");
            if (Directory.Exists(bin))
            {
                var found = new DirectoryInfo(bin).GetFiles("codex.exe", SearchOption.AllDirectories)
                    .OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
                if (found != null) return found.FullName;
            }
            return Proc.OnPath("codex.exe");
        }

        public static Snapshot Fetch()
        {
            var s = new Snapshot { At = DateTime.Now };
            string exe = FindExe();
            if (exe == null) { s.State = FetchState.NotInstalled; s.Message = "Codex not found"; return s; }

            Dictionary<string, object> reply = null;
            var done = new ManualResetEvent(false);
            using (var p = new Process())
            {
                p.StartInfo = Proc.Info(exe, "app-server");
                p.StartInfo.RedirectStandardInput = true;
                p.ErrorDataReceived += delegate { };
                p.OutputDataReceived += delegate(object o, DataReceivedEventArgs e)
                {
                    if (e.Data == null) { done.Set(); return; }
                    try
                    {
                        var d = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Dictionary<string, object>>(e.Data);
                        object id;
                        if (!d.TryGetValue("id", out id) || id == null) return;
                        if (id.ToString() == "1")
                        {
                            p.StandardInput.WriteLine("{\"method\":\"initialized\"}");
                            p.StandardInput.WriteLine("{\"method\":\"account/rateLimits/read\",\"id\":2}");
                            p.StandardInput.Flush();
                        }
                        else if (id.ToString() == "2") { reply = d; done.Set(); }
                    }
                    catch (Exception) { }
                };
                try
                {
                    p.Start(); Proc.Tie(p);
                    p.BeginOutputReadLine(); p.BeginErrorReadLine();
                    p.StandardInput.WriteLine("{\"method\":\"initialize\",\"id\":1,\"params\":{\"clientInfo\":{\"name\":\"usage_monitor\",\"title\":\"Usage Monitor\",\"version\":\"1.0.0\"}}}");
                    p.StandardInput.Flush();
                    done.WaitOne(30000);
                }
                catch (Exception) { }
                finally { Proc.Stop(p); }
            }
            return Parse(reply, DateTime.Now);
        }

        public static Snapshot Parse(Dictionary<string, object> reply, DateTime now)
        {
            var s = new Snapshot { At = now };
            if (reply == null) { s.State = FetchState.Error; s.Message = "Codex did not answer. Will try again soon."; return s; }
            if (reply.ContainsKey("error"))
            {
                string err = new JavaScriptSerializer().Serialize(reply["error"]);
                bool login = Regex.IsMatch(err, "auth|log ?in|401", RegexOptions.IgnoreCase);
                s.State = login ? FetchState.NeedLogin : FetchState.Error;
                s.Message = login ? "Not signed in. Open the Codex app to sign in." : "No numbers from Codex yet. Will try again soon.";
                return s;
            }
            var limits = Get(Get(reply, "result"), "rateLimits");
            if (limits != null)
            {
                object plan;
                if (limits.TryGetValue("planType", out plan) && plan != null) s.Plan = PlanName(plan.ToString());
                foreach (string key in new[] { "primary", "secondary" })
                {
                    var w = Get(limits, key);
                    if (w == null || !w.ContainsKey("usedPercent")) continue;
                    double mins = Num(w, "windowDurationMins"), reset = Num(w, "resetsAt");
                    bool week = mins >= 10000, five = mins == 300;
                    var lw = new LimitWindow();
                    lw.Label = week ? "Weekly" : five ? "5-hour" : mins >= 1440 ? Math.Round(mins / 1440) + "-day" : mins >= 60 ? Math.Round(mins / 60) + "-hour" : mins + "-minute";
                    lw.Short = week ? "Wk" : five ? "5h" : mins >= 1440 ? Math.Round(mins / 1440) + "d" : Math.Round(mins / 60) + "h";
                    lw.Percent = Num(w, "usedPercent");
                    lw.Minutes = mins;
                    lw.Main = true;
                    if (reset > 0) lw.ResetsAt = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(reset).ToLocalTime();
                    s.Windows.Add(lw);
                }
            }
            s.Windows = s.Windows.OrderBy(x => x.Minutes).ToList();
            s.State = s.Windows.Count > 0 ? FetchState.Ok : FetchState.Error;
            if (s.State != FetchState.Ok) s.Message = "Codex shows no limits right now";
            return s;
        }

        static string PlanName(string p)
        {
            if (p == "prolite") return "Pro Lite";
            return p.Length == 0 ? p : char.ToUpperInvariant(p[0]) + p.Substring(1);
        }

        static Dictionary<string, object> Get(Dictionary<string, object> d, string k)
        {
            object v;
            return d != null && d.TryGetValue(k, out v) ? v as Dictionary<string, object> : null;
        }

        static double Num(Dictionary<string, object> d, string k)
        {
            object v;
            return d.TryGetValue(k, out v) && v != null ? Convert.ToDouble(v, CultureInfo.InvariantCulture) : 0;
        }
    }

    public static class Proc
    {
        // Every program this app starts goes into one job, so Windows ends it when the app closes or crashes.
        [StructLayout(LayoutKind.Sequential)]
        struct JobLimits
        {
            public long ProcessTime, JobTime; public uint Flags; public UIntPtr Min, Max; public uint Active; public UIntPtr Affinity; public uint Priority, Scheduling;
            public ulong R1, R2, R3, R4, R5, R6; public UIntPtr M1, M2, M3, M4;
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObject(IntPtr a, string n);
        [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr j, int c, ref JobLimits l, int n);
        [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr j, IntPtr p);
        static readonly IntPtr job = NewJob();

        static IntPtr NewJob()
        {
            IntPtr j = CreateJobObject(IntPtr.Zero, null);
            var l = new JobLimits { Flags = 0x2000 };      // end everything when the job closes
            return SetInformationJobObject(j, 9, ref l, Marshal.SizeOf(l)) ? j : IntPtr.Zero;
        }

        public static void Tie(Process p) { try { if (job != IntPtr.Zero) AssignProcessToJobObject(job, p.Handle); } catch (Exception) { } }

        public static ProcessStartInfo Info(string exe, string args)
        {
            string dir = Path.Combine(Path.GetTempPath(), "usage-monitor");
            Directory.CreateDirectory(dir);
            return new ProcessStartInfo(exe, args)
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = dir,
                RedirectStandardOutput = true, RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8
            };
        }

        public static string Run(string exe, string args, int timeoutMs)
        {
            var sb = new StringBuilder();
            using (var p = new Process())
            {
                p.StartInfo = Info(exe, args);
                p.StartInfo.RedirectStandardInput = true;
                p.OutputDataReceived += delegate(object o, DataReceivedEventArgs e) { if (e.Data != null) lock (sb) sb.AppendLine(e.Data); };
                p.ErrorDataReceived += delegate { };
                try
                {
                    p.Start(); Proc.Tie(p);
                    try { p.PriorityClass = ProcessPriorityClass.BelowNormal; } catch (Exception) { }
                    p.StandardInput.Close();
                    p.BeginOutputReadLine(); p.BeginErrorReadLine();
                    if (!p.WaitForExit(timeoutMs)) return null;
                    p.WaitForExit();
                }
                catch (Exception) { return null; }
                finally { Stop(p); }
            }
            lock (sb) return sb.ToString();
        }

        // Only ever stops the child process this app started itself.
        public static void Stop(Process p)
        {
            try { if (!p.HasExited) { p.Kill(); p.WaitForExit(3000); } } catch (Exception) { }
        }

        public static string OnPath(string name)
        {
            foreach (string d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                try { string f = Path.Combine(d.Trim(), name); if (d.Trim() != "" && File.Exists(f)) return f; }
                catch (ArgumentException) { }
            }
            return null;
        }
    }
}
