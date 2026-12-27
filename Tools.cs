// The boxes that do something: to-do list, focus timer and screen time.
// Ideas from Super Productivity (MIT) and ActivityWatch (MPL-2.0); written from scratch, no code was copied.
// Everything stays in the settings folder: tasks.xml and one small text file per day in "Screen time".
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using System.Xml.Serialization;

namespace DesktopBoxes
{
    // ------------------------------------------------------------------ data
    public class TodoTask
    {
        public string Id = Guid.NewGuid().ToString("N"), Box = "", Text = "";
        public DateTime Due;               // MinValue: no date
        public bool Timed, Done, Told;     // Told: the reminder was shown
        public string Repeat = "";         // "day" or "week"
        public DateTime DoneAt;
        public double Seconds;             // focus time spent on it
        [XmlIgnore] public bool Dated { get { return Due != DateTime.MinValue; } }
    }

    public class FocusDay { public DateTime Day; public int Sessions; public double Seconds; }

    public class ToolData
    {
        public List<TodoTask> Tasks = new List<TodoTask>();
        public List<FocusDay> Days = new List<FocusDay>();

        public static ToolData Load(string path)
        {
            if (!File.Exists(path)) return new ToolData();
            try { using (var s = File.OpenRead(path)) return (ToolData)new XmlSerializer(typeof(ToolData)).Deserialize(s); }
            catch (InvalidOperationException) { File.Copy(path, path + ".broken", true); return new ToolData(); } // keep the unreadable file
        }
        public void Save(string path)
        {
            string tmp = path + ".tmp";
            using (var s = File.Create(tmp)) new XmlSerializer(typeof(ToolData)).Serialize(s, this);
            if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
        }
        public FocusDay Today()
        {
            var d = Days.FirstOrDefault(x => x.Day.Date == DateTime.Today);
            if (d == null) Days.Add(d = new FocusDay { Day = Words.Plain(DateTime.Today) });
            return d;
        }
    }

    // ------------------------------------------------------------------ words
    // Finds the day and time in "call mum tomorrow 3pm", and writes dates and lengths in plain words.
    public static class Words
    {
        static readonly string[] days = { "sunday", "monday", "tuesday", "wednesday", "thursday", "friday", "saturday" };
        static readonly string[] months = { "jan", "feb", "mar", "apr", "may", "jun", "jul", "aug", "sep", "oct", "nov", "dec" };
        const string Month = @"(?<mon>jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec)(?:uary|ruary|ch|il|e|y|ust|tember|ober|ember)?";
        const string Name = @"(?<name>sunday|monday|tuesday|wednesday|thursday|friday|saturday)";
        static readonly string[] patterns = {
            @"every\s+(?<every>day|" + Name.Replace("name", "ev") + ")",
            @"in\s+(?<n>\d{1,3})\s*(?<unit>minutes?|mins?|hours?|h|days?|weeks?)",
            @"(?:at\s+)?(?<h>1[0-2]|0?[1-9])(?::(?<m>[0-5]\d))?\s*(?<ap>am|pm)",
            @"(?:at\s+)?(?<h>2[0-3]|[01]?\d):(?<m>[0-5]\d)",
            @"at\s+(?<h>2[0-3]|1?\d)",
            @"(?<word>today|tonight|tomorrow)",
            @"(?:on\s+|next\s+)?" + Name,
            @"(?:on\s+)?(?<d>3[01]|[12]\d|0?[1-9])\.?\s+" + Month,
            @"(?:on\s+)?" + Month + @"\s+(?<d>3[01]|[12]\d|0?[1-9])",
        };
        static readonly Regex[] atEnd = patterns.Select(p => new Regex(@"(?:^|\s+)@?" + p + "$", RegexOptions.IgnoreCase)).ToArray();
        static readonly Regex[] marked = patterns.Select(p => new Regex(@"(?:^|\s+)@" + p + @"(?=\s|$)", RegexOptions.IgnoreCase)).ToArray();

        public static DateTime Plain(DateTime d) { return DateTime.SpecifyKind(d, DateTimeKind.Unspecified); } // written without a time zone

        // Returns a task with the words about time taken out of its text.
        public static TodoTask Read(string typed, DateTime now)
        {
            string text = Regex.Replace(typed.Trim(), @"\s+", " "), whole = text;
            DateTime day = DateTime.MinValue, exact = DateTime.MinValue; int minutes = -1; string repeat = ""; bool weekday = false;
            for (int round = 0; round < 4; round++)
            {
                Match m = null;
                foreach (var set in new[] { atEnd, marked })
                {
                    if (m != null) break;
                    foreach (var r in set)
                    {
                        var t = r.Match(text); if (!t.Success) continue;
                        bool time = t.Groups["h"].Success, length = t.Groups["n"].Success;
                        // Each kind only once: "watch Friday the 13th friday" keeps the first Friday.
                        if (time ? minutes >= 0 || exact != DateTime.MinValue : length ? day != DateTime.MinValue || exact != DateTime.MinValue || minutes >= 0 && "mh".IndexOf(char.ToLowerInvariant(t.Groups["unit"].Value[0])) >= 0 : day != DateTime.MinValue || exact != DateTime.MinValue) continue;
                        m = t; break;
                    }
                }
                if (m == null) break;
                Func<string, string> g = k => m.Groups[k].Value.ToLowerInvariant();
                if (g("h") != "")
                {
                    int h = int.Parse(g("h")), min = g("m") == "" ? 0 : int.Parse(g("m"));
                    if (g("ap") == "pm" && h < 12) h += 12; else if (g("ap") == "am" && h == 12) h = 0;
                    else if (g("ap") == "" && g("m") == "" && h >= 1 && h <= 7) h += 12; // "at 5" is in the afternoon
                    minutes = h * 60 + min;
                }
                else if (g("n") != "")
                {
                    int n = int.Parse(g("n")); string u = g("unit");
                    if (u[0] == 'm') exact = now.AddMinutes(n); else if (u[0] == 'h') exact = now.AddHours(n);
                    else day = now.Date.AddDays(u[0] == 'w' ? n * 7 : n);
                }
                else if (g("every") == "day") { repeat = "day"; day = now.Date; }
                else if (g("ev") != "") { repeat = "week"; day = Next(now, g("ev")); weekday = true; }
                else if (g("word") != "") { day = now.Date.AddDays(g("word") == "tomorrow" ? 1 : 0); if (g("word") == "tonight" && minutes < 0) minutes = 20 * 60; }
                else if (g("name") != "") { day = Next(now, g("name")); weekday = true; }
                else if (g("mon") != "")
                {
                    int mo = Array.IndexOf(months, g("mon")) + 1, d = int.Parse(g("d")), y = now.Year;
                    if (d > DateTime.DaysInMonth(y, mo)) break;
                    day = new DateTime(y, mo, d); if (day < now.Date) day = day.AddYears(1);
                }
                text = (text.Substring(0, m.Index) + " " + text.Substring(m.Index + m.Length)).Trim();
            }
            var task = new TodoTask { Text = text };
            if (text == "") { task.Text = whole; return task; } // only "tomorrow": that is the task itself
            if (exact != DateTime.MinValue) { task.Due = Plain(new DateTime(exact.Year, exact.Month, exact.Day, exact.Hour, exact.Minute, 0)); task.Timed = true; }
            else if (day != DateTime.MinValue || minutes >= 0)
            {
                bool open = day == DateTime.MinValue; if (open) day = now.Date;
                if (minutes >= 0)
                {
                    day = day.AddMinutes(minutes); task.Timed = true;
                    if (day <= now && (open || repeat == "day")) day = day.AddDays(1); else if (day <= now && weekday) day = day.AddDays(7);
                }
                task.Due = Plain(day);
            }
            task.Repeat = repeat;
            return task;
        }
        static DateTime Next(DateTime now, string name) { return now.Date.AddDays((Array.IndexOf(days, name) - (int)now.DayOfWeek + 7) % 7); }

