// Hallow Find - one search across everything: Calculator (first when the text is a sum), Apps, Files & folders, Settings (Windows'
// pages), Hallow (commands from the running Hallow apps) and Web. Prefixes narrow it: "= 2+2" sums only, "> night" Hallow only,
// "g cats" / "ddg" / "b" / "br" / "?" the web only. Launching goes through ILauncher, so tests and test mode only record it.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

namespace HallowFind
{
    public static class Groups
    {
        public const string Calc = "Calculator", Apps = "Apps", Files = "Files & folders", Settings = "Settings", Hallow = "Hallow", Web = "Web";
        // 1.2: pins on top; with an empty box also recent files and frequent folders; "content:" searches inside files
        public const string Pinned = "Pinned", Recent = "Recent files", Frequent = "Frequent folders", Content = "Inside files";
        // 1.4: saved searches (yours, named) and recent searches - Enter runs them in the bar
        public const string Saved = "Saved searches", Searches = "Recent searches";
        public static readonly string[] Order = { Pinned, Saved, Apps, Files, Content, Settings, Hallow, Calc, Web };
        // a row that stands for a file or folder on disk (actions, preview, Ctrl+C ...)
        public static bool IsFile(Result r) { return r != null && r.Path != null && r.App == null && (r.Group == Files || r.Group == Recent || r.Group == Frequent || r.Group == Content || (r.Group == Pinned && r.Target == r.Path)); }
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
        public List<int[]> SubMarks;   // 1.7: parts of Sub to show in bold (start, length): the found words in a file's line
        public long FolderSize = -1;   // 1.5: a folder from the index: everything in it added up (-1 = not known)
        public string Search, SearchScope, SavedName;   // 1.4: a saved / recent search - Enter puts it in the box (and the folder chip)
        public bool SavedPinned; public int SavedCount = -1;   // 1.6: what a saved search finds now (-1 = not counted)
        public string Hint { get { return Copy != null ? "Copy" : Hallow != null ? "Run" : Group == Groups.Web || Search != null ? "Search" : App != null ? "Run" : "Open"; } }
    }

    public class SearchResults
    {
        public string Text;
        public List<Result> Items = new List<Result>();
        public Dictionary<string, int> GroupTotals = new Dictionary<string, int>();
        public int FileTotal; public double FileMs; public bool FileRefined;
        public List<string> Problems = new List<string>();
        public List<string> Notes = new List<string>();      // not problems, just worth saying (a regex search that hit its time limit)
        public bool More;             // 1.7: exact words: files are still to be checked - searching the same text again goes on from here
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
        // 1.6
        string Rename(string path, string newName);   // through IFileOperation (undo in Explorer); the search bar checks the name first
        string Terminal(string folder);              // Windows Terminal (or PowerShell) opened in that folder
        string CopyFiles(IList<string> paths);       // several files, as one Explorer copy
        string RecycleMany(IList<string> paths);     // several to the Recycle Bin in one go (the search bar asks first)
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
        public string Rename(string path, string newName) { return FileOps.RenameOnSta(path, newName); }
        public string CopyFiles(IList<string> paths) { return FileOps.CopyFiles(paths); }
        public string RecycleMany(IList<string> paths) { return FileOps.DeleteOnSta(paths, true); }
        public string Terminal(string folder)
        {
            try
            {
                if (!Directory.Exists(folder)) return "That folder isn't there any more.";
                var wt = FileOps.WtPath(); var c = FileOps.TerminalCommand(folder, File.Exists(wt), wt);
                Process.Start(new ProcessStartInfo(c[0], c[1]) { UseShellExecute = true, WorkingDirectory = c[2] }); return null;
            }
            catch (Exception e) { return e.Message; }
        }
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
        public string Rename(string path, string newName) { lock (Log) Log.Add("rename " + path + " -> " + newName); return null; }
        public string Terminal(string folder) { lock (Log) Log.Add("terminal " + folder); return null; }
        public string CopyFiles(IList<string> paths) { lock (Log) Log.Add("copyfiles " + string.Join("|", paths)); return null; }
        public string RecycleMany(IList<string> paths) { lock (Log) Log.Add("recyclemany " + string.Join("|", paths)); return null; }
        public string Run(string exe, string args) { lock (Log) Log.Add("run " + exe + " " + args); return null; }
    }

