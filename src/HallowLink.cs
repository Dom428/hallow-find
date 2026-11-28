// Hallow Find - Hallow commands: what the running Hallow apps offer in Hallow Hub's one tray icon. Each app's pipe
// ("HallowFamily.<App>.<user>") is asked for "menu" (the same reply Hub reads: {"app":..,"items":[{"id","label","checked"?,"enabled"?}]})
// and picking an item sends "invoke <id>". Plus "Open Hallow <App>": "open" over the pipe when it runs, its exe when it's
// installed but closed. Nothing is ever asked of an app that isn't running.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Web.Script.Serialization;

namespace HallowFind
{
    public interface IFamilyLink
    {
        List<string> Running();                       // apps whose pipe is open now (never "Find")
        List<string> Installed();                     // apps installed in %LOCALAPPDATA%\Programs\Hallow <App>
        string Send(string app, string line, int ms); // null = not running / no answer
        string Exe(string app);
    }

    public class HallowItem { public string App, Id, Label; public bool? Checked; }

    public class RealFamilyLink : IFamilyLink
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct FindData
        {
            public uint Attributes; public System.Runtime.InteropServices.ComTypes.FILETIME Created, Accessed, Written;
            public uint SizeHigh, SizeLow, Reserved0, Reserved1;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 14)] public string ShortName;
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr FindFirstFile(string name, out FindData d);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool FindNextFile(IntPtr h, out FindData d);
        [DllImport("kernel32.dll")] static extern bool FindClose(IntPtr h);

        public List<string> Running()
        {
            var r = new List<string>(); const string pre = "HallowFamily."; var post = "." + Environment.UserName;
            FindData d; var h = FindFirstFile(@"\\.\pipe\*", out d);
            if (h == IntPtr.Zero || h == new IntPtr(-1)) return r;
            try
            {
                int n = 0;
                do
                {
                    var p = d.Name ?? "";
                    if (p.Length > pre.Length + post.Length && p.StartsWith(pre, StringComparison.OrdinalIgnoreCase) && p.EndsWith(post, StringComparison.OrdinalIgnoreCase))
                    {
                        var app = p.Substring(pre.Length, p.Length - pre.Length - post.Length);
                        if (app.Length <= 24 && app.All(char.IsLetterOrDigit) && !app.Equals("Find", StringComparison.OrdinalIgnoreCase) && !r.Contains(app, StringComparer.OrdinalIgnoreCase)) r.Add(app);
                    }
                } while (++n < 5000 && FindNextFile(h, out d));
            }
            finally { FindClose(h); }
            return r;
        }
        public string Exe(string app) { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Hallow " + app, "Hallow" + app + ".exe"); }
        public List<string> Installed()
        {
            var r = new List<string>();
            try
            {
                var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");
                if (!Directory.Exists(root)) return r;
                foreach (var d in Directory.GetDirectories(root, "Hallow *"))
                {
                    var app = Path.GetFileName(d).Substring(7).Replace(" ", "");
                    if (app.Length == 0 || app.Equals("Find", StringComparison.OrdinalIgnoreCase) || app.Equals("Setup", StringComparison.OrdinalIgnoreCase)) continue;
                    if (File.Exists(Exe(app))) r.Add(app);
                }
            }
            catch { }
            return r;
        }
        public string Send(string app, string line, int ms) { return Family.Send(app, line, ms); }
    }

    public class HallowCommands
    {
        public readonly IFamilyLink Link;
        public volatile List<HallowItem> Items = new List<HallowItem>();
        public volatile List<string> RunningApps = new List<string>(), InstalledApps = new List<string>();
        public DateTime Fetched = DateTime.MinValue;
        volatile bool fetching;
        public HallowCommands(IFamilyLink link) { Link = link; }

        public static string Pretty(string app) { return "Hallow " + app; }

        // asks every running app for its menu (in parallel, ~0.4 s at most); done() when finished
        public void Refresh(Action done)
        {
            if (fetching) return; fetching = true;
            new Thread(() =>
            {
                try { RefreshNow(); }
                finally { fetching = false; if (done != null) try { done(); } catch { } }
            }) { IsBackground = true, Name = "hallow menus" }.Start();
        }
        public void RefreshNow()
        {
            List<string> running, installed;
            try { running = Link.Running(); } catch { running = new List<string>(); }
            try { installed = Link.Installed(); } catch { installed = new List<string>(); }
            var items = new List<HallowItem>(); var gate = new object(); var threads = new List<Thread>();
            foreach (var app in running.Take(30))
            {
                var a = app;
                var th = new Thread(() =>
                {
                    var r = Link.Send(a, "menu", 400);
                    var got = ParseMenu(a, r);
                    lock (gate) items.AddRange(got);
                }) { IsBackground = true };
                th.Start(); threads.Add(th);
            }
            var until = DateTime.UtcNow.AddMilliseconds(900);
            foreach (var th in threads) th.Join(Math.Max(1, (int)(until - DateTime.UtcNow).TotalMilliseconds));
            lock (gate) Items = items.OrderBy(i => i.App, StringComparer.OrdinalIgnoreCase).ToList();
            RunningApps = running; InstalledApps = installed; Fetched = DateTime.UtcNow;
        }

        // Hub's menu format; separators, disabled items and bad replies are left out
        public static List<HallowItem> ParseMenu(string app, string reply)
        {
            var l = new List<HallowItem>();
            if (reply == null || !reply.StartsWith("ok {")) return l;
            try
            {
                var d = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(reply.Substring(3));
                object items; if (d == null || !d.TryGetValue("items", out items)) return l;
                var arr = items as System.Collections.ArrayList; if (arr == null) return l;
                foreach (var o in arr.Cast<object>().Take(24))
                {
                    var it = o as Dictionary<string, object>; if (it == null) continue;
                    object id, label, en, chk;
                    if (!it.TryGetValue("id", out id) || !(id is string) || (string)id == "-" || ((string)id).Length == 0) continue;
                    if (it.TryGetValue("enabled", out en) && en is bool && !(bool)en) continue;
                    if (!it.TryGetValue("label", out label) || !(label is string)) continue;
                    var hi = new HallowItem { App = app, Id = (string)id, Label = ((string)label).Replace("&", "").Trim() };
                    if (it.TryGetValue("checked", out chk) && chk is bool) hi.Checked = (bool)chk;
                    if (hi.Label.Length > 0 && hi.Id.IndexOfAny(new[] { ' ', '\n', '\r' }) < 0) l.Add(hi);
                }
            }
            catch { }
            return l;
        }

        public string Invoke(HallowItem it)
        {
            var r = Link.Send(it.App, "invoke " + it.Id, 4000);
            if (r == null) return Pretty(it.App) + " didn't answer.";
            return r == "ok" || r.StartsWith("ok ") ? null : Pretty(it.App) + ": " + (r.StartsWith("error ") ? r.Substring(6) : r);
        }
        // "Open Hallow X": asks it to show itself when it runs, else starts its exe (through the launcher, so tests only record it)
        public string Open(string app, ILauncher launcher)
        {
            if (RunningApps.Contains(app, StringComparer.OrdinalIgnoreCase))
            {
                var r = Link.Send(app, "open", 3000);
                if (r == "ok" || (r != null && r.StartsWith("ok "))) return null;
            }
            var exe = Link.Exe(app);
            return launcher.Open(exe);
        }
    }

    // tests and --snap: made-up apps and menus, nothing real is contacted
    public class FakeFamilyLink : IFamilyLink
    {
        public readonly Dictionary<string, string> Menus = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public readonly List<string> InstalledList = new List<string>();
        public readonly List<string> Sent = new List<string>();
        public List<string> Running() { return Menus.Keys.ToList(); }
        public List<string> Installed() { return InstalledList.ToList(); }
        public string Exe(string app) { return @"C:\FakePrograms\Hallow " + app + "\\Hallow" + app + ".exe"; }
        public string Send(string app, string line, int ms)
        {
            lock (Sent) Sent.Add(app + ": " + line);
            string m; if (!Menus.TryGetValue(app, out m)) return null;
            if (line == "menu") return m;
            if (line.StartsWith("invoke ")) return m.Contains("\"id\":\"" + line.Substring(7) + "\"") ? "ok" : "error unknown item";
            if (line == "open") return "ok";
            return "error unknown command";
        }
        public static FakeFamilyLink Sample()
        {
            var f = new FakeFamilyLink();
            f.Menus["Display"] = "ok {\"app\":\"Display\",\"items\":[{\"id\":\"flyout\",\"label\":\"Brightness...\"},{\"id\":\"-\"},{\"id\":\"night\",\"label\":\"Night mode\",\"checked\":false},{\"id\":\"only\",\"label\":\"Only this screen\",\"checked\":false},{\"id\":\"layout-restore\",\"label\":\"Put windows back\"},{\"id\":\"profile-restore\",\"label\":\"Stop the game profile\",\"enabled\":false}]}";
            f.Menus["Mixer"] = "ok {\"app\":\"Mixer\",\"items\":[{\"id\":\"mute\",\"label\":\"Mute all\",\"checked\":false},{\"id\":\"preset-1\",\"label\":\"Preset: Gaming\"},{\"id\":\"preset-2\",\"label\":\"Preset: Music\"}]}";
            f.Menus["Capture"] = "ok {\"app\":\"Capture\",\"items\":[{\"id\":\"region\",\"label\":\"Capture a region\"},{\"id\":\"history\",\"label\":\"Clipboard history\"}]}";
            f.InstalledList.AddRange(new[] { "Display", "Mixer", "Capture", "Vault" });
            return f;
        }
    }
}