        public static string Date(TodoTask t, DateTime now)
        {
            if (!t.Dated) return "";
            int off = (t.Due.Date - now.Date).Days; string time = t.Timed ? t.Due.ToString("t") : "";
            var en = CultureInfo.GetCultureInfo("en-US");
            string day = off == 0 ? (t.Timed ? "" : "Today") : off == 1 ? "Tomorrow" : off == -1 ? "Yesterday" : off > 1 && off < 7 ? t.Due.ToString("ddd", en) : t.Due.ToString("d MMM", en);
            return (day + " " + time).Trim() + (t.Repeat != "" ? " \u21BB" : "");
        }

        public static string Length(double seconds)
        {
            int m = (int)(seconds / 60);
            return m < 1 ? (seconds < 1 ? "0 min" : "<1 min") : m < 60 ? m + " min" : m / 60 + " h" + (m % 60 == 0 ? "" : " " + m % 60 + " min");
        }
        public static string Clock(double seconds) { int s = (int)Math.Ceiling(Math.Max(0, seconds)); return s / 60 + ":" + (s % 60).ToString("00"); }
    }

    // ------------------------------------------------------------------ what is on screen
    public static class Presence
    {
        [StructLayout(LayoutKind.Sequential)] struct LASTINPUT { public uint size, time; }
        [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LASTINPUT i);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, System.Text.StringBuilder s, int n);
        [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr h, int flags, System.Text.StringBuilder s, ref int n);

        public static double Idle()
        {
            var i = new LASTINPUT { size = 8 };
            return GetLastInputInfo(ref i) ? unchecked((uint)Environment.TickCount - i.time) / 1000.0 : 0;
        }

        // Only knows that a program is in front, never which page or file is open in it.
        public static string FrontApp()
        {
            IntPtr h = GetForegroundWindow(); if (h == IntPtr.Zero) return null;
            uint pid; GetWindowThreadProcessId(h, out pid); if (pid == (uint)Process.GetCurrentProcess().Id) return null;
            string path = PathOf(pid); if (path == null) return null;
            string file = Path.GetFileName(path).ToLowerInvariant();
            if (file == "applicationframehost.exe") // Store apps live inside this frame
            {
                IntPtr core = Native.FindWindowEx(h, IntPtr.Zero, "Windows.UI.Core.CoreWindow", null); if (core == IntPtr.Zero) return null;
                GetWindowThreadProcessId(core, out pid); return PathOf(pid);
            }
            if (file == "explorer.exe") // the desktop and the taskbar are not a program you use
            {
                var s = new System.Text.StringBuilder(64); GetClassName(h, s, 64); return s.ToString() == "CabinetWClass" ? path : null;
            }
            return file == "lockapp.exe" || file == "logonui.exe" || file == "searchhost.exe" || file == "startmenuexperiencehost.exe" || file == "shellexperiencehost.exe" ? null : path;
        }

        static string PathOf(uint pid)
        {
            IntPtr p = OpenProcess(0x1000, false, pid); if (p == IntPtr.Zero) return null;
            try { var s = new System.Text.StringBuilder(1024); int n = s.Capacity; return QueryFullProcessImageName(p, 0, s, ref n) ? s.ToString() : null; }
            finally { CloseHandle(p); }
        }

        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class DeviceList { }
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDeviceList { void Unused(); [PreserveSig] int GetDefault(int flow, int role, out IDevice d); }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IDevice { [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISessions { void Unused1(); void Unused2(); [PreserveSig] int GetList(out ISessionList l); }
        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISessionList { [PreserveSig] int GetCount(out int n); [PreserveSig] int GetSession(int i, [MarshalAs(UnmanagedType.IUnknown)] out object s); }
        [ComImport, Guid("bfb7ff88-7239-4fc9-8fa2-07c950be9c6d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISession { void U1(); void U2(); void U3(); void U4(); void U5(); void U6(); void U7(); void U8(); void U9(); void U10(); void U11(); [PreserveSig] int GetProcessId(out uint pid); }
        [ComImport, Guid("C02216F6-8C67-4B5B-9D00-D008E73E0064"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMeter { [PreserveSig] int GetPeak(out float v); }

        // The programs that play sound right now.
        public static HashSet<string> Playing()
        {
            var made = new List<object>(); var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                var list = (IDeviceList)new DeviceList(); made.Add(list);
                IDevice d; if (list.GetDefault(0, 1, out d) != 0) return found; made.Add(d);
                Guid id = typeof(ISessions).GUID; object o; if (d.Activate(ref id, 23, IntPtr.Zero, out o) != 0) return found; made.Add(o);
                ISessionList all; if (((ISessions)o).GetList(out all) != 0) return found; made.Add(all);
                int n; all.GetCount(out n);
                for (int i = 0; i < n; i++)
                {
                    object s; if (all.GetSession(i, out s) != 0) continue; made.Add(s);
                    float v; uint pid; if (((IMeter)s).GetPeak(out v) != 0 || v < 0.0005f) continue;
                    ((ISession)s).GetProcessId(out pid); string path = pid == 0 ? null : PathOf(pid); if (path != null) found.Add(path);
                }
            }
            catch (COMException) { }
            catch (InvalidCastException) { }
            finally { foreach (object o in made) Marshal.ReleaseComObject(o); }
            return found;
        }

        delegate bool EachWindow(IntPtr h, IntPtr l);
        [DllImport("user32.dll")] static extern bool EnumWindows(EachWindow f, IntPtr l);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);
        [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr h, int a, out int v, int n);

        // True when a good part of a window of this program can be seen on one of the screens.
        public static bool InSight(string path)
        {
            bool seen = false;
            EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                Native.RECT r; int hidden; if (!Native.IsWindowVisible(h) || IsIconic(h) || !Native.GetWindowRect(h, out r) || r.r - r.l < 200 || r.b - r.t < 120) return true;
                if (DwmGetWindowAttribute(h, 14, out hidden, 4) == 0 && hidden != 0) return true; // on another virtual desktop
                uint pid; GetWindowThreadProcessId(h, out pid); if (!Config.Same(PathOf(pid), path)) return true;
                int hits = 0; for (int i = 0; i < 25; i++) { var p = new Native.POINT { x = r.l + 12 + (r.r - r.l - 24) * (i % 5) / 4, y = r.t + 12 + (r.b - r.t - 24) * (i / 5) / 4 }; if (Native.GetAncestor(Native.WindowFromPoint(p), 2) == h) hits++; }
                seen = hits >= 6; return !seen;
            }, IntPtr.Zero);
            return seen;
        }
    }

    // Seconds per program and day. A program counts while it is in front and somebody is there,
    // and also while it plays sound in plain sight, like a video on the other screen.
    public class ScreenTime
    {
        public class App { public string Path, Name; public double Seconds; }
        const double Away = 180; // the same three minutes as ActivityWatch
        readonly string folder; readonly Dictionary<DateTime, Dictionary<string, App>> days = new Dictionary<DateTime, Dictionary<string, App>>();
        string front; bool active; readonly Dictionary<string, DateTime> heard = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase); List<string> playing = new List<string>(); int turn; DateTime written = DateTime.MinValue; bool dirty; DateTime current;
        public ScreenTime(string dir) { folder = dir; current = DateTime.Today; }

        string FileOf(DateTime d) { return Path.Combine(folder, d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".txt"); }

        public Dictionary<string, App> Day(DateTime d)
        {
            d = d.Date; Dictionary<string, App> r; if (days.TryGetValue(d, out r)) return r;
            days[d] = r = new Dictionary<string, App>(StringComparer.OrdinalIgnoreCase);
            if (File.Exists(FileOf(d))) foreach (string line in File.ReadAllLines(FileOf(d)))
            {
                var p = line.Split('\t'); double s;
                if (p.Length == 3 && double.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out s)) r[p[2]] = new App { Seconds = s, Name = p[1], Path = p[2] };
            }
            if (r.Count > 0 && !r.ContainsKey(Whole)) r[Whole] = new App { Name = "All", Path = Whole, Seconds = r.Values.Sum(a => a.Seconds) }; // written by version 1.2.0
            return r;
        }