    public class Searcher
    {
        public Func<FileIndex> Index = () => null;
        public AppCatalog Apps = new AppCatalog();
        public HallowCommands Hallow;
        public FindSettings S;
        public Func<DateTime> Now = () => DateTime.Now;
        public int MaxApps = 5, MaxFiles = 8, MaxSettings = 4, MaxHallow = 6, MaxRecent = 5, MaxPinned = 8, MaxSaved = 5, MaxSearches = 4, MaxSavedTyped = 3;
        // 1.2
        public History History;                                             // recent files, frequent folders, pins
        public ContentIndexer Content;                                      // search inside files (null / not built = off)
        public Func<string, bool> FileExists = File.Exists, DirExists = Directory.Exists;
        public Func<List<string>> RecentRoots = () => new List<string>();
        public readonly ContentTexts Texts = new ContentTexts();                // 1.7: the text of the files shown / checked (--snap: made up)
        // (RecentRoots:) Desktop, Documents, Downloads: newest files there top up "Recent files"
        readonly SearchCache cache = new SearchCache();
        readonly object gate = new object();

        public SearchResults Run(string text) { return Run(text, null); }
        // scope = a folder (--in / open-in): only files and folders under it, nothing else (no apps, sums, web ...)
        public SearchResults Run(string text, string scope)
        {
            int my = Interlocked.Increment(ref newest);   // 1.7: a search still checking files stops when a newer one arrives
            lock (gate) { mine = my; return string.IsNullOrEmpty(scope) ? RunLocked(text ?? "") : RunScoped(text ?? "", scope); }
        }
        int newest, mine;
        // 1.5: recently opened files rank a little higher in searches (only while "Remember what I open" is on)
        Dictionary<string, int> Boosts(int nowMin) { return History == null || S == null || !S.RememberOpened ? null : History.RecentBoosts(nowMin); }
        SearchResults RunScoped(string text, string scope)
        {
            var r = new SearchResults { Text = text, Mode = "scoped", Scope = scope };
            var now = Now(); int nowMin = Native.Minutes(now.ToUniversalTime());
            var q = FileQuery.Parse(text.Trim(), now); q.Scope = scope; q.Boost = Boosts(nowMin);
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
                int na = 0; foreach (var a in Apps.Recent(S, 5)) { r.Items.Add(AppResult(a, 0, null)); na++; }
                if (na > 0) r.GroupTotals[Groups.Apps] = na;
                AddSearches(r);             // 1.4: recent searches after the recent apps
                AddRecent(r, nowMin);
                AddSaved(r, null, MaxSaved);   // 1.4: saved searches above the recent apps
                AddPins(r, null, nowMin);   // last: pins go on top and aren't shown twice
                return r;
            }
            // ---- 1.2: content: words  (inside files)
            if (t.StartsWith("content:", StringComparison.OrdinalIgnoreCase)) { RunContent(r, t.Substring(8), nowMin); return r; }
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
            var q = FileQuery.Parse(t, now); q.Boost = Boosts(nowMin);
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
            // 1.4: saved searches whose name (or text) has the words - not the one that's in the box already
            if (!filtersOnly && words.Count > 0) AddSaved(r, words, MaxSavedTyped, t);
            // 1.2: pinned results that match go on top (and not twice)
            if (!filtersOnly && words.Count > 0) AddPins(r, words, nowMin);
            // order: the groups in their order; a sum goes first
            var order = Groups.Order.ToList();
            if (calc != null) { order.Remove(Groups.Calc); order.Insert(0, Groups.Calc); }
            r.Items = r.Items.Select((x, i) => new { x, i }).OrderBy(p => order.IndexOf(p.x.Group)).ThenBy(p => p.i).Select(p => p.x).ToList();
            return r;
        }

