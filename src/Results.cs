// Hallow Find - one search across everything: Calculator (first when the text is a sum), Apps, Files & folders, Settings (Windows'
// pages), Hallow (commands from the running Hallow apps) and Web. Prefixes narrow it: "= 2+2" sums only, "> night" Hallow only,
// "g cats" / "ddg" / "b" / "br" / "?" the web only. Launching goes through ILauncher, so tests and test mode only record it.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;

namespace HallowFind
{
    public static class Groups
    {
        public const string Calc = "Calculator", Apps = "Apps", Files = "Files & folders", Settings = "Settings", Hallow = "Hallow", Web = "Web";
        public static readonly string[] Order = { Apps, Files, Settings, Hallow, Calc, Web };
    }

    public class Result
    {
        public string Group, Title, Sub, Fa;
        public string Target;      // what Enter opens (path, URL, ms-settings:, shell:AppsFolder\...)
        public string Path;        // a file or folder whose containing folder Ctrl+Enter opens
        public string Copy;        // the calculator: Enter copies this
        public HallowItem Hallow;  // a Hallow command (invoke)
        public string OpenApp;     // "Open Hallow <App>"
        public AppEntry App;
        public bool IsDir; public string Ext;
        public int Score;
        public List<string> Highlight; // words to show in bold in the title
        public string Hint { get { return Copy != null ? "Copy" : Hallow != null ? "Run" : Group == Groups.Web ? "Search" : App != null ? "Run" : "Open"; } }
    }

    public class SearchResults
    {
        public string Text;
        public List<Result> Items = new List<Result>();
        public Dictionary<string, int> GroupTotals = new Dictionary<string, int>();
        public int FileTotal; public double FileMs; public bool FileRefined;
        public List<string> Problems = new List<string>();
        public List<string> Notes = new List<string>();      // not problems, just worth saying (a regex search that hit its time limit)
        public string Mode = "all";   // all | calc | hallow | web | empty | scoped
        public string Scope;          // --in <folder>: the folder searched (shown as a chip; null = everywhere)
        public bool ScopeMissing;     // that folder isn't in the index
    }