        // Somebody is at the PC. Also keeps the time of the program in front, unless count is false.
        public bool Tick(DateTime now, double dt, bool count, List<string> ignored)
        {
            if (now.Date != current) { Save(); current = now.Date; }
            double idle = Presence.Idle(); front = Presence.FrontApp();
            if (turn++ % 2 == 0)
            {
                foreach (string p in Presence.Playing()) heard[p] = now;
                playing = heard.Where(h => (now - h.Value).TotalSeconds < 20 && (Config.Same(h.Key, front) || Presence.InSight(h.Key))).Select(h => h.Key).ToList(); // 20 seconds: a quiet moment in a video
            }
            var watched = playing.ToList(); if (idle >= Away && front != null && Native.FullscreenAppRunning()) watched.Add(front);
            return Count(now.Date, front, dt, idle, watched, count, ignored);
        }

        // Apart from Windows, so it can be tested.
        public bool Count(DateTime day, string app, double dt, double idle, List<string> watched, bool count, List<string> ignored)
        {
            bool was = active; active = idle < Away; bool here = active || watched.Count > 0; if (!count) return here;
            var now = watched.ToList(); if (active && app != null) now.Add(app);
            now = now.Where(p => !ignored.Any(x => Config.Same(x, p))).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (string p in now) Add(day, p, dt);
            if (now.Count > 0) Add(day, Whole, dt); // two programs at once are still one hour
            if (was && !active && idle < Away + 30) // the last three minutes were not real
            {
                if (app != null && !now.Contains(app, StringComparer.OrdinalIgnoreCase) && !ignored.Any(x => Config.Same(x, app))) Add(day, app, -idle);
                if (now.Count == 0 && app != null) Add(day, Whole, -idle);
            }
            return here;
        }
        const string Whole = "*"; // the line with the time of all programs together
        public List<App> Apps(DateTime day) { return Day(day).Values.Where(a => a.Path != Whole).ToList(); }
        public double Total(DateTime day)
        {
            var d = Day(day); App w; double most = d.Values.Where(a => a.Path != Whole).Select(a => a.Seconds).DefaultIfEmpty(0).Max(); return d.TryGetValue(Whole, out w) ? Math.Max(w.Seconds, most) : 0;
        }

        void Add(DateTime day, string path, double seconds)
        {
            if (day != current) { Save(); current = day; } // each day goes into its own file
            var d = Day(day); App a;
            if (!d.TryGetValue(path, out a)) { if (seconds < 0) return; d[path] = a = new App { Path = path, Name = NameOf(path) }; }
            a.Seconds = Math.Max(0, a.Seconds + seconds); dirty = true;
            if ((DateTime.Now - written).TotalSeconds > 60) Save();
        }

        public static string NameOf(string path)
        {
            if (path == Whole) return "All"; if (Path.GetFileName(path).ToLowerInvariant() == "explorer.exe") return "File Explorer";
            string file = Path.GetFileNameWithoutExtension(path);
            try { string s = (FileVersionInfo.GetVersionInfo(path).FileDescription ?? "").Trim(); if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s.Substring(0, s.Length - 4); return s.Length < 2 || s.Length > 40 || s.StartsWith("Bootstrap") ? file : s.Replace('\t', ' '); }
            catch (FileNotFoundException) { return file; }
        }

        public void Save()
        {
            written = DateTime.Now; if (!dirty) return; dirty = false;
            Directory.CreateDirectory(folder); string f = FileOf(current), tmp = f + ".tmp";
            File.WriteAllLines(tmp, Day(current).Values.Where(a => a.Seconds >= 1).OrderByDescending(a => a.Seconds).Select(a => a.Seconds.ToString("0", CultureInfo.InvariantCulture) + "\t" + a.Name + "\t" + a.Path));
            if (File.Exists(f)) File.Replace(tmp, f, null); else File.Move(tmp, f);
        }