        // ---- 1.4: saved searches (pinned ones first) and recent searches
        void AddSaved(SearchResults r, IList<string> words, int max, string typed = null)
        {
            if (History == null) return;
            var found = new List<Result>();
            foreach (var s in History.SavedFor(words))
            {
                if (typed != null && string.Equals(s.Query, typed, StringComparison.OrdinalIgnoreCase)) continue;
                found.Add(SavedResult(s, words, SavedCount(s))); if (found.Count >= max) break;   // 1.6: with its match count
            }
            if (found.Count == 0) return;
            int at = r.Items.FindIndex(x => x.Group != Groups.Pinned); if (at < 0) at = r.Items.Count;
            r.Items.InsertRange(at, found); r.GroupTotals[Groups.Saved] = words == null || words.Count == 0 ? History.Saved.Count : found.Count;
        }
        public static Result SavedResult(SavedSearch s, IList<string> words) { return SavedResult(s, words, -1); }
        public static Result SavedResult(SavedSearch s, IList<string> words, int count)
        {
            var folder = s.Scope == null ? null : System.IO.Path.GetFileName(s.Scope); if (string.IsNullOrEmpty(folder)) folder = s.Scope;
            var sub = (count >= 0 ? CountText(count) + "  ·  " : "") + s.Query + (s.Scope == null ? "" : "  ·  in " + folder);   // 1.6: how many it finds now
            return new Result { Group = Groups.Saved, Title = s.Name, Sub = sub, Fa = s.Pinned ? "thumbtack" : "bookmark", Search = s.Query, SearchScope = s.Scope, SavedName = s.Name, SavedPinned = s.Pinned, Highlight = words == null ? null : words.ToList(), SavedCount = count };
        }
        public static string CountText(int n) { return n == 0 ? "No matches" : n.ToString("#,0", CultureInfo.InvariantCulture) + (n == 1 ? " match" : " matches"); }

        // ---- 1.6: a saved search's match count (file searches and content: ones; -1 = not counted: a sum, the web, regex:, no index).
        // Counted with the same search, top list left empty, and kept for SavedCountSeconds so the empty bar stays instant.
        public int SavedCountSeconds = 30;
        public int SavedCountRuns;   // tests: how many counts were really run (not from the cache)
        class Counted { public FileIndex Ix; public ContentIndex Cx; public DateTime At; public int N; }
        readonly Dictionary<string, Counted> counted = new Dictionary<string, Counted>(StringComparer.OrdinalIgnoreCase);
        public int SavedCount(SavedSearch s)
        {
            if (s == null || string.IsNullOrWhiteSpace(s.Query)) return -1;
            var t = s.Query.Trim(); var key = t + "|" + (s.Scope ?? ""); var now = Now();
            string engine, wq;
            bool content = t.StartsWith("content:", StringComparison.OrdinalIgnoreCase);
            if (!content && (t.StartsWith("=") || t.StartsWith(">") || Web.Prefix(t, S == null ? "google" : S.Engine, out engine, out wq))) return -1;
            var ix = content ? null : Index(); var cx = content && Content != null ? Content.Live : null;
            if (content ? cx == null : ix == null) return -1;
            Counted c;
            lock (counted) if (counted.TryGetValue(key, out c) && c.Ix == ix && c.Cx == cx && (DateTime.UtcNow - c.At).TotalSeconds < SavedCountSeconds) return c.N;
            int n;
            if (content)
            {
                var cq = ContentQuery.Parse(t.Substring(8), now); if (!cq.HasWords) return -1;
                bool[] read; var ids = cx.Find(cq, out read); if (ids.Any(i => read[i])) return -1;   // 1.7: exact words mean reading files - not on the empty bar
                n = ids.Count;
            }
            else
            {
                var q = FileQuery.Parse(t, now); q.Scope = string.IsNullOrEmpty(s.Scope) ? null : s.Scope;
                if (q.IsEmpty || q.Regex != null) return -1;   // (a regex may take its whole time budget - not on the empty bar)
                var hits = FileSearch.Run(ix, q, 1, Native.Minutes(now.ToUniversalTime()), null);
                if (hits.ScopeMissing) return -1;
                n = hits.Total;
            }
            SavedCountRuns++;
            lock (counted) { counted[key] = new Counted { Ix = ix, Cx = cx, At = DateTime.UtcNow, N = n }; if (counted.Count > 200) counted.Clear(); }
            return n;
        }
        void AddSearches(SearchResults r)
        {
            if (History == null || S == null || !S.RememberSearches) return;
            var saved = new HashSet<string>(History.Saved.Select(x => x.Query + "|" + x.Scope), StringComparer.OrdinalIgnoreCase);
            var found = new List<Result>();
            foreach (var x in History.RecentSearches(MaxSearches + 4))
            {
                if (saved.Contains(x.Text + "|" + x.Scope)) continue;   // already a saved search
                found.Add(new Result { Group = Groups.Searches, Title = x.Text, Sub = x.Scope == null ? "Search again" : "In " + ShortPath(x.Scope, 56), Fa = "clock-rotate-left", Search = x.Text, SearchScope = x.Scope });
                if (found.Count >= MaxSearches) break;
            }
            r.Items.AddRange(found); if (found.Count > 0) r.GroupTotals[Groups.Searches] = found.Count;
        }