    public interface ILauncher
    {
        string Open(string target);         // null = ok, else what went wrong
        string ShowInFolder(string path);
        string CopyText(string text);
        string CopyFile(string path);       // the file itself, as Explorer's Ctrl+C does
        string Properties(string path);     // Windows' Properties window
        string OpenWith(string path);       // Windows' "Open with" dialog
        string Recycle(string path);        // to the Recycle Bin (the search bar asks first)
        string Run(string exe, string args); // another program (Hallow Files)
    }
    public class RealLauncher : ILauncher
    {
        public string Open(string target)
        {
            try
            {
                if (target.StartsWith("shell:", StringComparison.OrdinalIgnoreCase)) Process.Start(new ProcessStartInfo("explorer.exe", "\"" + target + "\"") { UseShellExecute = true });
                else Process.Start(new ProcessStartInfo(target) { UseShellExecute = true, WorkingDirectory = SafeDir(target) });
                return null;
            }
            catch (Exception e) { return e.Message; }
        }
        static string SafeDir(string t) { try { if (t.Length > 3 && t[1] == ':') { var d = System.IO.Path.GetDirectoryName(t); if (Directory.Exists(d)) return d; } } catch { } return ""; }
        public string ShowInFolder(string path)
        {
            try { Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true }); return null; }
            catch (Exception e) { return e.Message; }
        }
        public string CopyText(string text)
        {
            for (int i = 0; i < 5; i++) { try { System.Windows.Clipboard.SetText(text); return null; } catch { System.Threading.Thread.Sleep(40); } }
            return "The clipboard is busy - try again.";
        }
        public string CopyFile(string path) { return FileOps.CopyFile(path); }
        public string Properties(string path) { return FileOps.Properties(path); }
        public string OpenWith(string path) { return FileOps.OpenWith(path); }
        public string Recycle(string path) { return FileOps.DeleteOnSta(path, true); }
        public string Run(string exe, string args)
        {
            try { Process.Start(new ProcessStartInfo(exe, args ?? "") { UseShellExecute = false }); return null; }
            catch (Exception e) { return e.Message; }
        }
    }
    // test mode and tests: nothing is launched or deleted, every request is written down
    public class RecordingLauncher : ILauncher
    {
        public readonly List<string> Log = new List<string>();
        public string Open(string target) { lock (Log) Log.Add("open " + target); return null; }
        public string ShowInFolder(string path) { lock (Log) Log.Add("folder " + path); return null; }
        public string CopyText(string text) { lock (Log) Log.Add("copy " + text); return null; }
        public string CopyFile(string path) { lock (Log) Log.Add("copyfile " + path); return null; }
        public string Properties(string path) { lock (Log) Log.Add("properties " + path); return null; }
        public string OpenWith(string path) { lock (Log) Log.Add("openwith " + path); return null; }
        public string Recycle(string path) { lock (Log) Log.Add("recycle " + path); return null; }
        public string Run(string exe, string args) { lock (Log) Log.Add("run " + exe + " " + args); return null; }
    }

    public class Searcher
    {
        public Func<FileIndex> Index = () => null;
        public AppCatalog Apps = new AppCatalog();
        public HallowCommands Hallow;
        public FindSettings S;
        public Func<DateTime> Now = () => DateTime.Now;
        public int MaxApps = 5, MaxFiles = 8, MaxSettings = 4, MaxHallow = 6;
        readonly SearchCache cache = new SearchCache();
        readonly object gate = new object();

        public SearchResults Run(string text) { return Run(text, null); }
        // scope = a folder (--in / open-in): only files and folders under it, nothing else (no apps, sums, web ...)
        public SearchResults Run(string text, string scope)
        {
            lock (gate) return string.IsNullOrEmpty(scope) ? RunLocked(text ?? "") : RunScoped(text ?? "", scope);
        }
        SearchResults RunScoped(string text, string scope)
        {
            var r = new SearchResults { Text = text, Mode = "scoped", Scope = scope };
            var now = Now(); int nowMin = Native.Minutes(now.ToUniversalTime());
            var q = FileQuery.Parse(text.Trim(), now); q.Scope = scope;
            r.Problems.AddRange(q.Problems);
            var ix = Index();
            if (ix == null) return r;
            var hits = FileSearch.Run(ix, q, MaxFiles * 2, nowMin, cache);
            r.ScopeMissing = hits.ScopeMissing;
            if (hits.RegexStopped) r.Notes.Add(FileSearch.RegexStoppedNote);
            r.FileTotal = hits.Total; r.FileMs = hits.Ms; r.FileRefined = hits.Refined;
            foreach (var h in hits.Top) r.Items.Add(FileResult(h, q.Terms, nowMin));
            if (hits.Total > 0) r.GroupTotals[Groups.Files] = hits.Total;
            return r;
        }
        SearchResults RunLocked(string text)
        {
            var r = new SearchResults { Text = text };
            var t = text.Trim();
            var now = Now(); int nowMin = Native.Minutes(now.ToUniversalTime());
            if (t.Length == 0)
            {
                r.Mode = "empty";
                foreach (var a in Apps.Recent(S, 5)) r.Items.Add(AppResult(a, 0, null));
                if (r.Items.Count > 0) r.GroupTotals[Groups.Apps] = r.Items.Count;
                return r;
            }
            // ---- prefixes
            string engine, wq;
            if (Web.Prefix(t, S.Engine, out engine, out wq)) { r.Mode = "web"; r.Items.Add(WebResult(engine, wq)); r.GroupTotals[Groups.Web] = 1; return r; }
            if (t.StartsWith("="))
            {
                r.Mode = "calc"; var ca = Calc.Evaluate(t);
                if (ca != null) { r.Items.Add(CalcResult(ca)); r.GroupTotals[Groups.Calc] = 1; }
                return r;
            }
            if (t.StartsWith(">"))
            {
                r.Mode = "hallow";
                var ht = FileQuery.Tokens(t.Substring(1).ToLowerInvariant());
                AddHallow(r, ht, 20, true);
                return r;
            }
            // ---- everything
            var words = FileQuery.Tokens(t.ToLowerInvariant()).Where(w => w.IndexOf(':') < 0 && !w.StartsWith("-")).ToList();
            var calc = Calc.Evaluate(t);
            if (calc != null) { r.Items.Add(CalcResult(calc)); r.GroupTotals[Groups.Calc] = 1; }
            var q = FileQuery.Parse(t, now);
            r.Problems.AddRange(q.Problems);
            bool filtersOnly = q.HasFilters;
            // apps
            if (!filtersOnly && words.Count > 0)
            {
                var apps = Apps.Search(words, S, nowMin, MaxApps);
                foreach (var kv in apps) r.Items.Add(AppResult(kv.Key, kv.Value, words));
                if (apps.Count > 0) r.GroupTotals[Groups.Apps] = apps.Count;
            }
            // files
            if (calc == null || q.HasFilters)
            {
                var ix = Index();
                if (ix != null && !q.IsEmpty)
                {
                    var hits = FileSearch.Run(ix, q, MaxFiles, nowMin, cache);
                    if (hits.RegexStopped) r.Notes.Add(FileSearch.RegexStoppedNote);
                    r.FileTotal = hits.Total; r.FileMs = hits.Ms; r.FileRefined = hits.Refined;
                    foreach (var h in hits.Top) r.Items.Add(FileResult(h, q.Terms, nowMin));
                    if (hits.Total > 0) r.GroupTotals[Groups.Files] = hits.Total;
                }
            }
            // Windows settings
            if (!filtersOnly && words.Count > 0)
            {
                var ws = WinSettings.Search(words, MaxSettings);
                foreach (var kv in ws) r.Items.Add(new Result { Group = Groups.Settings, Title = kv.Key.Name, Sub = "Windows settings", Fa = kv.Key.Icon, Target = kv.Key.Uri, Score = kv.Value, Highlight = words });
                if (ws.Count > 0) r.GroupTotals[Groups.Settings] = ws.Count;
            }
            // Hallow commands
            if (!filtersOnly && words.Count > 0) AddHallow(r, words, MaxHallow, false);
            // web
            if (S.WebFallback && !filtersOnly)
            {
                r.Items.Add(WebResult(S.Engine, t)); r.GroupTotals[Groups.Web] = 1;
            }
            // order: the groups in their order; a sum goes first
            var order = Groups.Order.ToList();
            if (calc != null) { order.Remove(Groups.Calc); order.Insert(0, Groups.Calc); }
            r.Items = r.Items.Select((x, i) => new { x, i }).OrderBy(p => order.IndexOf(p.x.Group)).ThenBy(p => p.i).Select(p => p.x).ToList();
            return r;
        }

        void AddHallow(SearchResults r, IList<string> words, int max, bool all)
        {
            if (Hallow == null) return;
            var found = new List<Result>();
            int order = 0;
            foreach (var it in Hallow.Items)
            {
                var pretty = HallowCommands.Pretty(it.App);
                var hay = (it.Label + " " + pretty + " " + it.App).ToLowerInvariant(); var label = it.Label.ToLowerInvariant();
                int score = 0; bool ok = true;
                foreach (var w in words) { int p = hay.IndexOf(w, StringComparison.Ordinal); if (p < 0) { ok = false; break; } score += label.StartsWith(w) ? 300 : label.IndexOf(w, StringComparison.Ordinal) >= 0 ? 150 : 40; }
                if (!ok || (!all && words.Count == 0)) continue;
                var sub = pretty + (it.Checked.HasValue ? (it.Checked.Value ? "  ·  on" : "  ·  off") : "");
                order++; if (words.Count == 0) score = 1000 - order;   // ">" alone: every app's menu in its own order
                found.Add(new Result { Group = Groups.Hallow, Title = it.Label, Sub = sub, Fa = "layer-group", Hallow = it, Score = score, Highlight = words.ToList() });
            }
            var apps = Hallow.RunningApps.Concat(Hallow.InstalledApps).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var app in apps)
            {
                var title = "Open " + HallowCommands.Pretty(app); var hay = title.ToLowerInvariant(); int score = 0; bool ok = true;
                foreach (var w in words) { int p = hay.IndexOf(w, StringComparison.Ordinal); if (p < 0) { ok = false; break; } score += p == 0 || hay[p - 1] == ' ' ? 200 : 40; }
                if (!ok || (!all && words.Count == 0)) continue;
                bool running = Hallow.RunningApps.Contains(app, StringComparer.OrdinalIgnoreCase);
                found.Add(new Result { Group = Groups.Hallow, Title = title, Sub = running ? "Running - shows its window" : "Installed - starts it", Fa = "arrow-up-right-from-square", OpenApp = app, Score = words.Count == 0 ? (running ? 0 : -1) : score + (running ? 10 : 0), Highlight = words.ToList() });
            }
            var top = found.OrderByDescending(x => x.Score).ThenBy(x => x.Title, StringComparer.OrdinalIgnoreCase).Take(max).ToList();
            r.Items.AddRange(top);
            if (top.Count > 0) r.GroupTotals[Groups.Hallow] = found.Count;
        }

        Result AppResult(AppEntry a, int score, List<string> words)
        {
            return new Result { Group = Groups.Apps, Title = a.Name, Sub = a.Kind, Fa = a.Fa ?? "rocket", Target = a.Launch, Path = a.Folder, App = a, Score = score, Highlight = words };
        }
        static Result WebResult(string engine, string q)
        {
            return new Result { Group = Groups.Web, Title = "Search the web for \"" + q + "\"", Sub = Web.Name(engine) + " - opens in your browser", Fa = engine == "google" ? "google" : engine == "brave" ? "brave" : engine == "bing" ? "microsoft" : "globe", Target = Web.Url(engine, q) };
        }
        static Result CalcResult(CalcAnswer a)
        {
            return new Result { Group = Groups.Calc, Title = "= " + a.Display, Sub = a.Expr + (a.Copy != null ? "  ·  Enter copies " + a.Copy : ""), Fa = "calculator", Copy = a.Copy ?? "" };
        }
        public static Result FileResult(FileHit h, List<string> terms, int nowMin)
        {
            string ext = h.IsDir ? null : System.IO.Path.GetExtension(h.Name);
            var bits = new List<string> { string.IsNullOrEmpty(h.Folder) ? "Drive" : ShortPath(h.Folder, 56) };
            if (!h.IsDir) bits.Add(Size(h.Size));
            if (h.MTime > 0) bits.Add(Age(nowMin - h.MTime, h.MTime));
            return new Result { Group = Groups.Files, Title = h.Name, Sub = string.Join("  ·  ", bits), Fa = FaFor(ext, h.IsDir), Target = h.FullPath, Path = h.FullPath, IsDir = h.IsDir, Ext = ext, Score = h.Score, Highlight = terms };
        }

        // ---- a picked result: run it (and remember apps for the "recent" boost)
        public string Run(Result r, bool folder, ILauncher launcher)
        {
            if (r == null) return null;
            if (folder) return r.Path != null ? launcher.ShowInFolder(r.Path) : null;
            if (r.Copy != null) return r.Copy.Length == 0 ? null : launcher.CopyText(r.Copy);
            if (r.Hallow != null) return Hallow == null ? "Hallow commands aren't available." : Hallow.Invoke(r.Hallow);
            if (r.OpenApp != null) return Hallow == null ? null : Hallow.Open(r.OpenApp, launcher);
            if (r.App != null) Used(r.App);
            return r.Target == null ? null : launcher.Open(r.Target);
        }
        public void Used(AppEntry a)
        {
            if (a.Id == null || S == null) return;
            AppUse u; if (!S.Apps.TryGetValue(a.Id, out u)) { u = new AppUse(); S.Apps[a.Id] = u; }
            u.Count++; u.Last = Native.Minutes(Now().ToUniversalTime());
            S.Fix(); S.Save();
        }

        // ---- words for the result rows
        public static string Size(long b)
        {
            var inv = CultureInfo.InvariantCulture;
            if (b < 1024) return b + " bytes";
            if (b < 1024 * 1024) return (b / 1024.0).ToString(b < 10 * 1024 ? "0.0" : "0", inv) + " KB";
            if (b < 1024L * 1024 * 1024) return (b / 1048576.0).ToString(b < 10L * 1048576 ? "0.0" : "0", inv) + " MB";
            return (b / 1073741824.0).ToString(b < 10L * 1073741824 ? "0.0" : "0", inv) + " GB";
        }
        public static string Age(int minutes, int stamp)
        {
            if (minutes < 0) return Native.FromMinutes(stamp).ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (minutes < 2) return "just now";
            if (minutes < 60) return minutes + " min ago";
            if (minutes < 1440) return (minutes / 60) + " h ago";
            if (minutes < 2 * 1440) return "yesterday";
            if (minutes < 30 * 1440) return (minutes / 1440) + " days ago";
            return Native.FromMinutes(stamp).ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        // "C:\Users\me\...\Projects\site" when it's long
        public static string ShortPath(string p, int max)
        {
            if (p == null || p.Length <= max) return p;
            var parts = p.Split('\\'); if (parts.Length <= 4) return p.Substring(0, max - 1) + "…";
            var head = parts[0] + "\\" + parts[1]; var tail = parts[parts.Length - 1];
            for (int k = parts.Length - 2; k > 1; k--) { var cand = parts[k] + "\\" + tail; if (head.Length + 3 + cand.Length > max) break; tail = cand; }
            return head + "\\…\\" + tail;
        }
        static readonly Dictionary<string, string> TypeFa = MakeTypes();
        static Dictionary<string, string> MakeTypes()
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Action<string, string> add = (fa, exts) => { foreach (var e in exts.Split(' ')) d["." + e] = fa; };
            add("image", "jpg jpeg png gif bmp webp heic heif svg tif tiff ico raw cr2 nef psd");
            add("film", "mp4 mkv avi mov wmv webm m4v flv mpg mpeg ts");
            add("music", "mp3 wav flac m4a ogg aac wma opus mid midi");
            add("file-zipper", "zip 7z rar tar gz tgz bz2 xz cab iso");
            add("code", "cs js ts tsx jsx py cpp c h hpp java go rs rb php html htm css scss json xml yaml yml ps1 psm1 bat cmd sh sql lua kt swift vb xaml csproj sln");
            add("file-csv", "csv xls xlsx ods tsv");
            add("file-lines", "txt md log ini cfg conf doc docx odt rtf pdf ppt pptx odp epub");
            add("window-maximize", "exe msi appx msix lnk com scr");
            add("file-shield", "dll sys drv cer crt pfx key");
            return d;
        }
        public static string FaFor(string ext, bool dir)
        {
            if (dir) return "folder";
            string fa; return ext != null && TypeFa.TryGetValue(ext, out fa) ? fa : "file";
        }
    }
}