        public void Forget()
        {
            days.Clear(); dirty = false;
            if (Directory.Exists(folder)) foreach (string f in Directory.GetFiles(folder, "????-??-??.txt")) File.Delete(f);
        }
    }

    // ------------------------------------------------------------------ focus timer
    public class FocusTimer
    {
        public enum Phase { Ready, Focus, Break }
        readonly Toolbox hub; public Phase Now; public bool Running; public TodoTask Task; public double Total;
        double left; DateTime end; int inRow;
        public FocusTimer(Toolbox t) { hub = t; Total = left = hub.Set.FocusMinutes * 60; }

        public double Left { get { return Running ? Math.Max(0, (end - hub.Clock()).TotalSeconds) : left; } }
        public void Resize() { if (Now == Phase.Ready) Total = left = hub.Set.FocusMinutes * 60; hub.Tell(); }

        void Enter(Phase p, double minutes, bool run)
        {
            Now = p; Total = left = minutes * 60; Running = run; end = hub.Clock().AddSeconds(left); hub.Tell();
        }
        public void Start() { if (Now == Phase.Ready) Enter(Phase.Focus, hub.Set.FocusMinutes, true); else if (!Running) { end = hub.Clock().AddSeconds(left); Running = true; hub.Tell(); } }
        public void Start(TodoTask t) { Task = t; Enter(Phase.Focus, hub.Set.FocusMinutes, true); }
        public void Pause() { if (Running) { left = Left; Running = false; hub.Tell(); } }
        public void Stop() { Enter(Phase.Ready, hub.Set.FocusMinutes, false); }
        public void Skip() { if (Now == Phase.Focus) Rest(); else Stop(); }
        void Rest() { bool big = inRow > 0 && inRow % 4 == 0; Enter(Phase.Break, hub.Set.BreakMinutes * (big ? 3 : 1), true); }

        public void Tick(double dt)
        {
            if (!Running) return;
            if (Now == Phase.Focus) { hub.Data.Today().Seconds += dt; if (Task != null) Task.Seconds += dt; }
            if (Left > 0) return;
            if (Now == Phase.Focus)
            {
                hub.Data.Today().Sessions++; inRow++; hub.SaveData(); Rest();
                hub.Notice("Time for a break", "You focused for " + hub.Set.FocusMinutes + " minutes. Stand up and rest your eyes for " + (int)(Total / 60) + " minutes.", "OK", null, "Skip the break", Stop);
            }
            else { Stop(); hub.Notice("The break is over", Task != null && !Task.Done ? "Ready to go on with \"" + Task.Text + "\"?" : "Ready for the next round?", "Start", Start, "Later", null); }
        }
    }

    // ------------------------------------------------------------------ the engine behind the boxes
    public class Toolbox
    {
        public readonly Manager Mgr; public readonly ToolData Data; public readonly ScreenTime Time; public readonly FocusTimer Focus; public Config Set { get { return Mgr.Config; } }
        readonly string file; readonly DispatcherTimer timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        public Func<DateTime> Clock = () => DateTime.Now; DateTime last, day; double busy, sinceSave;
        public event Action Changed; public TodoTask Deleted; readonly List<Notice> waiting = new List<Notice>(), open = new List<Notice>();
        public static readonly int[][] Lengths = { new[] { 15, 3 }, new[] { 25, 5 }, new[] { 45, 10 }, new[] { 60, 15 } }; public static readonly int[] Rests = { 0, 30, 60, 90, 120 };
        public bool AskForget() { if (!Prompt.Sure("Delete the history?", "The screen time of all days is removed. This can't be undone.", "Delete")) return false; Time.Forget(); Tell(); return true; }
        public const double RestLength = 300; // this long away counts as a break

        public Toolbox(Manager m, string folder)
        {
            Mgr = m; file = Path.Combine(folder, "tasks.xml"); Data = ToolData.Load(file); Time = new ScreenTime(Path.Combine(folder, "Screen time")); Focus = new FocusTimer(this);
            last = Clock(); day = last.Date; timer.Tick += delegate { Tick(); };
        }

        public bool Has(string kind) { return Set.Boxes.Any(b => b.Kind == kind); }
        // Only works while one of its boxes exists.
        public void Wake()
        {
            bool on = Has("todo") || Has("focus") || Has("time");
            if (on && !timer.IsEnabled) { last = Clock(); timer.Start(); } else if (!on) timer.Stop();
            if (!Has("focus") && Focus.Now != FocusTimer.Phase.Ready) Focus.Stop();
        }

        public void Tell() { var c = Changed; if (c != null) c(); }
        public void SaveData() { Data.Save(file); }
        public void SaveAll() { SaveData(); Time.Save(); }

        void Tick()
        {
            var now = Clock(); double dt = Math.Max(0, Math.Min(3, (now - last).TotalSeconds)); last = now; // sleep does not count
            try
            {
                if (now.Date != day) { day = now.Date; Tell(); }
                bool here = Time.Tick(now, dt, Has("time") && !Set.TimePaused, Set.TimeIgnored);
                Focus.Tick(dt); BreakCheck(here, dt);
                if (Has("todo")) Remind(now);
                sinceSave += dt; if (sinceSave > 60 && Focus.Running) { sinceSave = 0; SaveData(); }
                if (waiting.Count > 0 && !Native.FullscreenAppRunning()) { foreach (var n in waiting.ToList()) Open(n); waiting.Clear(); }
            }
            catch (IOException) { /* a file is in use: the next save gets it */ }
            catch (UnauthorizedAccessException) { }
            foreach (var w in Mgr.Windows) if (w.Tool != null && w.IsVisible && !w.Cfg.Rolled) w.Tool.Tick();
        }

        public void BreakCheck(bool here, double dt)
        {
            if (!Has("focus") || Set.BreakReminder <= 0 || Focus.Now != FocusTimer.Phase.Ready || Presence.Idle() > RestLength) { busy = 0; return; }
            if (here) busy += dt;
            if (busy < Set.BreakReminder * 60) return;
            busy = 0; Notice("Time for a break", "You have been at the PC for " + Words.Length(Set.BreakReminder * 60) + ". Stretch, drink something, look out of the window.", "OK", null, "Turn off", delegate { Set.BreakReminder = 0; Mgr.Save(); });
        }

        public void Remind(DateTime now)
        {
            foreach (var t in Data.Tasks.Where(x => !x.Done && !x.Told && x.Timed && x.Due <= now).ToList())
            {
                var task = t; t.Told = true; SaveData(); Tell();
                Notice(t.Text, (now - t.Due).TotalMinutes < 2 ? "Now" : "Was due " + Words.Date(t, now), "Done", delegate { Finish(task, true); }, "In 10 minutes", delegate { task.Due = Words.Plain(Clock().AddMinutes(10)); task.Told = false; Commit(); });
            }
        }

        // tasks
        void Commit() { SaveData(); Tell(); }
        public void Add(TodoTask t) { Data.Tasks.Add(t); Commit(); }
        public void Finish(TodoTask t, bool done)
        {
            if (done && t.Repeat != "")
            {
                int step = t.Repeat == "day" ? 1 : 7; do t.Due = t.Due.AddDays(step); while (t.Due.Date <= Clock().Date);
                t.Told = false;
            }
            else { t.Done = done; t.DoneAt = done ? Words.Plain(Clock()) : DateTime.MinValue; }
            Commit();
        }
        public void Delete(TodoTask t) { Data.Tasks.Remove(t); Deleted = t; if (Focus.Task == t) Focus.Task = null; Commit(); }
        public void PutBack() { if (Deleted != null) { Data.Tasks.Add(Deleted); Deleted = null; Commit(); } }
        public void ClearDone(string box) { Data.Tasks.RemoveAll(t => t.Done && t.Box == box); Commit(); }
        public void Move(TodoTask t, DateTime due) { t.Due = due == DateTime.MinValue ? due : Words.Plain(due); t.Timed = false; t.Told = false; if (due == DateTime.MinValue) t.Repeat = ""; Commit(); }
        public void Edit(TodoTask t, string typed)
        {
            if (typed.Trim() == "") return; var n = Words.Read(typed, Clock());
            t.Text = n.Text; if (n.Dated) { t.Due = n.Due; t.Timed = n.Timed; t.Repeat = n.Repeat; t.Told = false; } Commit();
        }
        // Tasks of a list that was removed show up in the first one that is left.
        public List<TodoTask> In(BoxConfig b)
        {
            var lists = Set.Boxes.Where(x => x.Kind == "todo").ToList(); if (lists.Count == 0) return new List<TodoTask>();
            foreach (var t in Data.Tasks) if (!lists.Any(x => x.Id == t.Box)) t.Box = lists[0].Id;
            return Data.Tasks.Where(t => t.Box == b.Id).ToList();
        }
        // What has to be done now comes first, then things without a day, then later.
        public static List<TodoTask> Sorted(IEnumerable<TodoTask> tasks, DateTime now)
        { return tasks.OrderBy(t => !t.Dated ? 1 : t.Due.Date <= now.Date ? 0 : 2).ThenBy(t => t.Dated ? t.Due.Date : DateTime.MinValue).ThenBy(t => t.Timed ? 0 : 1).ThenBy(t => t.Due).ToList(); }

        public void FocusOn(TodoTask t) { if (!Has("focus")) Mgr.AddBox("focus"); Focus.Start(t); }

        // notices
        public void Notice(string title, string text, string yes, Action onYes, string no, Action onNo)
        {
            if (Set.Sounds) Chime.Play();
            var n = new Notice(this, title, text, yes, onYes, no, onNo);
            if (Native.FullscreenAppRunning()) waiting.Add(n); else Open(n); // never on top of a game or film
        }
        void Open(Notice n) { open.Add(n); n.Closed += delegate { open.Remove(n); Stack(); }; n.Show(); Stack(); }
        public IList<Notice> OpenNotices { get { return open; } }
        void Stack()
        {
            var a = SystemParameters.WorkArea; double y = a.Bottom - 16;
            foreach (var n in open) { n.Left = a.Right - n.ActualWidth - 16; y -= n.ActualHeight; n.Top = y; y -= 10; }
        }
        public void Close() { timer.Stop(); foreach (var n in open.ToList()) n.Close(); }
    }

    static class Chime
    {
        static System.Media.SoundPlayer player;
        public static void Play()
        {
            if (player == null)
            {
                const int rate = 22050; int n = rate * 9 / 10; var m = new MemoryStream(); var w = new BinaryWriter(m);
                w.Write(new[] { 'R', 'I', 'F', 'F' }); w.Write(36 + n * 2); w.Write("WAVEfmt ".ToCharArray()); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16); w.Write("data".ToCharArray()); w.Write(n * 2);
                for (int i = 0; i < n; i++)
                {
                    double t = i / (double)rate, u = t - 0.14;
                    double v = Math.Sin(2 * Math.PI * 659.3 * t) * Math.Exp(-7 * t) * Math.Min(1, t * 200) + (u < 0 ? 0 : Math.Sin(2 * Math.PI * 987.8 * u) * Math.Exp(-5 * u) * Math.Min(1, u * 200));
                    w.Write((short)(v * 5200));
                }
                m.Position = 0; player = new System.Media.SoundPlayer(m); player.Load();
            }
            player.Play();
        }
    }

    // A small message in the corner. It never takes the keyboard away from another program.
    public class Notice : Window
    {
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
        public readonly Button Yes, No;
        public Notice(Toolbox hub, string title, string text, string yes, Action onYes, string no, Action onNo)
        {
            WindowStyle = WindowStyle.None; AllowsTransparency = true; Background = null; ResizeMode = ResizeMode.NoResize; ShowInTaskbar = false; ShowActivated = false; Topmost = true; Width = 330; SizeToContent = SizeToContent.Height; Title = title; Resources = Look.Styles();
            WindowStartupLocation = WindowStartupLocation.Manual; Left = SystemParameters.WorkArea.Right - 346; Top = SystemParameters.WorkArea.Bottom - 140;
            var t = Theme.Get(hub.Set.Theme); Resources["Text"] = Look.B(t.Text); Resources["Muted"] = Look.B(t.Muted); FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"); FontSize = 13;
            var p = new StackPanel { Margin = new Thickness(16, 13, 16, 14) };
            p.Children.Add(Ui.Text(title, 14, "Text", FontWeights.SemiBold, true)); var b = Ui.Text(text, 12.5, "Muted", FontWeights.Normal, true); b.Margin = new Thickness(0, 3, 0, 11); p.Children.Add(b);
            var row = new StackPanel { Orientation = Orientation.Horizontal }; p.Children.Add(row);
            Yes = Ui.Pill(yes, Look.B("#38BDF8"), Brushes.Black, delegate { Close(); if (onYes != null) onYes(); }); No = Ui.Pill(no, Look.B(t.Text, 0.12), Look.B(t.Text), delegate { Close(); if (onNo != null) onNo(); }); No.Margin = new Thickness(8, 0, 0, 0); row.Children.Add(Yes); row.Children.Add(No);
            Content = new Border { Background = Look.B(t.Glass ? "#202020" : t.Back, 0.97), BorderBrush = t.Glass ? Look.FrostEdge() : Look.B(t.Muted, 0.3), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(12), Child = p };
            SourceInitialized += delegate { var h = new WindowInteropHelper(this).Handle; Native.SetWindowLong(h, -20, Native.GetWindowLong(h, -20) | 0x08000080); }; // no activation, not in Alt+Tab
            if (Spring.Enabled) { Opacity = 0; Loaded += delegate { BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(220))); }; }
        }
    }

    // ------------------------------------------------------------------ building blocks
    static class Ui
    {
        public static TextBlock Text(string s, double size, string color, FontWeight w, bool wrap = false)
        {
            var t = new TextBlock { Text = s, FontSize = size, FontWeight = w, VerticalAlignment = VerticalAlignment.Center, TextTrimming = wrap ? TextTrimming.None : TextTrimming.CharacterEllipsis, TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap };
            t.SetResourceReference(TextBlock.ForegroundProperty, color); return t;
        }
        public static Button Pill(string s, Brush back, Brush text, Action act)
        {
            var b = new Button { Content = s, Background = back, Foreground = text, FontSize = 12, FontWeight = FontWeights.SemiBold, Padding = new Thickness(14, 5, 14, 6), Cursor = Cursors.Hand, Template = (ControlTemplate)System.Windows.Markup.XamlReader.Parse(
@"<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Button'>
<Border x:Name='b' Background='{TemplateBinding Background}' CornerRadius='8' Padding='{TemplateBinding Padding}'><ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.85'/></Trigger></ControlTemplate.Triggers></ControlTemplate>") };
            b.Click += delegate { act(); }; return b;
        }
        public static void Hover(Border r)
        {
            r.Background = Brushes.Transparent; r.CornerRadius = new CornerRadius(6);
            r.MouseEnter += delegate { r.SetResourceReference(Border.BackgroundProperty, "Hover"); }; r.MouseLeave += delegate { r.Background = Brushes.Transparent; };
        }
        public static MenuItem Item(string text, Action act, bool check = false) { var m = new MenuItem { Header = text.Replace("_", "__"), IsChecked = check }; m.Click += delegate { act(); }; return m; }
    }

    // The inside of a box that is not about files.
    public abstract class ToolView : Border
    {
        protected readonly BoxWindow Box; protected readonly Toolbox Hub; protected Config Set { get { return Hub.Set; } }
        protected ToolView(BoxWindow b, Toolbox h) { Box = b; Hub = h; Margin = new Thickness(5, 0, 5, 8); Action c = Refresh; Hub.Changed += c; b.Closed += delegate { Hub.Changed -= c; }; }
        public static ToolView Make(BoxWindow b, Toolbox h) { return b.Cfg.Kind == "todo" ? new TodoView(b, h) : b.Cfg.Kind == "focus" ? new FocusView(b, h) : b.Cfg.Kind == "time" ? (ToolView)new TimeView(b, h) : null; }
        public string Count = "";
        public abstract void Refresh();
        public virtual void Tick() { }
        public abstract void Menu(ContextMenu m);
        protected Button Glyph(string g, string tip, Action act) { var b = new Button { Content = g, ToolTip = tip, Style = (Style)Box.Resources["Glyph"], VerticalAlignment = VerticalAlignment.Center }; AutomationProperties.SetName(b, tip); b.Click += delegate { act(); }; return b; }
        protected ContextMenu Popup() { return new ContextMenu { Resources = Box.Resources, PlacementTarget = Box, Placement = PlacementMode.MousePoint }; }
        protected static Border Scroller(UIElement inside, out SmoothScroll smooth)
        {
            var r = new Border { Background = Brushes.Transparent, Child = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = inside, Focusable = false } }; smooth = new SmoothScroll(r); return r;
        }
    }

    // ------------------------------------------------------------------ to-do box
    public class TodoView : ToolView
    {
        public readonly TextBox Input = new TextBox { BorderThickness = new Thickness(0), Background = Brushes.Transparent, FontSize = 12.5, VerticalContentAlignment = VerticalAlignment.Center };
        readonly TextBlock hint, found; readonly StackPanel rows = new StackPanel(); readonly SmoothScroll smooth; bool showDone, editing;

        public TodoView(BoxWindow b, Toolbox h) : base(b, h)
        {
            var root = new DockPanel(); Child = root;
            Input.SetResourceReference(Control.ForegroundProperty, "Text"); Input.SetResourceReference(TextBoxBase.CaretBrushProperty, "Text"); AutomationProperties.SetName(Input, "Add a task");
            hint = Ui.Text("Add a task, like: call mum tomorrow 3pm", 12, "Muted", FontWeights.Normal); hint.IsHitTestVisible = false; hint.Margin = new Thickness(3, 0, 0, 0);
            found = Ui.Text("", 11.5, "Muted", FontWeights.SemiBold); found.Margin = new Thickness(6, 0, 2, 0); DockPanel.SetDock(found, Dock.Right);
            var plus = Ui.Text("\uE710", 11, "Muted", FontWeights.Normal); plus.FontFamily = new FontFamily("Segoe MDL2 Assets"); plus.Margin = new Thickness(2, 0, 6, 0);
            var line = new DockPanel(); line.Children.Add(plus); line.Children.Add(found); var g = new Grid(); g.Children.Add(Input); g.Children.Add(hint); line.Children.Add(g);
            var field = new Border { Background = Look.B("#808080", 0.16), CornerRadius = new CornerRadius(8), Padding = new Thickness(7, 5, 7, 5), Margin = new Thickness(4, 0, 4, 5), Child = line, Cursor = Cursors.IBeam }; DockPanel.SetDock(field, Dock.Top); root.Children.Add(field);
            field.MouseLeftButtonDown += delegate { Input.Focus(); };
            Input.TextChanged += delegate { hint.Visibility = Input.Text == "" ? Visibility.Visible : Visibility.Hidden; found.Text = Input.Text == "" ? "" : Words.Date(Words.Read(Input.Text, Hub.Clock()), Hub.Clock()); };
            Input.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) Input.Text = ""; if (e.Key != Key.Enter || Input.Text.Trim() == "") return;
                var t = Words.Read(Input.Text, Hub.Clock()); t.Box = Box.Cfg.Id; Input.Text = ""; e.Handled = true; Hub.Add(t);
            };
            root.Children.Add(Scroller(rows, out smooth)); Refresh();
        }

        public override void Refresh()
        {
            if (editing) return; var all = Hub.In(Box.Cfg); var now = Hub.Clock(); var todo = Toolbox.Sorted(all.Where(t => !t.Done), now); var done = all.Where(t => t.Done).OrderByDescending(t => t.DoneAt).ToList();
            rows.Children.Clear(); foreach (var t in todo) rows.Children.Add(Row(t, now));
            if (todo.Count == 0) { var e = Ui.Text(done.Count > 0 ? "All done. Nice!" : "Nothing to do", 12.5, "Muted", FontWeights.Normal); e.Margin = new Thickness(9, 5, 0, 6); rows.Children.Add(e); }
            if (done.Count > 0)
            {
                var head = new Border { Padding = new Thickness(9, 4, 9, 4), Margin = new Thickness(0, 3, 0, 0), Cursor = Cursors.Hand, Child = Ui.Text((showDone ? "\u25BE " : "\u25B8 ") + "Done (" + done.Count + ")", 11.5, "Muted", FontWeights.SemiBold) }; Ui.Hover(head);
                head.MouseLeftButtonUp += delegate { showDone = !showDone; Refresh(); }; rows.Children.Add(head); if (showDone) foreach (var t in done.Take(50)) rows.Children.Add(Row(t, now));
            }
            Count = todo.Count == 0 ? "" : todo.Count.ToString(); Box.ShowCount();
        }

        Border Row(TodoTask t, DateTime now)
        {
            var p = new DockPanel(); var r = new Border { Child = p, Padding = new Thickness(2, 1, 8, 1), MinHeight = 28 }; Ui.Hover(r);
            var check = Glyph(t.Done ? "\uE930" : "\uEA3A", t.Done ? "Not done yet" : "Done: " + t.Text, delegate { }); check.FontSize = 14; check.Foreground = Look.B(Box.Cfg.Color); p.Children.Add(check);
            check.Click += delegate
            {
                if (t.Done || !Spring.Enabled) { Hub.Finish(t, !t.Done); return; }
                check.IsEnabled = false; check.Content = "\uE930"; var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(230)) { BeginTime = TimeSpan.FromMilliseconds(130) }; fade.Completed += delegate { Hub.Finish(t, true); }; r.BeginAnimation(OpacityProperty, fade);
            };
            bool late = !t.Done && t.Dated && (t.Timed ? t.Due < now : t.Due.Date < now.Date); var when = Ui.Text(t.Done ? "" : Words.Date(t, now), 11, "Muted", FontWeights.Normal); if (late) when.Foreground = Look.B(Set.Theme == "Light" ? "#B3261E" : "#FF8A80"); when.Margin = new Thickness(8, 0, 0, 0); DockPanel.SetDock(when, Dock.Right); p.Children.Add(when);
            if (t.Seconds >= 60) { var spent = Ui.Text(Words.Length(t.Seconds), 11, "Muted", FontWeights.Normal); spent.ToolTip = "Focus time"; spent.Margin = new Thickness(8, 0, 0, 0); DockPanel.SetDock(spent, Dock.Right); p.Children.Add(spent); }
            var text = Ui.Text(t.Text, 12.5, t.Done ? "Muted" : "Text", FontWeights.Normal, true); text.Margin = new Thickness(3, 3, 0, 4); if (t.Done) text.TextDecorations = TextDecorations.Strikethrough; p.Children.Add(text);
            r.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { if (e.ClickCount == 2 && !t.Done) { e.Handled = true; Edit(t, p, text); } };
            r.MouseRightButtonUp += delegate(object s, MouseButtonEventArgs e)
            {
                e.Handled = true; var m = Popup(); var today = Hub.Clock().Date;
                if (!t.Done)
                {
                    m.Items.Add(Ui.Item("Focus on this", delegate { Hub.FocusOn(t); })); m.Items.Add(new Separator());
                    m.Items.Add(Ui.Item("Today", delegate { Hub.Move(t, today); }, t.Dated && t.Due.Date == today)); m.Items.Add(Ui.Item("Tomorrow", delegate { Hub.Move(t, today.AddDays(1)); }, t.Dated && t.Due.Date == today.AddDays(1))); m.Items.Add(Ui.Item("Next week", delegate { Hub.Move(t, today.AddDays(7)); })); m.Items.Add(Ui.Item("No date", delegate { Hub.Move(t, DateTime.MinValue); }, !t.Dated));
                    m.Items.Add(new Separator()); m.Items.Add(Ui.Item("Edit", delegate { Edit(t, p, text); }));
                }
                m.Items.Add(Ui.Item("Delete", delegate { Hub.Delete(t); })); m.IsOpen = true;
            };
            return r;
        }

        void Edit(TodoTask t, DockPanel p, TextBlock text)
        {
            if (editing) return; editing = true; var e = new TextBox { Text = t.Text, FontSize = 12.5, BorderThickness = new Thickness(0), Background = Look.B("#808080", 0.2), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(1, 2, 1, 2) };
            e.SetResourceReference(Control.ForegroundProperty, "Text"); e.SetResourceReference(TextBoxBase.CaretBrushProperty, "Text"); AutomationProperties.SetName(e, "Edit task"); p.Children.Remove(text); p.Children.Add(e); bool over = false;
            Action<bool> end = delegate(bool keep) { if (over) return; over = true; editing = false; if (keep && e.Text.Trim() != t.Text) Hub.Edit(t, e.Text); Refresh(); };
            e.PreviewKeyDown += delegate(object s, KeyEventArgs k) { if (k.Key == Key.Enter || k.Key == Key.Escape) { k.Handled = true; end(k.Key == Key.Enter); } }; e.LostKeyboardFocus += delegate { end(true); };
            Dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate { Box.Activate(); e.Focus(); e.SelectAll(); }));
        }

        public override void Menu(ContextMenu m)
        {
            if (Hub.Deleted != null) m.Items.Add(Ui.Item("Put back \"" + (Hub.Deleted.Text.Length > 28 ? Hub.Deleted.Text.Substring(0, 27) + "\u2026" : Hub.Deleted.Text) + "\"", Hub.PutBack));
            var c = Ui.Item("Clear finished tasks", delegate { Hub.ClearDone(Box.Cfg.Id); }); c.IsEnabled = Hub.In(Box.Cfg).Any(t => t.Done); m.Items.Add(c);
            m.Items.Add(Ui.Item("Sound with reminders", delegate { Set.Sounds = !Set.Sounds; Hub.Mgr.Save(); }, Set.Sounds));
        }
    }

    // ------------------------------------------------------------------ focus box
    public class FocusView : ToolView
    {
        class Ring : FrameworkElement
        {
            public double Part = 1; public Brush Color = Brushes.White;
            protected override void OnRender(DrawingContext d)
            {
                double w = Math.Max(4, ActualWidth * 0.06), r = ActualWidth / 2 - w / 2; if (r <= 0) return; var c = new Point(ActualWidth / 2, ActualHeight / 2);
                d.DrawEllipse(null, new Pen(Look.B("#808080", 0.28), w), c, r, r); if (Part <= 0.001) return;
                var pen = new Pen(Color, w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; if (Part >= 0.999) { d.DrawEllipse(null, pen, c, r, r); return; }
                double a = Part * 2 * Math.PI; var g = new StreamGeometry(); using (var x = g.Open()) { x.BeginFigure(new Point(c.X, c.Y - r), false, false); x.ArcTo(new Point(c.X + Math.Sin(a) * r, c.Y - Math.Cos(a) * r), new Size(r, r), 0, Part > 0.5, SweepDirection.Clockwise, true, false); } d.DrawGeometry(null, pen, g);
            }
        }
        readonly Ring ring = new Ring(); readonly TextBlock clock, phase, about, today; readonly StackPanel side = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 4, 0) }; readonly Grid dial = new Grid { Margin = new Thickness(9, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }; readonly StackPanel buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 9, 0, 0) }; string shown = "";
        public Button Main;

        public FocusView(BoxWindow b, Toolbox h) : base(b, h)
        {
            var root = new DockPanel(); Child = root; clock = Ui.Text("", 22, "Text", FontWeights.SemiBold); clock.HorizontalAlignment = HorizontalAlignment.Center; dial.Children.Add(ring); dial.Children.Add(clock); root.Children.Add(dial); root.Children.Add(side);
            phase = Ui.Text("", 14, "Text", FontWeights.SemiBold); about = Ui.Text("", 12, "Muted", FontWeights.Normal, true); about.MaxHeight = 34; about.TextTrimming = TextTrimming.CharacterEllipsis; today = Ui.Text("", 11, "Muted", FontWeights.Normal); today.Margin = new Thickness(0, 7, 0, 0); side.Children.Add(phase); side.Children.Add(about); side.Children.Add(buttons); side.Children.Add(today);
            SizeChanged += delegate { double s = Math.Max(40, Math.Min(ActualHeight - 6, ActualWidth * 0.44)); dial.Width = dial.Height = s; clock.FontSize = s * 0.23; today.Visibility = ActualHeight < 105 ? Visibility.Collapsed : Visibility.Visible; }; Refresh();
        }
        public override void Refresh()
        {
            var f = Hub.Focus; bool ready = f.Now == FocusTimer.Phase.Ready; phase.Text = ready ? "Ready to focus" : (f.Now == FocusTimer.Phase.Focus ? "Focus" : "Break") + (f.Running ? "" : " (paused)");
            about.Text = f.Now == FocusTimer.Phase.Break ? "Rest your eyes" : f.Task != null && !f.Task.Done ? f.Task.Text : ready ? Set.FocusMinutes + " min, then " + Set.BreakMinutes + " min break" : "Keep going";
            ring.Color = Look.B(f.Now == FocusTimer.Phase.Break ? "#34D399" : Box.Cfg.Color); buttons.Children.Clear();
            Main = Ui.Pill(f.Running ? "Pause" : ready ? "Start" : "Resume", ring.Color, Brushes.Black, delegate { if (f.Running) f.Pause(); else f.Start(); }); buttons.Children.Add(Main);
            if (!ready) { var s = Glyph("\uE893", f.Now == FocusTimer.Phase.Focus ? "Skip to the break" : "Skip the break", f.Skip); s.Margin = new Thickness(6, 0, 0, 0); buttons.Children.Add(s); buttons.Children.Add(Glyph("\uE71A", "Stop", f.Stop)); }
            shown = ""; Tick();
        }
        public override void Tick()
        {
            string s = Words.Clock(Hub.Focus.Left); if (s == shown) return; shown = s; clock.Text = s; ring.Part = Hub.Focus.Total <= 0 ? 0 : Hub.Focus.Left / Hub.Focus.Total; ring.InvalidateVisual(); var d = Hub.Data.Today(); today.Text = d.Seconds < 60 ? "No focus time yet today" : "Today: " + Words.Length(d.Seconds) + (d.Sessions > 0 ? ", " + d.Sessions + (d.Sessions == 1 ? " round" : " rounds") : "");
        }
        public override void Menu(ContextMenu m)
        {
            var l = new MenuItem { Header = "Length" }; m.Items.Add(l);
            foreach (var p in Toolbox.Lengths) { var v = p; l.Items.Add(Ui.Item(v[0] + " min focus, " + v[1] + " min break", delegate { Set.FocusMinutes = v[0]; Set.BreakMinutes = v[1]; Hub.Mgr.Save(); Hub.Focus.Resize(); }, Set.FocusMinutes == v[0] && Set.BreakMinutes == v[1])); }
            var r = new MenuItem { Header = "Remind me to take a break" }; m.Items.Add(r); foreach (int n in Toolbox.Rests) { int v = n; r.Items.Add(Ui.Item(v == 0 ? "Never" : "After " + Words.Length(v * 60) + " at the PC", delegate { Set.BreakReminder = v; Hub.Mgr.Save(); }, Set.BreakReminder == v)); }
            if (Hub.Focus.Task != null) m.Items.Add(Ui.Item("Without a task", delegate { Hub.Focus.Task = null; Hub.Tell(); })); m.Items.Add(Ui.Item("Sound", delegate { Set.Sounds = !Set.Sounds; Hub.Mgr.Save(); }, Set.Sounds));
        }
    }

    // ------------------------------------------------------------------ screen time box
    public class TimeView : ToolView
    {
        class Line { public Border Row; public TextBlock Time; public ScaleTransform Bar; }
        readonly TextBlock total, which; readonly UniformGrid week = new UniformGrid { Rows = 1, Width = 154, Height = 52 }; readonly StackPanel rows = new StackPanel(); readonly SmoothScroll smooth; readonly Dictionary<string, Line> lines = new Dictionary<string, Line>(StringComparer.OrdinalIgnoreCase); int back, ticks; string color;

        public TimeView(BoxWindow b, Toolbox h) : base(b, h)
        {
            var root = new DockPanel(); Child = root; var head = new DockPanel { Margin = new Thickness(9, 0, 7, 6) }; DockPanel.SetDock(head, Dock.Top); DockPanel.SetDock(week, Dock.Right); head.Children.Add(week); root.Children.Add(head);
            total = Ui.Text("", 20, "Text", FontWeights.SemiBold); which = Ui.Text("", 11.5, "Muted", FontWeights.Normal); var l = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; l.Children.Add(total); l.Children.Add(which); head.Children.Add(l); root.Children.Add(Scroller(rows, out smooth)); Refresh();
        }
        public override void Tick() { if (++ticks % 2 == 0) Refresh(); }

        public override void Refresh()
        {
            var en = CultureInfo.GetCultureInfo("en-US"); var today = Hub.Clock().Date; Func<int, double> sum = n => Hub.Time.Total(today.AddDays(-n)); var all = Enumerable.Range(0, 7).Select(sum).ToArray(); double most = Math.Max(3600, all.Max()); week.Children.Clear(); if (color != Box.Cfg.Color) { color = Box.Cfg.Color; lines.Clear(); }
            for (int i = 6; i >= 0; i--)
            {
                int n = i; var day = today.AddDays(-i); var bar = new Border { Height = Math.Max(3, 34 * all[i] / most), Width = 12, CornerRadius = new CornerRadius(3), Background = Look.B(Box.Cfg.Color, i == back ? 1 : 0.4), VerticalAlignment = VerticalAlignment.Bottom }; var name = Ui.Text(day.ToString("ddd", en).Substring(0, 2), 9.5, i == back ? "Text" : "Muted", FontWeights.Normal); name.HorizontalAlignment = HorizontalAlignment.Center;
                var p = new Grid { Background = Brushes.Transparent, Cursor = Cursors.Hand, ToolTip = day.ToString("dddd", en) + ": " + Words.Length(all[i]) }; p.RowDefinitions.Add(new RowDefinition()); p.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); Grid.SetRow(name, 1); p.Children.Add(bar); p.Children.Add(name); p.MouseLeftButtonUp += delegate { back = n; Refresh(); }; week.Children.Add(p);
            }
            total.Text = Words.Length(all[back]); which.Text = (back == 0 ? "Today" : back == 1 ? "Yesterday" : today.AddDays(-back).ToString("dddd", en)) + (Set.TimePaused ? " (paused)" : "");
            var apps = Hub.Time.Apps(today.AddDays(-back)).Where(a => a.Seconds >= 1 && !Set.TimeIgnored.Any(x => Config.Same(x, a.Path))).OrderByDescending(a => a.Seconds).Take(30).ToList(); double top = apps.Count == 0 ? 1 : apps[0].Seconds; var want = apps.Select(a => LineOf(a)).ToList();
            for (int i = 0; i < apps.Count; i++) { want[i].Time.Text = Words.Length(apps[i].Seconds); want[i].Bar.ScaleX = apps[i].Seconds / top; }
            if (apps.Count > 0 ? !rows.Children.Cast<UIElement>().SequenceEqual(want.Select(x => (UIElement)x.Row)) : true)
            { rows.Children.Clear(); foreach (var x in want) rows.Children.Add(x.Row); if (apps.Count == 0) { var e = Ui.Text(back == 0 ? "Your programs show up here as you use them" : "Nothing was counted on this day", 12, "Muted", FontWeights.Normal, true); e.Margin = new Thickness(9, 3, 6, 0); rows.Children.Add(e); } }
        }

        Line LineOf(ScreenTime.App a)
        {
            Line l; if (lines.TryGetValue(a.Path, out l)) return l; lines[a.Path] = l = new Line(); var p = new DockPanel(); l.Row = new Border { Child = p, Padding = new Thickness(9, 4, 9, 5), ToolTip = a.Name }; Ui.Hover(l.Row); AutomationProperties.SetName(l.Row, a.Name);
            var pic = new Image { Width = 20, Height = 20, Margin = new Thickness(0, 0, 9, 0) }; if (File.Exists(a.Path)) { var i = new Item { FullPath = a.Path, Name = a.Name }; pic.SetBinding(Image.SourceProperty, new System.Windows.Data.Binding("Icon") { Source = i }); Icons.Request(i); } p.Children.Add(pic);
            l.Bar = new ScaleTransform(0, 1); var track = new Grid { Height = 3, Margin = new Thickness(0, 4, 0, 0) }; track.Children.Add(new Border { Background = Look.B("#808080", 0.22), CornerRadius = new CornerRadius(1.5) }); track.Children.Add(new Border { Background = Look.B(Box.Cfg.Color, 0.9), CornerRadius = new CornerRadius(1.5), RenderTransform = l.Bar }); DockPanel.SetDock(track, Dock.Bottom);
            var right = new DockPanel(); l.Time = Ui.Text("", 11, "Muted", FontWeights.Normal); l.Time.Margin = new Thickness(8, 0, 0, 0); DockPanel.SetDock(l.Time, Dock.Right); right.Children.Add(track); right.Children.Add(l.Time); right.Children.Add(Ui.Text(a.Name, 12.5, "Text", FontWeights.Normal)); p.Children.Add(right);
            l.Row.MouseRightButtonUp += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; var m = Popup(); m.Items.Add(Ui.Item("Don't count " + a.Name, delegate { Set.TimeIgnored.Add(a.Path); Hub.Mgr.Save(); Refresh(); })); m.IsOpen = true; };
            return l;
        }

        public override void Menu(ContextMenu m)
        {
            m.Items.Add(Ui.Item("Pause counting", delegate { Set.TimePaused = !Set.TimePaused; Hub.Mgr.Save(); Refresh(); }, Set.TimePaused));
            if (Set.TimeIgnored.Count > 0) { var c = new MenuItem { Header = "Count again" }; foreach (string p in Set.TimeIgnored) { string path = p; c.Items.Add(Ui.Item(Path.GetFileNameWithoutExtension(p), delegate { Set.TimeIgnored.Remove(path); Hub.Mgr.Save(); Refresh(); })); } m.Items.Add(c); }
            m.Items.Add(Ui.Item("Delete the history\u2026", delegate { Hub.AskForget(); }));
        }
    }
}