        // ---- 1.2: pins, recent files, frequent folders, inside files
        void AddPins(SearchResults r, IList<string> words, int nowMin)
        {
            if (History == null) return;
            var found = new List<Result>();
            foreach (var p in History.PinsFor(words))
            {
                var x = PinResult(p); if (x == null) continue;
                x.Highlight = words == null ? null : words.ToList(); found.Add(x);
                if (found.Count >= MaxPinned) break;
            }
            if (found.Count == 0) return;
            var keys = new HashSet<string>(found.Select(x => (x.Target ?? x.Title ?? "").ToLowerInvariant()));
            r.Items.RemoveAll(x => x.Group != Groups.Pinned && x.Group != Groups.Web && x.Group != Groups.Calc && x.Search == null && keys.Contains((x.Target ?? x.Title ?? "").ToLowerInvariant()));
            r.Items.InsertRange(0, found); r.GroupTotals[Groups.Pinned] = found.Count;
            foreach (var g in new[] { Groups.Apps, Groups.Recent, Groups.Frequent, Groups.Settings }) if (r.GroupTotals.ContainsKey(g)) { int n = r.Items.Count(x => x.Group == g); if (n == 0) r.GroupTotals.Remove(g); else r.GroupTotals[g] = n; }
        }
        Result PinResult(Pin p)
        {
            switch (p.Kind)
            {
                case "file": case "folder":
                    {
                        bool dir = p.Kind == "folder"; if (dir ? !DirExists(p.Path) : !FileExists(p.Path)) return null;
                        var folder = System.IO.Path.GetDirectoryName(p.Path.TrimEnd('\\'));
                        var ext = dir ? null : System.IO.Path.GetExtension(p.Path);
                        return new Result { Group = Groups.Pinned, Title = System.IO.Path.GetFileName(p.Path.TrimEnd('\\')) ?? p.Title, Sub = string.IsNullOrEmpty(folder) ? "Drive" : ShortPath(folder, 56), Fa = FaFor(ext, dir), Target = p.Path, Path = p.Path, IsDir = dir, Ext = ext };
                    }
                case "app":
                    {
                        var a = Apps.Items.FirstOrDefault(x => x.Id == p.AppId); if (a == null) return null;
                        var x2 = AppResult(a, 0, null); x2.Group = Groups.Pinned; return x2;
                    }
                case "setting": return new Result { Group = Groups.Pinned, Title = p.Title, Sub = "Windows settings", Fa = p.Fa ?? "gear", Target = p.Target };
                case "hallow":
                    {
                        if (Hallow == null) return null;
                        var it = Hallow.Items.FirstOrDefault(x => string.Equals(x.App, p.HallowApp, StringComparison.OrdinalIgnoreCase) && x.Id == p.HallowId) ?? new HallowItem { App = p.HallowApp, Id = p.HallowId, Label = p.Title };
                        return new Result { Group = Groups.Pinned, Title = it.Label ?? p.Title, Sub = HallowCommands.Pretty(it.App), Fa = "layer-group", Hallow = it };
                    }
            }
            return null;
        }
        void AddRecent(SearchResults r, int nowMin)
        {
            if (History == null || S == null) return;
            var have = new HashSet<string>(r.Items.Where(x => x.Path != null).Select(x => x.Path), StringComparer.OrdinalIgnoreCase);
            var files = new List<Result>();
            if (S.RememberOpened)
                foreach (var o in History.RecentFiles(MaxRecent, FileExists))
                {
                    if (have.Contains(o.Path)) continue;
                    var folder = System.IO.Path.GetDirectoryName(o.Path);
                    files.Add(new Result { Group = Groups.Recent, Title = System.IO.Path.GetFileName(o.Path), Sub = (string.IsNullOrEmpty(folder) ? "Drive" : ShortPath(folder, 46)) + "  ·  opened " + Age(nowMin - o.Last, o.Last), Fa = FaFor(System.IO.Path.GetExtension(o.Path), false), Target = o.Path, Path = o.Path, Ext = System.IO.Path.GetExtension(o.Path) });
                    have.Add(o.Path);
                }
            // topped up with the newest files in Desktop / Documents / Downloads (from the index - nothing is read)
            var ix = Index();
            if (files.Count < MaxRecent && ix != null)
            {
                var more = new List<FileHit>();
                foreach (var root in RecentRoots())
                {
                    var q = FileQuery.Parse("file:", Now()); q.Scope = root.TrimEnd('\\');
                    try { var h = FileSearch.Run(ix, q, MaxRecent, nowMin, new SearchCache()); if (!h.ScopeMissing) more.AddRange(h.Top); } catch { }
                }
                foreach (var h in more.Where(x => !x.IsDir && x.MTime > 0 && nowMin - x.MTime < 14 * 1440).OrderByDescending(x => x.MTime))
                {
                    if (files.Count >= MaxRecent) break;
                    if (have.Contains(h.FullPath)) continue;
                    var x = FileResult(h, null, nowMin); x.Group = Groups.Recent; x.Sub = ShortPath(h.Folder, 46) + "  ·  changed " + Age(nowMin - h.MTime, h.MTime);
                    files.Add(x); have.Add(h.FullPath);
                }
            }
            r.Items.AddRange(files); if (files.Count > 0) r.GroupTotals[Groups.Recent] = files.Count;
            if (!S.RememberOpened) return;
            var folders = new List<Result>();
            foreach (var o in History.FrequentFolders(MaxRecent, nowMin, DirExists))
            {
                if (have.Contains(o.Path)) continue;
                var parent = System.IO.Path.GetDirectoryName(o.Path);
                var name = System.IO.Path.GetFileName(o.Path); if (string.IsNullOrEmpty(name)) name = o.Path;
                folders.Add(new Result { Group = Groups.Frequent, Title = name, Sub = (string.IsNullOrEmpty(parent) ? "Drive" : ShortPath(parent, 46)) + "  ·  opened " + o.Count + (o.Count == 1 ? " time" : " times"), Fa = "folder", Target = o.Path, Path = o.Path, IsDir = true });
            }
            r.Items.AddRange(folders); if (folders.Count > 0) r.GroupTotals[Groups.Frequent] = folders.Count;
        }
        void RunContent(SearchResults r, string rest, int nowMin)
        {
            r.Mode = "content";
            var q = ContentQuery.Parse(rest, Now()); r.Problems.AddRange(q.Problems);
            var live = Content == null ? null : Content.Live;
            if (S != null && !S.ContentOn) { r.Notes.Add("Search inside files is off - turn it on in Settings > Inside files and pick the folders."); return; }
            if (live == null) { r.Notes.Add(Content != null && Content.Running ? "The inside-files index is still being built - try again in a moment." : "There's no inside-files index yet - pick folders in Settings > Inside files."); return; }
            if (!q.HasWords) { r.Notes.Add(q.Not.Count > 0 || q.Filter != null ? "Type a word to look for as well, e.g. content: invoice -draft ext:pdf" : "Type the words to look for inside files, e.g. content: invoice 2025   or   content: \"total due\""); return; }
            long cap = S == null ? 1024 * 1024 : (long)S.ContentMaxKb * 1024;
            bool[] read; var ids = live.Find(q, out read); int total = ids.Count; var shown = q.Shown;
            bool check = ids.Any(i => read[i]);
            Action<ContentFile, string> add = (f, why) =>
            {
                var folder = System.IO.Path.GetDirectoryName(f.Path); var text = why != null ? null : Texts.Get(f.Path, cap).Text; var snip = why ?? (text == null ? null : q.Snippet(text));
                r.Items.Add(new Result { Group = Groups.Content, Title = System.IO.Path.GetFileName(f.Path), Sub = snip != null ? snip + "  ·  " + ShortPath(folder, 30) : ShortPath(folder, 56), Fa = FaFor(System.IO.Path.GetExtension(f.Path), false), Target = f.Path, Path = f.Path, Ext = System.IO.Path.GetExtension(f.Path), Highlight = shown,
                    SubMarks = why != null || snip == null ? null : q.Marks(snip, snip.IndexOf(":  ", StringComparison.Ordinal) + 3) });
            };
            if (!check)
            {
                foreach (var i in live.Best(ids, q, MaxFiles)) add(live.Files[i], null);
                if (total > 0) r.GroupTotals[Groups.Content] = total;
                return;
            }
            // ---- 1.7: exact words: the index only knows these files have the words, so they're read, best first, until there are enough
            // to show. Each search gets a slice of time (CheckMs) and says what is left (More): the search bar then asks again, and what
            // was checked before is remembered.
            var sw = System.Diagnostics.Stopwatch.StartNew();
            if (checkedFor == null || checkedKey != q.Key || checkedIn != live || (DateTime.UtcNow - checkedAt).TotalSeconds > 120) { checkedFor = new Dictionary<ContentFile, Verdict>(); checkedKey = q.Key; checkedIn = live; checkedAt = DateTime.UtcNow; }
            int looked = 0, found = 0, fresh = 0; var unsure = new List<ContentFile>(); bool stopped = false;
            foreach (var i in live.Best(ids, q, int.MaxValue))
            {
                if (found >= MaxFiles) break;
                var f = live.Files[i]; var v = Verdict.Yes;
                if (read[i] && !checkedFor.TryGetValue(f, out v))
                {
                    if (fresh > 0 && sw.ElapsedMilliseconds >= CheckMs || mine != Volatile.Read(ref newest)) { r.More = true; break; }
                    if (checkedFor.Count >= MaxChecks) { stopped = true; break; }
                    var t = Texts.Get(f.Path, cap); fresh++;
                    v = t.State == ContentTexts.State.Gone ? Verdict.No : t.State != ContentTexts.State.Ok ? Verdict.Unsure : q.Fits(t.Text) ? (t.Cut && q.Not.Count > 0 ? Verdict.Unsure : Verdict.Yes) : t.Cut && !q.Not.Any(n => { int e; return ContentQuery.Find(t.Text, n.Words, n.Open, 0, out e) >= 0; }) ? Verdict.Unsure : Verdict.No;
                    checkedFor[f] = v;
                }
                looked++;
                if (v == Verdict.Yes) { found++; add(f, null); } else if (v == Verdict.Unsure) unsure.Add(f);
            }
            int left = total - looked;
            if (!r.More) foreach (var f in unsure.Take(MaxFiles - found)) add(f, "Has the words - couldn't be opened to check them");
            if (r.More) r.Notes.Add("Checking the files that have these words: " + CountN(looked) + " of " + CountN(total) + " so far...");
            else if (stopped) r.Notes.Add("Checked " + CountN(looked) + " of the " + CountN(total) + " files that have these words, then stopped - add a word or a filter (ext:pdf, dm:month) to narrow it down.");
            else if (left > 0) r.Notes.Add("These are the first " + found + ". " + CountN(left) + " more " + (left == 1 ? "file has" : "files have") + " all the words, but " + (left == 1 ? "wasn't" : "weren't") + " checked for the exact match.");
            if (unsure.Count > 0 && !r.More) r.Notes.Add(CountN(unsure.Count) + (unsure.Count == 1 ? " file has the words but couldn't" : " files have the words but couldn't") + " be opened to check the exact match.");
            if (r.Items.Count > 0) r.GroupTotals[Groups.Content] = !r.More && !stopped && left == 0 ? found + unsure.Count : r.Items.Count;
        }
        enum Verdict { Yes, No, Unsure }
        public int CheckMs = 150, MaxChecks = 20000;
        Dictionary<ContentFile, Verdict> checkedFor; string checkedKey; ContentIndex checkedIn; DateTime checkedAt;
        static string CountN(int n) { return n.ToString("#,0", CultureInfo.InvariantCulture); }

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
            bits.Add(Size(h.Size));   // 1.5: a folder shows everything in it added up
            if (h.MTime > 0) bits.Add(Age(nowMin - h.MTime, h.MTime));
            return new Result { Group = Groups.Files, Title = h.Name, Sub = string.Join("  ·  ", bits), Fa = FaFor(ext, h.IsDir), Target = h.FullPath, Path = h.FullPath, IsDir = h.IsDir, Ext = ext, Score = h.Score, Highlight = terms, FolderSize = h.IsDir ? h.Size : -1 };
        }

        // ---- a picked result: run it (and remember apps for the "recent" boost)
        public string Run(Result r, bool folder, ILauncher launcher)
        {
            if (r == null) return null;
            if (folder)
            {
                var e1 = r.Path != null ? launcher.ShowInFolder(r.Path) : null;
                if (e1 == null && Groups.IsFile(r)) { var d = System.IO.Path.GetDirectoryName(r.Path.TrimEnd('\\')); if (!string.IsNullOrEmpty(d)) NoteOpened(d, true); }
                return e1;
            }
            if (r.Copy != null) return r.Copy.Length == 0 ? null : launcher.CopyText(r.Copy);
            if (r.Hallow != null) return Hallow == null ? "Hallow commands aren't available." : Hallow.Invoke(r.Hallow);
            if (r.OpenApp != null) return Hallow == null ? null : Hallow.Open(r.OpenApp, launcher);
            if (r.App != null) Used(r.App);
            var err = r.Target == null ? null : launcher.Open(r.Target);
            if (err == null && Groups.IsFile(r)) NoteOpened(r.Path, r.IsDir);
            return err;
        }
        public void NoteOpened(string path, bool isDir)
        {
            if (History == null || S == null || !S.RememberOpened) return;
            History.Note(path, isDir, Native.Minutes(Now().ToUniversalTime())); History.Save();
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
            if (b < 1024L * 1024 * 1024 * 1024) return (b / 1073741824.0).ToString(b < 10L * 1073741824 ? "0.0" : "0", inv) + " GB";
            return (b / 1099511627776.0).ToString(b < 10L * 1099511627776 ? "0.0" : "0", inv) + " TB";   // 1.5: a whole drive's folders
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
